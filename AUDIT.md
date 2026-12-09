# Audit Ledger

One tracked record of what was checked, found, fixed and deliberately left. A pass is closed
only when a full re-run (tests, live probe, load test, browser where relevant) produces no new findings.

## Method

1. Re-read the brief and the deliverables.
2. Static review of the code and docs changed since the last pass.
3. Build plus backend and frontend test suites.
4. Live probes of edge cases against the running API.
5. Load test on a fresh database.
6. Browser walkthrough of the affected UI.
7. Record every finding here, fix it, and repeat from step 3.

## Closed findings

API and money:
- Overpayment returned 409 instead of the required 422: fixed with a 422 exception and a test.
- `courses: [null]` caused a 500: explicit validation returns 400.
- `collections?date=0001-01-01` crashed on a DateTime underflow: the day range is clamped.
- Duplicate course names in one program caused a 500: validation returns 400.
- Concurrent duplicate branch or program creation leaked 500s: unique violations map to 409.
- Concurrent admissions with the same mobile retried only once before leaking a 500: bounded 3-attempt retry, then 409 for a mobile collision; covered by a 6-way concurrent test.
- Bengali digits were accepted in branch codes: ASCII-only validation.
- The receipt sequence at 100 million would emit 11 digits: explicit exhausted guard.
- Unknown branch collection returned an empty 200: now 404.
- Model-validation errors had a different JSON shape: unified to `{ error, message }`.
- A reversal reason like `"  a  "` passed the length check: trimmed and re-validated.
- A lower bound on `receivedAt` rejected legitimate entries: removed, policy documented.
- The enrollment create response returned an empty `branchName` (navigation not loaded): filled explicitly, with a create-response and unit assertion.
- A payment with no branch anywhere returned 400: now falls back to the enrollment branch (the brief does not fix the transport), tested end to end.
- Invented minima/caps rejected brief-silent input (name `A`, mobile `123`, fee `0`, fee above 100M): relaxed to non-empty / whole-Taka range, tested.
- A decimal amount produced the binding message "The req field is required.": mapped to a cashier-readable validation message.

Receipts and concurrency:
- Reversed receipt numbers are never reused: direct pay, reverse, pay test added.
- Concurrent reversals: exactly one succeeds, the rest get 409.
- Cross-process idempotency: one 201 and nine 200s with the same receipt, one payment.
- Cross-process reversal race: 201 plus 409, one reversal.
- Per-student locking and multi-instance outbox dispatch were verified, not just claimed.
- Follow-up hardening (messaging/outage): outbox publishing used to hold row locks across network calls and silently abandon events after 5 attempts. Now claim-and-lease (short claim transaction, publish lock-free, per-event recorded results), terminal events are dead-lettered in place with error/metric/alert and replayable via ops endpoints with the original id preserved.
- Retry/dead-letter publishing in the consumer used an unconfirmed channel: the original message could be acked after an unconfirmed replacement publish. Both paths now go through a shared confirmed+m mandatory publish on confirm channels; failure-injection tests cover unroutable returns and closed channels (exception, no ack).
- SignalR scale-out was decided by a one-time startup probe and silently absent after a startup Redis outage: the backplane is now registered whenever Redis is configured with `AbortOnConnectFail=false` (auto-reconnect), a malformed string logs an error, and `REDIS_URL` env now correctly beats the appsettings localhost default (the same precedence bug shadowed the cache config in test-like setups).
- Outage verification on the final build: backend started with Redis and RabbitMQ down (healthy, ready 200, hub negotiate 200, payment committed with outbox pending), then both services restored **without restarting the backend** - outbox published and notification consumed within seconds, `/health` redis back to up. Two instances then delivered SignalR messages cross-instance to branch subscribers only (other-branch client received nothing), and 30 concurrent payments split across instances produced gapless receipts.
- Hangfire jobs gained cancellation propagation (EF + sender), retry policy on every job, a receipt-integrity metric with alert, terminal-only notification purge, and the sender contract now requires provider idempotency keyed on the notification id (crash between send and marking Sent re-sends with the same key).
- Hostile reliability audit (messaging/outage): three substantiated defects found by failure injection, all fixed and re-proven - (1) the consumer parked forever after setup and never recovered consumption after a broker was destroyed and replaced empty (publisher recovered, consumer silently dead): the consumer loop now re-runs setup when its connection drops, verified live with a destroyed-and-recreated broker and no backend restart; (2) a slow publisher whose lease expired could overwrite the reclaiming publisher's outcome with its stale snapshot: outcomes are now recorded by conditional updates on the live row (stale-writer test proves published/attempts survive); (3) `REDIS_URL` was shadowed by the appsettings localhost default for both cache and SignalR backplane (found via a startup-probe removal that initially 500'd hub polling in tests): env-first precedence now matches the database resolver. Ops replay is atomic with audit fields (`ReplayCount`/`LastReplayedAt`, concurrent-replay test: exactly one wins) and the ops endpoints are token-gated (`OPS_TOKEN`/`X-Ops-Token`, loopback when unset). Notification dispatch now claims rows with a lease and commits per item, so a crash re-sends at most the in-flight message under the same provider key (claimed-row skip and cancellation-survival unit tests). Backup/restore scripts now write atomically with verification, and restore preflights the dump before stopping the backend (corrupt-dump drill: aborted with backend untouched; real drill: 1520 payments identical before/after).

