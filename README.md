# Student Fee & Due Ledger - README

## Quick start

```bash
docker compose up --build
```

- Frontend: http://localhost:5173
- Backend: http://localhost:8080
- Optional: copy `.env.example` to `.env` first.

A production-style **Student Fee & Due Ledger** for an IT training institute with multiple branches.
Cashiers enroll students, collect fees, issue gap-free branch-coded receipts, reverse mistakes,
and reconcile daily collections. Built with .NET 10, PostgreSQL, Redis and RabbitMQ, plus React 18 + TypeScript with TanStack Query for server state.

## Requirements (and what does not work)

The app and the tests run entirely in Docker, so the commands are the same on Linux, macOS and
Windows (PowerShell, CMD or WSL):

- Docker Engine or Docker Desktop with **Compose v2** (`docker compose version` must work): runs the app and the tests.
- Free ports `8080` and `5173` (change with `BACKEND_PORT` / `FRONTEND_PORT`).
- Node 18+ (optional): only for running the load test or frontend tests on the host. Verified with Node 22 and 26.

What does **not** work:
- Docker without the Compose v2 plugin (`docker-compose` v1 is not used).
- The **.NET 8 SDK**: the backend targets `net10.0` (any .NET 10 SDK works).
- **Node older than 18** for the frontend tooling (Vite 6 requires Node 18+).
- Running the app without Docker unless you install PostgreSQL and Redis yourself.

The Docker commands below were verified on Linux; they use the same Compose syntax on every OS.

## Configuration

Optional: copy `.env.example` to `.env` (git-ignored) to change ports, API URL, CORS origins or
connection strings:

- Linux / macOS: `cp .env.example .env`
- Windows PowerShell: `Copy-Item .env.example .env`
- Windows CMD: `copy .env.example .env`

If you change a port, update its pair: `BACKEND_PORT` with the port in `VITE_API_URL`, and
`FRONTEND_PORT` with the origin(s) in `CORS_ORIGINS`. They mean different things: `VITE_API_URL`
is what the browser calls, `CORS_ORIGINS` is where the browser loaded the page from.

Stop with `docker compose down`; add `-v` to also erase the database and Redis data.

`VITE_API_URL` is a **build-time** fallback (Vite inlines it) and can be overridden at runtime by
`/config.js`; rebuild the frontend image to change the baked value. Database and Redis connections
are environment variables: `DATABASE_URL` (key-value or `postgres://` URI) or
`ConnectionStrings__DefaultConnection`, and `REDIS_URL` or `Redis__ConnectionString`. Browser
origins are an allowlist: localhost/127.0.0.1 by default, or set `CORS_ORIGINS` (comma separated)
for a deployed frontend. The backend also allowlists `Host` headers (`ALLOWED_HOSTS`,
semicolon separated; default covers localhost, 127.0.0.1 and the compose service names) - add
your real hostname when deploying behind a domain.

**No login** - pick your branch from the dropdown at the top; payments are recorded under it.

## Screens

- `/` - Admission: enter name/mobile, program, courses, discount %, then see course-wise fee, discount and payable.
- `/students` - Student list: search by name or mobile; see payable, collected and due.
- `/students/:studentId` - Student details: course-wise fee/discount/payable breakdown, payment history with receipts, "Take money" form (amount plus optional time, Enter submits, full-due shortcut), immediate receipt panel after payment, and a two-step reversal with a required reason.
- `/dashboard` - Dashboard: today's collected, reversed and net for the cashier's selected branch, with the latest payments.
- `/collection` - Daily collection: pick a Dhaka day to see collected, reversed and net with rows, reversal rows, receipt reprint, and the branch due report by program.
- `/receipts/:receiptNo` - Receipt: printable receipt for a payment (also reached from student details and collection rows).
- `/admin` - Admin setup: create branches, create programs with a draft course list, change course fees.

Keyboard shortcuts: `Alt+1` admission, `Alt+2` students, `Alt+3` collection, `Alt+4` branch dashboard, `Alt+5` admin setup, `Alt+6` admin dashboard. Long lists are paginated.

The `studentId` in routes and API paths is an enrollment id: one admission, not one person.

