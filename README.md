# Student Fee & Due Ledger — README

A production-style **Student Fee & Due Ledger** for an IT training institute with multiple branches.
Cashiers enroll students, collect fees, issue gap-free branch-coded receipts, reverse mistakes,
and reconcile daily collections. Built with .NET 10, PostgreSQL, Redis and React 18.

## Quick start

```bash
docker compose up --build
```

- Frontend: http://localhost:5173
- Backend: http://localhost:8080 — health `/health`, OpenAPI `/openapi/v1.json`

Only Docker is required. Database and Redis connections are environment variables: `DATABASE_URL` (key-value or `postgres://` URI) or `ConnectionStrings__DefaultConnection`, and `REDIS_URL` or `Redis__ConnectionString`.

**No login** — pick your branch from the dropdown at the top; payments are recorded under it.

## Screens

| Route | Screen | What you can do |
|---|---|---|
| `/` | Admission | Enter student name/mobile, program, courses, discount % → see course-wise fee, discount, payable |
| `/students` | Student list | Search by name or mobile; see payable / collected / due |
| `/students/:studentId` | Student details | Fee breakdown, payment history with receipts, "Take money" form (amount + optional time), Reverse button with a required reason |
| `/collection` | Daily collection | Pick a Dhaka day → collected, reversed, net, with rows; branch due report by program |
| `/admin` | Admin setup | Create branches, programs with a draft course list, change course fees |

The admin area is a separate route (`/admin`), not a tab in the cashier dashboard. There is **no login** (per the brief), so it is unprotected here; a real deployment would put auth in front of it.

## API (exact contract from the brief)

| # | Method | Path | Purpose |
|---|---|---|---|
| 1 | POST | `/branches` | create branch |
| 2 | GET | `/branches` | all branches |
| 3 | POST | `/programs` | program with courses |
| 4 | GET | `/programs` | all programs with current fees |
| 5 | PATCH | `/courses/{courseId}` | change course fee |
| 6 | POST | `/students` | admission |
| 7 | GET | `/students` | students with due (`?search=`) |
| 8 | GET | `/students/{studentId}` | full account |
| 9 | POST | `/students/{studentId}/payments` | take money (`X-Branch-Id`; optional `Idempotency-Key`) |
| 10 | POST | `/payments/{paymentId}/reversal` | reverse payment |
| 11 | GET | `/branches/{branchId}/collections?date=YYYY-MM-DD` | daily collection |
| bonus | GET | `/branches/{branchId}/dues` | due by program |
| bonus | GET | `/receipts/{receiptNo}` | printable receipt / reprint |

Core rules: integer Taka; discount 0–100 with max 2 decimals, rounded half-up; fee snapshots frozen at
admission; `due = payable − non-reversed payments`; overpayment → **422**; receipts are 10 digits,
branch-coded, sequential, gap-free and unique even under concurrency; payments immutable, one
reversal only (409 on second); collection day = Asia/Dhaka (UTC+6) regardless of server timezone.

## Production

This repo also includes what a client deployment needs beyond the assignment:

- **Idempotent payments** — an optional `Idempotency-Key` header; a retry returns the original payment (200) instead of creating a second one.
- **Printable receipts** — `/receipts/:receiptNo` in the UI, reachable from student details and the collection report, with print-only styling.
- **Structured logs + correlation id** (`X-Request-Id`), health endpoints reporting PostgreSQL and Redis.
- **nginx** serving the built SPA as a non-root container (with React Router fallback), and base images pinned to verified versions.
- **Runbook** in [`OPERATIONS.md`](OPERATIONS.md) plus `scripts/backup.sh` / `scripts/restore.sh`.

Still required before a real go-live: authentication/roles (the brief forbids a login here), TLS, a CORS allowlist, and backups/monitoring per the runbook.

## Tests

33 backend tests — 23 xUnit integration tests against a real PostgreSQL plus 10 unit cases
(mocked cache/logger with Moq, in-memory DbContext, connection-string parsing). Integration coverage: discount rounding, fee snapshot immutability,
receipt format/sequence/no gap after failed payment, concurrent payments on one student, concurrent
payments across branches, reversal-once + report stability, future `receivedAt` rejection,
**cross-day reversal reporting at the original branch**, **byte-for-byte payment immutability**, and
the **branch due report**. Plus 13 Vitest unit tests for Dhaka-time conversion, course-wise discount allocation and the program course draft (run with `npm test`).

Run them (requires the .NET 10 SDK / Node 22 on the host; the app itself only needs Docker):

```bash
# backend integration + unit tests (PostgreSQL must be reachable)
cd backend
DATABASE_URL=postgres://postgres:postgres@localhost:5432/ledger dotnet test tests/Ledger.Tests.csproj

# frontend unit tests
cd frontend
npm install
npm test
```

Test config: `DATABASE_URL` must point to an empty-ish Postgres (the fixture applies migrations and
clears tables). Redis is optional — the app degrades gracefully. Existing local databases are
upgraded by the included migrations (`DropPaymentIsReversedFlag`, `StudentsTable`, `PaymentIdempotencyKey`);
no `down -v` is required.

## Load test

```bash
node loadtest/loadtest.js http://localhost:8080
```

It creates a branch, a program, 100 students, then fires **1,000 full-due payment attempts through a 50-worker concurrent pool** (10 attempts per student).

### Verified result (local run)

```json
{
  "branchCode": "77",
  "students": 100,
  "paymentsAttempted": 1000,
  "created": 100,
  "rejected422": 900,
  "other": 0,
  "receiptsChecked": 100,
  "firstReceipt": 1,
  "lastReceipt": 100,
  "gaps": 0,
  "duplicates": 0,
  "wallSeconds": "2.1"
}
```

Exactly one successful payment per student, 900 overpayments rejected with 422, **zero 500s**,
receipt numbers 1–100 with **no gaps and no duplicates**.

## Project layout

```
backend/
  Controllers/  LedgerController (11 endpoints + bonus)
  Services/     LedgerService, CacheService, OutboxWorker, domain exceptions
  Data/         LedgerDbContext + migrations
  Models/       Student, Branch, Counter, TrainingProgram, Course, Enrollment, Payment, Reversal, OutboxEvent
  Dtos/         request/response records
  Middleware/   exception handling, request logging
  tests/        23 integration + 10 unit cases
frontend/
  src/
    lib/          api client, Dhaka time, money/discount, program draft (+ unit tests)
    context/      shared branch + setup state
    components/   header, cashier nav, status banners
    pages/
      cashier/    admission, students, student details, daily collection
      admin/      admin page + its own components (forms, program list)
loadtest/       load test script
scripts/        backup.sh, restore.sh
OPERATIONS.md   production runbook (deploy, backup, monitoring, incidents)
DECISIONS.md    assumptions, trade-offs, production changes
AI_USAGE.md     AI assistance disclosure
```

## License note

Mantine 7 and Tabler icons are MIT; EF Core, Npgsql, StackExchange.Redis and ASP.NET Core are open
source. No proprietary or restricted-license dependency is used.
