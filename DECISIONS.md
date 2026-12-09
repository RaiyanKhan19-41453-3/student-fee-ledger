# Student Fee & Due Ledger - Decisions

Where the brief was silent, this is what I assumed, why, and what I traded off.
The history of corrections is in AUDIT.md and git history; this file is the reasoning.

## Money and enrollment

- **All money is integer Taka** (`long`), as the brief requires. `discountPercent` is
  `decimal(5,2)`, 0 to 100, at most 2 decimals.
- **Discount rounds half-up on the total** (`MidpointRounding.AwayFromZero`): 87.5 becomes 88.
- **Fee, discount and payable are frozen at admission.** Each enrollment stores its totals and
  each course line stores its name and fee. Changing a course fee later cannot alter an existing
  enrollment; a test covers it.
- **The per-course discount shown in the UI is display-only.** The stored discount is the one
  rounded total, split across courses with largest-remainder so the rows add back exactly. It is
  never persisted and never used for due.
- **Duplicate course IDs in one admission are removed**, so nobody is charged twice.
- **Deliberate limits only.** Money and identity fields have no invented minima or fee caps: names/mobiles only need to be non-empty and a course fee may be 0 (free) or very large. The limits that do exist are format- or storage-driven: branch code exactly 2 ASCII digits (the 10-digit receipt format depends on it), column-size maxima (names 150, mobile 20, program 200, reversal reason 300 with a 2-character trimmed minimum so a reversal always has a real reason), program names globally unique and course names unique within a program (admin identities - duplicates are a 409/400, never a silent merge), and `receivedAt` must carry a timezone (the UI interprets the cashier's entry as Dhaka wall-clock; the API refuses naive timestamps rather than guessing the server's timezone).
- **JSON numbers are strict.** Quoted numbers (`"100"` for an amount) are rejected rather than coerced by the web defaults. Amounts are exact int64 on the API; the React UI holds JS numbers, which are exact up to 2^53-1 - many orders of magnitude beyond any real fee - so UI display is never the limiting factor in practice.

## Student identity

- **`Students` is a master table and mobile is its dedupe hint**, but identity for a ledger entry
  is the **enrollment snapshot**: `StudentName` and `Mobile` are copied at admission and never
  updated. Siblings can share a parent's phone, and a receipt must reprint exactly what was
  printed originally.
- **`/students/{studentId}` means one admission**, because the id is an enrollment id. A person
  with two programs has two entries.
- **No `PATCH /students`**: the fixed API has no way to edit an admission. The workaround is to
  reverse all payments and admit again; the old receipts stay consumed. Production would add an
  adjustment or credit-note workflow instead of mutating history.
- **A returning mobile reuses the master row but never overwrites its name.** The admission
  snapshot is what screens and receipts show.
- **No cashier identity is recorded**, because the brief requires no login. The audit trail is
  branch, receipt number, timestamps and reversal reason.

## Receipts and reversals

- **Receipt format:** 2-digit branch code plus an 8-digit per-branch sequence, exactly 10 digits,
  so the branch is identifiable. Codes are 2 ASCII digits and unique; the sequence is guarded
  against overflow.
- **Gap-free by construction:** the per-branch counter row is locked with the enrollment row in
  one transaction, and the counter increment, payment and outbox event commit together. A failed
  payment rolls the number back. The load test and database checks confirm no gaps or duplicates.
- **Payments are immutable.** Reversal is a separate row, unique per payment; a second reversal
  gets 409. A reversed receipt number is never reused.
- **Idempotency:** an optional `Idempotency-Key` header. A replay returns the original payment
  with 200; reusing a key for another student is 409. Without the header behavior is unchanged.
  The UI keeps one key per attempt across retries.
- **Payment branch transport:** the brief does not fix it. The API accepts `X-Branch-Id` or a
  `branchId` body field, and if neither is sent it falls back to the enrollment's branch rather
  than failing - the UI always sends its selected branch, so the fallback only serves API-only
  callers. Payments may be taken at any branch; the collection report attributes them to the
  branch that received the money.

## Concurrency and integrity

- **One row lock per student** serializes payments and reversals across processes. Due is computed
  after the lock, so overpayment returns 422 even with many cashiers.