The admin area is a separate route (`/admin`), not a tab in the cashier dashboard. Its dashboard (`/admin/dashboard`) shows today's collected, reversed and net for every branch, which is management information rather than something a cashier needs; the cashier's own dashboard is branch-scoped. There is **no login** (per the brief), so it is unprotected here; a real deployment would put auth in front of it.

## API (the brief's exact contract, plus bonuses)

1. `POST /branches` - create a branch
2. `GET /branches` - all branches
3. `POST /programs` - create a program with courses
4. `GET /programs` - all programs with current fees
5. `PATCH /courses/{courseId}` - change a course fee
6. `POST /students` - admission
7. `GET /students` - all students with due (`?search=` by name or mobile)
8. `GET /students/{studentId}` - one student's full account
9. `POST /students/{studentId}/payments` - take money (branch via `X-Branch-Id` header or `branchId` body; omit both to use the enrollment branch; optional `Idempotency-Key`)
10. `POST /payments/{paymentId}/reversal` - reverse a payment
11. `GET /branches/{branchId}/collections?date=YYYY-MM-DD` - daily collection

Bonuses (documented extras):

- `GET /branches/{branchId}/dues` - due by program
- `GET /receipts/{receiptNo}` - printable receipt / reprint
- `GET /ops/outbox/dead-letters` + `POST /ops/outbox/{eventId}/replay` - terminal outbox failures and controlled replay (original event id preserved)

Example flow (`curl`, bash/zsh; ids and codes shown once, reuse the returned ones):

```bash
API=http://localhost:8080
curl -s -X POST $API/branches -H 'Content-Type: application/json' \
  -d '{"code":"01","name":"Dhaka"}'
curl -s -X POST $API/programs -H 'Content-Type: application/json' \
  -d '{"name":"Web Development - Spring 2027 Batch","courses":[{"name":"Frontend","feeAmount":3000},{"name":"Backend","feeAmount":4000}]}'
# then, with the returned program/course/branch ids:
curl -s -X POST $API/students -H 'Content-Type: application/json' \
  -d '{"studentName":"Ayesha Rahman","mobile":"01712345678","branchId":"<branchId>","programId":"<programId>","courseIds":["<courseId>"],"discountPercent":15}'
curl -s -X POST $API/students/<studentId>/payments -H 'Content-Type: application/json' \
  -H 'X-Branch-Id: <branchId>' -d '{"amount":1000}'
curl -s -X POST $API/payments/<paymentId>/reversal -H 'Content-Type: application/json' \
  -d '{"reason":"Wrong amount"}'
curl -s "$API/branches/<branchId>/collections?date=2026-12-09"   # a Dhaka (Asia/Dhaka) day
```

Core rules: integer Taka; discount 0–100 with max 2 decimals, rounded half-up; fee snapshots frozen at
admission; `due = payable − non-reversed payments`; overpayment → **422**; receipts are 10 digits,
branch-coded, sequential, gap-free and unique even under concurrency; payments immutable, one
reversal only (409 on second); collection day = Asia/Dhaka (UTC+6) regardless of server timezone.

## Production

This repo also includes what a client deployment needs beyond the assignment:

- **Idempotent payments** - an optional `Idempotency-Key` header; a retry returns the original payment (200) instead of creating a second one.
- **Printable receipts** - `/receipts/:receiptNo` in the UI, reachable from student details and the collection report, with print-only styling.
- **Structured logs + correlation id** (`X-Request-Id`), health endpoints reporting PostgreSQL and Redis.
- **nginx** serving the built SPA as a non-root container (with React Router fallback). Base images are pinned to verified release lines (the ASP.NET runtime tag floats within its major/minor line).
- **Event-driven messaging:** the transactional outbox is published to RabbitMQ (durable topic exchange, quorum queue, publisher confirms, mandatory routing) and consumed idempotently (inbox dedupe, bounded retries with backoff, dead-letter queue). Delivery is at-least-once, never exactly-once.
- **Real-time updates:** a SignalR hub with a Redis backplane pushes branch change notifications; the React client refetches on reconnect to recover missed ones.
- **Persistent jobs:** Hangfire on PostgreSQL runs recurring outbox retention, receipt-integrity checks and notification cleanup, with a token-protected dashboard at `/hangfire`.
- **Observability:** OpenTelemetry traces and metrics (ASP.NET Core, runtime, RabbitMQ, Npgsql sources, plus `ledger.*` meters) exported over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. An opt-in profile additionally exposes a Prometheus `/metrics` endpoint and brings up Prometheus (with alert rules) and Grafana with a provisioned ledger dashboard: `OTEL_PROMETHEUS_ENABLED=true docker compose --profile observability up -d`, then Grafana at http://localhost:3000 (admin password `GRAFANA_ADMIN_PASSWORD`, default `admin` - local only). Verified end-to-end: payment → Prometheus query → dashboard; the endpoint does not exist when the flag is off.
- **Runbook** in [`OPERATIONS.md`](OPERATIONS.md) plus `scripts/backup.sh` / `scripts/restore.sh`.
- **Portable deployment hooks**: the frontend API URL can be overridden at runtime (`/config.js`), probes can use `/health/live` and `/health/ready`, and migrations can run as a separate step (`--migrate-only` with `RUN_MIGRATIONS=false` on the instances). Actual Kubernetes or AWS manifests are deliberately not part of this assignment; OPERATIONS lists the changes a team would make.
- **Horizontal scaling**: the backend has no host port; nginx owns `BACKEND_PORT` and fronts it, so scaling needs no override file:
  ```bash
  docker compose up -d --scale backend=3
  ```
  All replicas share one PostgreSQL and Redis, so receipts stay gapless and payments serialize in the database. Cap each instance's connection pool (the default here is 20) so replicas together stay under PostgreSQL `max_connections`.

Still required before a real go-live: authentication/roles (the brief forbids a login here), TLS, `CORS_ORIGINS` set to the real origin, and backups/monitoring per the runbook.

## Tests

76 backend tests - 60 xUnit integration tests against a real PostgreSQL plus 16 unit cases
(mocked cache/logger with Moq, in-memory DbContext, connection-string parsing). Integration coverage: discount rounding, fee snapshot immutability,
receipt format/sequence/no gap after failed payment, concurrent payments on one student, concurrent
payments across branches, reversal-once + report stability, future `receivedAt` rejection,
**cross-day reversal reporting at the original branch**, **byte-for-byte payment immutability**,
the **branch due report**, **idempotent payment replay**, **receipt reprint** and the
**trigram search indexes** themselves.
Plus 30 Vitest tests: 25 unit tests for Dhaka-time conversion, course-wise discount allocation
and the program course draft, and 5 component/hook tests (CourseBreakdown rendering, Pager,
guarded-mutation double-click). GitHub Actions runs a format gate, both suites with
report-only coverage artifacts, and the Playwright E2E job using the same Docker profile.

### Run the tests with Docker only (recommended, same command on every OS)

```bash
docker compose -f docker-compose.test.yml run --rm backend-tests
docker compose -f docker-compose.test.yml run --rm frontend-tests
docker compose -f docker-compose.test.yml down -v
```

No .NET SDK, Node or PostgreSQL is needed on the host for this.

### Run the browser E2E tests (Playwright, optional)

Docker only, no host browser or Node needed:

```bash
BACKEND_PORT=18090 docker compose -p ledger-e2e --profile e2e up --build \
  --abort-on-container-exit --exit-code-from playwright playwright
docker compose -p ledger-e2e down -v
```

Chromium runs inside the official Playwright container against a disposable Compose project, so the
main stack and its data are untouched. The two specs cover the cashier flow (admission → payment →
reversal → collection → receipt) and the admin flow (draft courses → create program → change fee).

### Or run them on the host

Requires the **.NET 10 SDK**, **Node 18+** and a reachable PostgreSQL (Redis is not needed).
Start a database if you do not have one: `docker run --rm -d --name ledger-test-db -e POSTGRES_PASSWORD=postgres -e POSTGRES_USER=postgres -e POSTGRES_DB=ledger -p 55432:5432 postgres:16.15-alpine` (port 55432 avoids clashing with an existing PostgreSQL on 5432; if it is busy, change both the port and `DATABASE_URL`).

Backend (the env-var syntax differs per shell):

```bash
# Linux / macOS (bash, zsh)
cd backend
DATABASE_URL=postgres://postgres:postgres@localhost:55432/ledger dotnet test tests/Ledger.Tests.csproj
```

```powershell
# Windows PowerShell
cd backend
$env:DATABASE_URL="postgres://postgres:postgres@localhost:55432/ledger"
dotnet test tests/Ledger.Tests.csproj
```

