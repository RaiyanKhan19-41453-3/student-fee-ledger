# AI Usage Disclosure

Built with AI assistance (Claude in the OpenCode harness) for scaffolding, drafts and review.
All decisions were checked against the visual PDF and verified by running the app and tests.

## What AI was used for

- .NET 10 / EF Core project layout, migrations, Dockerfiles, compose, GitHub Actions.
- Drafting the domain models and the layered service/controller structure.
- Receipt allocation design discussion (why PostgreSQL sequences burn numbers on rollback).
- React + Mantine screens, Redis cache service, outbox worker.
- Integration tests, Moq-based unit tests and the load test script.

## Where AI erred and how it was caught

| AI mistake | How it was caught / fixed |
|---|---|
| `Program` entity name clashed with the top-level `Program` class. | Renamed to `TrainingProgram`. |
| Raw SQL used `"BranchReceiptCounters"` but EF created the table as `"Counters"`. | Browser/API 500 showed `relation does not exist`; fixed the SQL. |
| Overpayment threw `ConflictException` (409); the brief requires **422**. | Test asserted 422 and failed; added `OverpaymentException` with status 422. |
| `GetStudentAsync` built the response from an unloaded `Payments` navigation → paid/due showed 0. | Concurrency test caught `TotalPaid=0`; pass the computed paid sum explicitly. |
| Test fixture set `DATABASE_URL` but appsettings `DefaultConnection` took precedence → tests hit the wrong DB. | Duplicate branch codes from earlier runs exposed it; fixture now sets `ConnectionStrings__DefaultConnection`. |
| Test codes collided (2-digit branch codes). | Deterministic code allocator + cleanup of tables in fixture. |
| Cache invalidation only cleared `branches:*`, leaving stale programs. | Added `programs:*` invalidation. |
| Load test with 200 workers caused DB command timeouts (500s) from lock waits. | Raised command timeout to 90s, reduced to 50 workers — realistic "hundreds per minute", 0 errors. |
| Test assumed course order matched insertion; API returns alphabetical. | Resolve the snapshot course by name in assertions. |
| **Second audit:** `Payment.IsReversed` flag mutated the "immutable" payment. | Removed the column via a migration; reversal state derived from the `Reversal` table only; added a byte-for-byte immutability test. |
| **Second audit:** collection report searched for reversals only among payments received that same day — cross-day reversals were invisible. | Rewrote the query by `ReversedAt` day + original payment branch; added a cross-day test. |
| **Second audit:** `new Date(datetime-local).toISOString()` used the cashier's PC timezone; report date default used UTC date. | Added explicit Dhaka wall-clock helpers + 4 Vitest tests. |
| **Second audit:** double-click relied on React state (`busy`) only. | Added a synchronous `useRef` action lock. |
| **Second audit:** raw 400 validation bodies not shown in the UI. | Client extracts `errors` messages; added an error boundary. |
| **Second audit:** outbox workers on multiple instances could dispatch the same event. | `FOR UPDATE SKIP LOCKED`. |
| **Second audit:** README title still said "School Admission System". | Corrected. |

## Verification performed

- Read all 4 PDF pages as rendered images to confirm the rules (text extraction was cross-checked).
- `docker compose up --build` and a full browser walkthrough: setup → admission → payment → reversal → collection report.
- UI bug found in walkthrough: student detail initially showed wrong paid/due (fixed before final).
- Backend: 16/16 tests (10 integration + 6 mocked unit cases), 4/4 frontend time tests, frontend build, API error codes (400/404/409/422) verified live.
- Load test: 1,000 payments → 100 created, 900 × 422, no gaps/duplicates in receipt numbers.
- Second audit of every PDF rule line-by-line, including the cross-day reversal rule and "payment cannot be changed".

## Principle

AI drafts, the author verifies. Every rule in the brief was checked against live behaviour, and every
claim in README/DECISIONS is backed by a command or a test result.