Reports and time:
- Cross-day reversals were invisible in collection reports: query fixed and tested.
- The full suite runs under UTC, America/New_York and Asia/Dhaka with offset timestamps.
- Cached report timestamps were checked and proved to keep UTC.

Database and data:
- A Students master table replaced duplicated identity columns, backfilled by migration.
- `EnrollmentCourses.CourseId` gained its missing foreign key.
- The full migration chain was verified up, down to zero, and up again.
- Hangfire recurring jobs were registered through the static API before storage was initialised: fixed with `IRecurringJobManager`; a job-enqueue test now proves execution.
- The ledger was one 577-line service and lock queries hard-coded table names: split per aggregate behind the existing facade, raw-SQL identifiers now come from EF metadata, and the unused `DomainErrors` helper was deleted. A design-time DbContext factory was added so EF migrations no longer execute the startup program.
- Notifications were projected to `Queued` rows that nothing sent: a Hangfire dispatch job now drains them through an `INotificationSender` seam with per-row attempts, `Sent`/`Failed` states and a migration for the new columns; unit-tested with a mocked sender.
- SignalR negotiate was blocked by CORS because credentialed requests were not allowed: `.AllowCredentials()` added (the origin allowlist is unchanged), and a hub round-trip test passes.
- OpenTelemetry was added with OTLP export behind an env var, so no collector is required.
- RabbitMQ integration: durable topology, publisher confirms with mandatory routing, inbox dedupe, bounded retries and a dead-letter queue, verified by end-to-end tests and a live payment.
- The payment event payload mixed casing and the reversal event lacked the enrollment id: the consumer test caught it; the payloads were fixed.
- The outbox had a low-selectivity boolean index and grew forever: replaced with a partial index plus 7-day retention, verified live.
- The student list and due report aggregated every payment in the system: now scoped to the returned enrollments, probe still 47/47.
- The student list was only paginated in the browser: the API now supports `page`/`pageSize` with `X-Total-Count`, and programs, payment history and collection rows are server-paged too; verified in the browser and by tests.
- After the paging refactor, the student details query was not invalidated after a payment (the key was not a prefix): the Playwright cashier flow caught it, fixed with a shared base key.
- Stored-data invariants all hold: payable math, discount rounding, branch counters,
  no overpayment, no orphan or double reversals, 10-digit unique receipts.
- Student search was a sequential scan (`lower()` + `strpos`): now escaped `ILIKE` backed by
  `pg_trgm` GIN indexes (migration creates the extension); the literal-wildcard regression test
  stayed green and an index-existence test was added.
- Huge page numbers overflowed int32 in `(page-1)*pageSize` and returned 500: paging now
  computes the skip in long and returns an empty page (with the real total) past the end;
  covered on students, programs, student payments and both collection lists.
- Quoted JSON numbers (`"100"` for a Taka amount) were silently coerced by the web defaults:
  strict number handling now rejects them with the friendly validation message.
- An unbounded client `X-Request-Id` was echoed into the response header and surfaced as a
  502 at the balancer: only a bounded ASCII token shape is accepted, anything else is replaced.