```bat
:: Windows CMD
cd backend
set DATABASE_URL=postgres://postgres:postgres@localhost:55432/ledger
dotnet test tests/Ledger.Tests.csproj
```

Frontend (same on every OS):

```bash
cd frontend
npm install
npm test
```

Test config: the database must be empty-ish (the fixture applies migrations and clears tables).
Existing local databases are upgraded by the included migrations (`DropPaymentIsReversedFlag`,
`StudentsTable`, `PaymentIdempotencyKey`); no `down -v` is required.

## Load test

Same command on every OS, no Node needed - it runs inside the Compose network (the app stack is
started if it is not already running):

```bash
docker compose --profile loadtest run --rm loadtest
```

If you prefer to run it on the host, you need Node 18+ and the app running:

```bash
node loadtest/loadtest.js http://localhost:8080
```

It creates a branch, a program, 100 students, then fires **1,000 full-due payment attempts through a 50-worker concurrent pool** (10 attempts per student).

### Verified result (local run)

```json
{
  "branchCode": "24",
  "students": 100,
  "paymentsAttempted": 1000,
  "created": 100,
  "rejected422": 900,
  "other": 0,
  "otherCodes": {},
  "receiptsChecked": 100,
  "firstReceipt": 1,
  "lastReceipt": 100,
  "gaps": 0,
  "duplicates": 0,
  "wallSeconds": "3.6"
}
```

Exactly one successful payment per student, 900 overpayments rejected with 422, **zero 500s**,
receipt numbers 1–100 with **no gaps and no duplicates**. The same script against a 3-replica
stack (`docker compose up -d --scale backend=3`, load script run on the host against the
balancer) produced the identical correctness result — 100 created, 900 rejected, no gaps or
duplicates across instances (branch `22`, 5.4s wall on a single-host Docker setup).

Mixed mode exercises payments **and** reversals concurrently and verifies its own accounting
(collection totals, gapless receipts despite reversals, per-student dues):

```bash
node loadtest/loadtest.js http://localhost:8080 mixed
# or inside Compose: docker compose --profile loadtest run --rm loadtest node loadtest.js http://lb:8080 mixed
```

Verified result (single instance, then repeated against 3 replicas with identical
invariants): 240 attempts → 100 created, 140 rejected (422), 80 reversal attempts → 40 reversed
+ 40 rejected (409), report collected 70,000 / reversed 40,000 / net 30,000, receipts 1–100
with no gaps or duplicates, zero due mismatches (3.6s single, branch `62`; 4.4s scaled, branch `28`).

## Project layout

```
backend/
  Controllers/  LedgerController (11 endpoints + bonus)
  Services/     LedgerService facade + Setup/Enrollment/Payment/Report services, CacheService,
                Messaging (outbox publisher/consumer), MaintenanceJobs, LedgerLive, domain exceptions
  Data/         LedgerDbContext + migrations (and a design-time factory for EF tooling)
  Models/       Student, Branch, Counter, TrainingProgram, Course, Enrollment, Payment, Reversal, OutboxEvent, InboxEvent, Notification
  Dtos/         request/response records
  Middleware/   exception handling, request logging
  tests/        60 integration + 16 unit cases
frontend/
  src/
    lib/          typed api client, domain types, Dhaka time, money/discount, program draft (+ unit tests)
    hooks/        TanStack Query hooks and the guarded-mutation wrapper
    context/      shared branch + banner state
    components/   header, cashier nav, status banners
    pages/
      cashier/    admission, students, student details, daily collection, dashboard, receipt
      admin/      admin setup + admin dashboard (forms, program list)
loadtest/       load test script
docker-compose.test.yml  OS-independent test runner (Docker only)
scripts/        backup.sh, restore.sh
OPERATIONS.md   production runbook (deploy, backup, monitoring, incidents)
DECISIONS.md    assumptions, trade-offs, production changes
AI_USAGE.md     AI assistance disclosure
AUDIT.md        tracked audit ledger: findings, fixes, evidence, open items
```

## License note

Mantine 7 and Tabler icons are MIT; EF Core, Npgsql, StackExchange.Redis and ASP.NET Core are open
source. No proprietary or restricted-license dependency is used.
