# Operations Runbook

What a real deployment needs beyond `docker compose up`. The application itself is
stateless (multiple instances are safe; correctness locks live in PostgreSQL).

## 1. Configuration

- `ConnectionStrings__DefaultConnection` (backend): highest priority, Npgsql key-value string.
- `DATABASE_URL` (backend): fallback, `postgres://` URI or key-value.
- `Redis__ConnectionString` (backend): Redis endpoint.
- `REDIS_URL` (backend): fallback for Redis.
- `BACKEND_PORT` / `FRONTEND_PORT` (compose): host ports, 8080 and 5173 by default.
- `ALLOWED_HOSTS` (backend): semicolon-separated Host allowlist, default `localhost;127.0.0.1;backend;lb`. Add your real hostname(s) when deploying behind a domain.
- `VITE_API_URL` (frontend **build**): baked in at build time, rebuild the image to change it.

Never commit real credentials. In production use the platform's secret manager or
injected environment variables; the values in `docker-compose.yml` are local-development only.

## 2. Deploying

1. Build and push images to your registry (tag by git SHA).
2. Run the backend with production connection strings and `ASPNETCORE_ENVIRONMENT=Production`
   (JSON logs are emitted in Production).
3. Put TLS in front (reverse proxy or load balancer). The app itself serves HTTP on 8080.
4. Set `CORS_ORIGINS` to the real frontend origin(s). With it unset, only localhost/127.0.0.1 origins are allowed.
5. Protect `/admin`: the assignment deliberately has **no login**, so before a client
   deployment put authentication and an admin role in front of that route (or in the API).
6. Migrations run automatically at backend startup. With several instances this is safe
   (EF takes a migration lock), but you may prefer a dedicated migration job.

Multiple backend instances are supported: payments/reversals serialize on the student row in
PostgreSQL, and receipt numbers are allocated under a per-branch row lock. No sticky sessions
are needed.

## 3. Database

PostgreSQL is the only source of truth. Redis is a cache and may be lost at any time.

### Backups

```bash
scripts/backup.sh                 # writes backups/ledger-<UTC timestamp>.dump
BACKUP_DIR=/mnt/backups scripts/backup.sh
```

- Schedule at least daily; keep 30 days locally plus an off-site copy.
- For point-in-time recovery enable WAL archiving (e.g. pgBackRest or a managed provider).
- Redis does not need backups.

### Restore (tested command shape)

```bash
scripts/restore.sh backups/ledger-20261207T000000Z.dump
```

The script verifies the dump with `pg_restore --list` **before** stopping anything (a corrupt dump aborts with the backend untouched), stops the backend, runs `pg_restore --clean --if-exists --exit-on-error`, then starts it again; if the restore itself fails, the backend is restarted by trap and the script exits non-zero - treat that as an incident (the database may be partially restored). `scripts/backup.sh` likewise writes to a temp file, verifies it with `pg_restore --list`, and only then moves it into place, so a failed backup never leaves a plausible-looking corrupt dump. Both behaviours were drilled on the final schema (corrupt-dump abort, then a full restore with identical payment counts).
**Rehearse this on a staging copy regularly**; an untested backup is not a backup.

## 4. Monitoring and alerts

Health endpoints:

- `GET /health` → `{ status, database, redis }` (use for dashboards)
- `GET /health/live` → process liveness

Every request logs one structured line and returns `X-Request-Id`; include it in support tickets.

Alert on:

- 5xx rate and p95 latency
- `database = down` (page immediately)
- Redis down (degraded, not paging; the app falls back to PostgreSQL)
- **Receipt gaps** per branch (auditors treat a gap as possible missing money)
- Outbox backlog (`Published = false` rows growing)
- Database lock waits / disk usage / replication lag

## 5. Incident checklist

- **Database down:** the app cannot serve writes; page, fail over, verify `/health`.
- **Redis down:** no action needed for correctness; requests fall back to the database.
- **Receipt gap reported:** compare `Counters.LastNumber` with `MAX(receipt)` and the
  `Payments` rows for that branch; a gap should be impossible because allocation and payment
  commit together.