UI:
- The Setup branch form posted the wrong field names: fixed and retested.
- The admission preview did not render after save: fixed.
- The reversal reason was not enterable, then not displayed on details: both fixed.
- A stale remembered branch could be used after a reset: validated against the server.
- After the TypeScript rewrite, a failed branch load cleared the selection: fixed with unit tests.
- A network outage was shown as "not found" on receipt/details: fixed.
- Admin setup moved out of the cashier dashboard into its own `/admin` route.
- The branch selector is hidden on `/admin`.
- Comma-separated course entry became a draft list with add, edit and remove.
- Wide tables forced the mobile viewport open: they now scroll inside their card.
- Print CSS verified in print media; a student name containing HTML is rendered as text.
- Frontend component tests added (CourseBreakdown allocation rendering, Pager navigation/empty state, guarded-mutation double-click) with jsdom stubs for Mantine's ResizeObserver/matchMedia; the double-click test initially asserted synchronously and was corrected to await the async mutation start.
- Free-course (fee 0) handling was inconsistent: the API accepted 0 but the program-draft validator and both admin fee inputs still enforced >= 1 (and the draft validator would have turned an empty fee into 0). All three now agree: deliberate 0 valid, empty invalid. The receipt page also showed "not found" for network/server errors; only a real 404 says that now, mirroring student details.
- `npm audit` reported 12 vulnerabilities including a high in the production tree (`react-router`): upgraded `react-router-dom` to 7.18.7 and `vitest`/`@vitest/coverage-v8` to 5.1.2 - audit is now clean and suites/build re-verified on the new majors.
- Enrollment course order depended on EF collection order (nondeterministic): responses now sort by course name, covered by an ordering assertion. Payment/reversal rollback failures were swallowed by empty catches: logged at Debug. The UI payment idempotency key now retires after a definitive 4xx (server recorded nothing, so an edited retry is a new intent) while staying pinned across ambiguous network/5xx failures.
- Whole-Taka inputs no longer accept decimals.
- The UI was functional but plain: a small design system and restyled screens were added with no behavior change (E2E still passes, no overflow at 390 px).
- Student details lacked the course-wise fee/discount/payable table the brief requires: a shared component now renders it, and the payments table shows branch names.
- `CORS_ORIGINS` was read by the backend but never forwarded by Compose: `.env.example` plus Compose interpolation added and verified with a custom origin.
- A mobile was treated as one person and a later admission overwrote the name: each enrollment now stores its own name/mobile snapshot (migration), the master row is never updated, and the identity test asserts it.
- The payment branch was only accepted as a header: a `branchId` body field is accepted too.
- Amounts above 100 million returned 400 before the due check: the DTO upper bound was removed, so over-due payments return 422.
- Paged queries had no tiebreaker: the id was added to every ordering.
- `DECISIONS.md` was a changelog with duplicated numbering, stale counts and session-log headings: rewritten as a decisions document, with the correction history kept here.

Tooling, docs and operations:
- CI ran `dotnet test --no-restore` on an unrestored project: fixed.
- CI gained a `dotnet format` gate (code formatted locally first; only 4 files needed changes), report-only coverage artifacts (coverlet Cobertura backend, Vitest Cobertura frontend - both runs verified locally, no thresholds until a baseline exists), and a Playwright E2E job using the same Docker profile as local runs with report collection from the stopped container on failure.
- CI's Vitest run collected the Playwright spec: excluded via `vitest.config.ts`.
- The load test was not repeatable within a ~17 minute window: full timestamp used.
- `DATABASE_URL` was ignored when appsettings had a connection string: resolver added.
- Redis outage caused slow reads and no recovery: connected check plus reconnect flush.
- Docs contradicted the code in several places (Repository layer, "no idempotency",
  Vite preview, "outbox safe", stale counts): all corrected.