- **PostgreSQL is the only source of truth.** Receipts, locks and totals live there; Redis is a cache.
- **Concurrent admissions with the same mobile retry up to 3 attempts** (fresh tracker each time, reusing the winner's Student row); a still-colliding mobile unique violation surfaces as 409, not 500.
- **Code is split per aggregate** (setup, enrollment, payment, reports) behind the `ILedgerService` facade the controller uses. Raw-SQL lock queries take their table identifier from EF model metadata, so a table rename cannot silently break them at runtime.
- **Each instance caps its Npgsql pool at 20** by default: replicas times pool must stay under
  `max_connections`, which was a real failure (500s) at 3 x 100.
- **Reports read one snapshot.** Collection reports, the student list and the due report run their queries in a REPEATABLE READ transaction, so totals and rows cannot come from different database states.
- **The transactional outbox** writes domain events in the same transaction. Publishers use
  claim-and-lease: a short transaction stamps claimed rows with a 2-minute lease
  (`SKIP LOCKED`, so instances never double-claim), then publishing happens with no database
  transaction or row locks held, each result recorded in its own short write. A crash mid-batch
  leaves leases to expire and the events are reclaimed - at-least-once preserved without holding
  locks across network calls. After 5 failed attempts an event is terminally dead-lettered in
  place (status, error, timestamp, metric, alert) - never silently abandoned - and an operator
  replays it via `POST /ops/outbox/{id}/replay`, which resets attempts on the same row so the
  original event id (and inbox dedupe) is preserved. Terminal rows are excluded from the
  retention purge until replayed and published.
- **Connection configuration precedence:** `ConnectionStrings__DefaultConnection`, then
  `DATABASE_URL`, then appsettings. A `postgres://` URI is accepted for the first two.

## Messaging

- **The outbox is the only bridge to the broker.** Events are written in the same PostgreSQL transaction as the payment. RabbitMQ is never the source of truth for money, balances or receipts.
- **Publishing is confirmed and mandatory.** Durable topic exchange, durable quorum queue, persistent messages. A row is marked published only after the broker confirms it. A crash between confirm and commit republishes it, so delivery is at-least-once, not exactly-once.
- **Consumers are idempotent.** Each event id is recorded in an `Inbox` row in the same transaction as the projected notification, so a duplicate is acknowledged without doing the work twice.
- **Failures are bounded.** A handler failure republishes to a retry queue with exponential backoff (tracked in an `x-retry` header); after the configured maximum the message goes to a dead-letter queue instead of looping. Retry and dead-letter publishes use the same confirmed+mandatory path as the outbox publisher, on a dedicated confirm channel: the original message is acked only after the replacement is positively confirmed and routed, and a failed replacement publish nacks the original instead of acking it. A crash between a confirmed retry publish and the ack redelivers the original and produces a duplicate retry copy - bounded by the retry counter and harmless (dedupe applies once projection succeeds). The retry queue is a classic durable queue using per-message TTL + dead-lettering back to the main exchange (only the head message's expiry is evaluated first, so backoff precision is approximate under backlog - acceptable for retries, and the reason it is not a quorum queue: quorum queues do not support per-message TTL the same way). Notification and dead queues are quorum queues whose own dead-letter strategy routes rejected messages to the dead-letter exchange.
- **A broker outage loses no money.** Payments commit with their outbox rows and publish when RabbitMQ returns; the API stays usable meanwhile.
- **The consumer projects a queued notification**, not financial state. A Hangfire job drains the
  queue minutely through an `INotificationSender` seam (the default implementation logs the
  message; a real SMS/email provider plugs in there): success marks the row `Sent`, failures
  count attempts and turn `Failed` after 5, so one bad message never blocks the batch. The
  states are distinct and must not be conflated: *consumed* = inbox row committed in the same
  transaction as the projection; *queued* = a `Queued` notification row exists; *dispatched* =
  the sender returned success and the row is `Sent`; *delivered* = the external provider
  accepted and delivered it, which only the provider knows - the log sender, being a development
  seam, records a would-be send and claims no delivery. Senders must key provider-side
  idempotency on the notification id, because dispatch precedes the `Sent` marking (a crash in
  between re-sends with the same key).

## Background jobs and real-time

- **Hangfire owns recurring operational work** (outbox retention, receipt-integrity check, notification dispatch and cleanup) because it gives persistence, retries and a dashboard. RabbitMQ still owns event delivery; the two are not mixed. Jobs are idempotent and marked `DisableConcurrentExecution`, so several instances cannot run them twice at once.
- **The Hangfire dashboard is not public.** A configured token is required, otherwise only loopback requests are allowed.
- **SignalR is a notification channel, not a data channel.** Messages say only that a branch changed, and the React client invalidates its queries to refetch authoritative data. A Redis backplane lets instances deliver to each other's clients; on reconnect the client re-subscribes and refetches, so missed messages are recovered. With no login, branch group membership is advisory; production would derive it from an authenticated user. Commits also push directly to the hub (best-effort, 2s timeout, after the transaction commits) so live UI freshness does not depend on RabbitMQ being up; the consumer path remains for notification projection. The backplane is registered whenever Redis is configured, with `AbortOnConnectFail=false` baked into its connection string: there is no one-time startup probe, so an instance that started during a Redis outage reconnects its backplane automatically when Redis returns instead of silently staying single-instance until restart (verified with a two-instance test). A malformed backplane connection string is logged as an error naming the cause. Group membership remains unauthenticated by design (no-login brief); production derives branch from an authenticated cashier (see OPERATIONS.md go-live checklist).

## Observability

- **OpenTelemetry covers traces and metrics**, with ASP.NET Core, HttpClient, runtime, Npgsql, RabbitMQ and the app's own `ledger.*` meters. Export is OTLP and only enabled by an endpoint, so no collector is required locally. An opt-in compose profile (`OTEL_PROMETHEUS_ENABLED=true`) also exposes a Prometheus `/metrics` endpoint and ships Prometheus (alert rules validated with `promtool`) + Grafana with a provisioned dashboard whose queries use metric names verified against the live endpoint; with the flag off the route does not exist.
- **Logs stay structured JSON** with a request correlation id; nothing logs passwords, tokens or payload bodies.

## Dates and reports

- **Dhaka is permanently UTC+6**, so day boundaries use a fixed offset instead of tzdata, and the
  whole suite runs under UTC, America/New_York and Asia/Dhaka.
- **Payments count on their `receivedAt` Dhaka day; reversals count on the reversal day at the
  original payment's branch.** A later reversal never rewrites a past report. A new backdated
  payment does land on its entered day.
- **`receivedAt` cannot be in the future.** Any past instant is accepted: the brief lets the
  cashier enter when money was taken, and that can precede admission data entry. A deployment
  wanting closed books would lock days.
- **A timestamp with an offset is converted to the same UTC instant.** A timestamp without a
  timezone is rejected.

## Redis

- **Redis caches branches and programs only** (short TTLs, invalidated on writes), with fast
  degradation if it is down and a cache flush after reconnect. Connection precedence:
  `REDIS_URL` (env) beats the appsettings default, matching the database resolver - otherwise a
  PaaS-provided `REDIS_URL` would be silently shadowed by the shipped localhost default.
- **Collection reports are not cached.** A read racing a payment could repopulate a stale
  financial report; they are cheap to compute.

## Search and paging

- **Search is a case-insensitive literal substring** on the enrollment's name or mobile via
  escaped `ILIKE` (escape char `\`, so `%` and `_` are not wildcards), backed by `pg_trgm` GIN
  indexes. The migration creates the extension explicitly; on managed PostgreSQL the migration
  role must be able to create it.
- **The branch due report counts admissions, not people.** Siblings can share a mobile, so the metric is `enrollments` and the UI says "admissions".
- **A student's reversal list is scoped to the current payment page**, because the history is unbounded.
- **List endpoints are server-paged on request** (`page`/`pageSize`, with totals in
  `X-Total-Count`, `X-Payments-Total-Count` or the collection body), and return everything
  without those parameters, which preserves the brief's contract. Queries use deterministic
  tiebreakers.

## Deployment and configuration

- **Target .NET 10** (`net10.0`), which the brief allows (.NET 8 or newer) and which is an LTS
  release. It is not a zero-change retarget to .NET 8, because EF Core 10 and Npgsql 10 are used.
- **No login**, per the brief. `/admin` is unprotected here; production would add authentication
  and roles. CORS origins (`CORS_ORIGINS`) and `Host` headers (`ALLOWED_HOSTS`) are allowlists.
- **The backend is fronted by nginx**, which owns `BACKEND_PORT`, so `--scale backend=N` works
  with no override file.
- **The frontend reads runtime `/config.js`**, so one image works in every environment; the
  build-time `VITE_API_URL` is the fallback.
- **Migrations can run separately** (`--migrate-only`, `RUN_MIGRATIONS=false`), and the app has
  `/health/live`, `/health/ready` and a `/health` that returns 503 when PostgreSQL is
  unreachable. The OpenAPI document is mapped in Development only, never in Production.
- **Run locally with Docker Compose.** Kubernetes or AWS manifests are deliberately not
  included; OPERATIONS section 7 lists what a deploying team would change.

## What would change in production

- Authentication and roles, protecting the admin area.
- TLS termination, a WAF and rate limiting.
- A real payment gateway with settlement reconciliation.
- HA PostgreSQL, read replicas, and partitioning `Payments` by month.
- A `StudentNameHistory` table if historical spellings must be auditable.
- Offsite backups, dashboards and alerts.