- **Suspected duplicate payment:** look up `IdempotencyKey` (if the client sent one) and the
  receipt number; reverse the duplicate instead of deleting anything.
- **Wrong payment:** never edit/delete; use the reversal endpoint with a written reason.

## 6. Capacity

The load test (`loadtest/loadtest.js`) runs 1,000 payment attempts through a 50-worker pool:
100 succeed, 900 are rejected with 422, zero errors, receipts 1–100 with no gaps or duplicates.
Scale the stateless backend horizontally; PostgreSQL is the write bottleneck. Use PgBouncer
and read replicas for reporting as volume grows, and partition `Payments` by month when the
table gets large.

## 7. Kubernetes or AWS: out of scope, what would change

This assignment ships Docker Compose only. A team deploying to Kubernetes on AWS would make these changes:

- Use RDS PostgreSQL and ElastiCache Redis instead of the Compose containers, setting `DATABASE_URL` and `REDIS_URL`.
- Push the two images to ECR and reference them from the deployment descriptors.
- Run migrations as a separate Job with `--migrate-only`, and set `RUN_MIGRATIONS=false` on the app pods.
- Use `/health/live` for liveness and `/health/ready` for readiness (PostgreSQL must be reachable; Redis must not make the pod unready).
- Mount a runtime `/config.js` with `window.__API_URL__ = "https://api.example.com"` so the frontend image stays environment-independent.
- Put an ALB or ingress with ACM TLS in front, and set `CORS_ORIGINS` to the frontend origin.
- Store `DATABASE_URL` and `REDIS_URL` in Secrets Manager (or External Secrets), not in a committed Secret.
- Add resource requests/limits, HPA, PodDisruptionBudget and anti-affinity for the backend.
- Send backups to S3 and use RDS snapshots; ship logs and metrics to CloudWatch.

## 8. RabbitMQ messaging

- Topology: `ledger.events` (topic) → `ledger.notifications` (quorum); `ledger.retry` → `ledger.notifications.retry`; `ledger.dlx` → `ledger.notifications.dead`.
- Credentials come from `RABBITMQ_URL`. Never commit production values.
- Queue depth: `docker compose exec rabbitmq rabbitmqctl list_queues name messages_ready messages_unacknowledged`
- Outbox backlog: `SELECT count(*) FROM "Outbox" WHERE NOT "Published";`
- Dead letters are kept for inspection. Inspect before replaying, and replay deliberately (republish with the same MessageId; the inbox will ignore anything already processed).
- Alert on: outbox backlog growth, dead queue depth above zero, consumer down, repeated `x-retry` exhaustion.
- RabbitMQ down: payments still work (outbox rows accumulate) and publishing resumes automatically. Nothing financial is lost.
- Terminal outbox failures (5 attempts exhausted) are **not** silently abandoned: they stay in the table with `Attempts`, `LastError` and `DeadLetteredAt`, are listed at `GET /ops/outbox/dead-letters`, counted by `ledger_outbox_deadlettered_total` (alert `LedgerOutboxDeadLettered`), and are replayed deliberately with `POST /ops/outbox/{eventId}/replay` (original id preserved, so inbox dedupe still applies; each replay increments `ReplayCount`/`LastReplayedAt`). They are excluded from the published-row retention purge until replayed and published. Both ops endpoints require the `X-Ops-Token` header when `OPS_TOKEN` is configured (loopback-only when it is not) - set it for any deployment reachable beyond localhost.
- The retry queue is a classic durable queue using per-message TTL with dead-lettering back to `ledger.events` (routing key `notification`); only the head message's expiry is evaluated first, so backoff timing is approximate under backlog. The notification and dead queues are quorum queues with their own dead-letter routing to `ledger.dlx`. Consumer retry/dead-letter publishes are publisher-confirmed and mandatory, and the original is acked only after the replacement is confirmed; a crash in that window can duplicate a retry copy (bounded by the retry counter, deduped once projection succeeds).

### Production RabbitMQ topology (the Compose broker is NOT HA)