- OpenAPI was mapped in Production and `/health` answered 200 with the database down: OpenAPI is development-only and `/health` returns 503 when PostgreSQL is unreachable (Redis alone stays 200).
- Live UI updates depended solely on the RabbitMQ consumer chain: commits now also push a best-effort hub notification directly (2s timeout, backplane fan-out), so a broker outage no longer stales the UI.
- The Hangfire dashboard accepted its token in the query string (which lands in access logs): header-only now. `AllowedHosts: "*"` replaced with an env-driven host allowlist.
- `.env.example` shipped a sample Hangfire dashboard token: now empty (loopback-only) with a warning comment.
- `InvalidateStudentAsync` was a no-op cache method implying invalidation that never happened: removed from the interface and all call sites.
- Backup/restore drill re-run on the final code: `scripts/backup.sh` then `scripts/restore.sh` on the running stack; payment/enrollment counts identical before and after (904/904), receipt sequences intact, `/health` healthy. Load evidence refreshed: single-instance and 3-replica runs both 100 created / 900 rejected / 0 gaps (see README).
- `AI_USAGE.md` was too long and self-contradictory: rewritten short.
- Commits were authored by a placeholder identity: metadata rewritten, content unchanged.

## Checked, no defect

Malformed JSON and invalid UTF-8 (400), empty body (400), CORS preflight, whitespace-only
names and reasons (400), cached versus DB timestamps, duplicate course IDs (charged once),
100% discount (payable 0, payment 422), idempotency-key length, reversed receipt reason,
clean-clone deployment, back-to-back load tests, Bengali student names, leading-zero branch
codes, XSS attempts, narrow viewports, print media, and the first-run empty-database flow.

## Requested improvements delivered

- Cashier UX: live admission totals, receipt panel after payment, two-step reversal,
  full-due shortcut, Enter submit, aria-live banners, loading and empty states.
- Pagination on the student list, payment history, collection rows and program list.
- Duplicate-admission warning and a returning-student hint.
- A branch-scoped cashier dashboard, an all-branch admin dashboard, and Alt+1..6 keyboard navigation.
- Bengali localization: deliberately not done (needs reviewed client terminology).
- Horizontal scaling without an override file: the balancer owns the API port, and `--scale backend=3` was verified with even request distribution, no receipt gaps and single outbox dispatch.
- Connection-pool exhaustion under 3 replicas returned 500s; the per-instance pool is now capped at 20, and the same 300-request burst returns all 200 with zero PostgreSQL refusals.
- Deployment portability hooks: runtime frontend config, readiness endpoint, migrations-only mode. Platform manifests are intentionally out of scope.

## Open items (cannot be closed inside this assignment)

- Authentication, roles, and protecting `/admin`: the brief explicitly requires no login.
- TLS termination: deployment edge, not application code.
- Offsite backups, monitoring dashboards and alerts: scripts and docs exist, infrastructure is the client's.
- Production RabbitMQ HA (multi-node/managed cluster): the broker, quorum queues, retry and DLQ are implemented and verified on the single-node dev broker, which is **not** node-level HA; see OPERATIONS.md section 8 for the production topology.
- Payment gateway integration and settlement reconciliation: external provider decision.
- HA PostgreSQL, read replicas, partitioning: scale and infrastructure.
- Bengali localization and an accessibility pass: optional product work.
- Rate limiting or a WAF: edge deployment.

## Verification snapshot

- 76 backend tests (60 real-PostgreSQL integration plus 16 unit), green under three server timezones.
- 30 frontend tests (25 unit plus 5 component/hook) and 2 Playwright browser tests.
- 47 live edge-probe checks on a fresh database.
- Load test: 100 created, 900 rejected with 422, 0 errors, 0 receipt gaps, 0 duplicates.
- Mixed load mode (concurrent payments + reversals, self-verified accounting): 100 created, 140 rejected 422, 40 reversed + 40 duplicate-reversal 409s, report totals exact (70,000 / 40,000 / net 30,000), receipts 1-100 gapless, zero due mismatches - single instance and 3 replicas.
- Migrations verified up, down to zero, and up again.
- Clean clone runs the full stack.
- GitHub Actions: current main is green, confirmed via the GitHub API after the Tier-2 workflow landed - the format gate, backend/frontend coverage steps and the Playwright E2E job all pass remotely (runs for `f059b9f` and the subsequent audit-loop commits succeeded). Historically 1 of the first 40 runs failed (`9cd5ee6`, Vitest collected the Playwright spec, fixed in `31b307d`).