The Compose `rabbitmq` service is a **single-node development broker**. Quorum queues on one node replicate nowhere: losing that node loses the queued events (the PostgreSQL outbox remains the source of truth and will republish, so money is safe, but in-flight delivery pauses and unconfirmed publishes are replayed from the outbox).

For production, use one of:

1. **Managed, multi-AZ (recommended):** Amazon MQ for RabbitMQ (multi-AZ cluster, 3 brokers) or a hosted equivalent (e.g. CloudAMQP). Verify the offering supports quorum queues before migrating; the app declares `x-queue-type: quorum` on `ledger.notifications` and `ledger.notifications.dead`.
2. **Self-managed 3-node cluster** across availability zones: quorum queues with replication factor 3, durable topic/direct exchanges as declared in `RabbitTopology`, AMQP endpoints behind a load balancer, management UI on a private network only. Exchange/queue declaration is idempotent, so every app instance may declare topology at startup.

Either way: TLS (`amqps://`) between app and broker, credentials only via the secret manager (`RABBITMQ_URL` with a dedicated app user - least privilege per vhost: configure/write on the `ledger.*` exchanges, read/write on the `ledger.notifications*` queues, no access to the management API or other vhosts), disk-alarm and memory-watermark alerts, and cluster health checked with `rabbitmqctl cluster_status` / `rabbitmq-diagnostics ping` rather than a single-node ping. The retry queue is a classic durable queue with TTL+DLX backoff; keep it classic or replicate it consistently with the quorum queues on the target offering.

## 9. Background jobs, real-time and observability

- Hangfire dashboard: `/hangfire`, authenticated by the `X-Hangfire-Token` header only (query-string tokens end up in access logs). Example: `curl -H "X-Hangfire-Token: <HANGFIRE_DASHBOARD_TOKEN>" http://localhost:8080/hangfire`. With no token configured, only loopback requests are allowed. Recurring jobs: outbox retention (hourly), receipt integrity (15 min), notification dispatch (minutely, drains `Queued` notifications through the configured `INotificationSender`), notification retention (daily).
- SignalR hub: `/hubs/ledger`. Payment/reversal/enrollment commits also push directly to the hub (best-effort, Redis backplane fans out across instances), so live UI updates do not depend on RabbitMQ being up; the messaging consumer remains the notification path. The backplane is registered whenever Redis is configured (`AbortOnConnectFail=false`): an instance started during a Redis outage reconnects automatically when Redis returns - no restart, no silent single-instance pinning. A malformed backplane connection string logs an error at startup and the instance scales nowhere until fixed. Production authorization (not in this no-login assignment): derive the branch group from the authenticated cashier's claims server-side, never from a client-claimed parameter.
- Traces and metrics: set `OTEL_EXPORTER_OTLP_ENDPOINT` to any OTLP collector (Jaeger, Grafana Alloy, Aspire dashboard). Without it the app runs normally and exports nothing.
- Observability profile (local/dev): `OTEL_PROMETHEUS_ENABLED=true OTEL_EXPORTER_OTLP_ENDPOINT=http://otel-collector:4317 docker compose --profile observability up -d` exposes `/metrics` on the backend, scrapes it with Prometheus (rules in `deploy/prometheus/alerts.yml`, validated with `promtool`), and provisions Grafana (http://localhost:3000, password from `GRAFANA_ADMIN_PASSWORD`) with the ledger dashboard from `deploy/grafana/dashboards/ledger.json`. With the flag off, `/metrics` returns 404. Change the default Grafana admin password for anything beyond localhost.
- Watch: outbox backlog, dead-letter depth, Hangfire failed jobs, SignalR disconnects.

## 10. Security checklist before go-live

- [ ] Authentication + cashier/admin roles; `/admin` protected
- [ ] TLS everywhere
- [ ] `CORS_ORIGINS` set to the real frontend origin
- [ ] Secrets in a secret manager, rotated
- [ ] Rate limiting on public endpoints
- [ ] Dependency and image scanning
- [ ] Least-privilege database user (not the superuser used locally)
- [ ] PII retention policy for student name/mobile
