# AI Usage Disclosure

Built with an AI coding assistant in the OpenCode harness for scaffolding, drafts and review.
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
| **Third audit:** Setup branch form sent `{bcode,bname}` while the API expects `{code,name}` → branch creation from the UI always failed with 400. | Real browser test reproduced it; form now maps the fields; branch creation verified end-to-end. |
| **Third audit:** after Save admission the preview was keyed on `detail.enrollment`, but the API returns a bare enrollment → the required course-wise fee/discount/payable preview never rendered. | Wrapped the response and stayed on the Admission tab; verified in the browser. |
| **Third audit:** reversal reason was not enterable (UI always sent a default), though the brief requires a written reason. | Added a required reason field; Reverse stays disabled until it is filled; verified one reversal after a double-click. |
| **Third audit:** a branch remembered in localStorage could be stale after a DB reset, so payments would target a non-existent branch. | Setup refresh now validates the remembered branch against the server list. |
| **Third audit:** `/branches/{unknown}/collections` returned an empty 200 while `/dues` returned 404. | Collection now returns 404 for an unknown branch. |
| **Third audit:** `char.IsDigit` accepted Bengali digits in branch codes, which would break the numeric 10-digit receipt rule. | ASCII-only validation. |
| **Third audit:** receipt sequence at 100 million would silently produce an 11-digit receipt. | Explicit `RECEIPT_EXHAUSTED` guard. |
| **Third audit:** `CacheService` was scoped, reconnecting to Redis on every request. | Registered as a singleton (`ConnectionMultiplexer` is thread-safe). |
| **Fourth audit:** concurrent duplicate branch/program creation returned 500s (pre-check raced the unique index). | 12 parallel requests probed live; unique violation now maps to 409. |
| **Fourth audit:** duplicate course names in one program returned a 500. | Explicit validation → 400. |
| **Fourth audit:** CI ran `dotnet test --no-restore` on a test project that was never restored. | Test step now restores. |
| **Fourth audit:** DECISIONS claimed a Repository layer that does not exist. | Corrected to the actual Controller → Service → DbContext layering. |
| **Fifth audit:** outbox `FOR UPDATE SKIP LOCKED` ran without a transaction, so its locks were released immediately and the multi-instance guarantee was not real. | Worker now claims, marks and saves inside one transaction. |
| **Fifth audit:** the collection screen showed totals but not the reversal rows the API returns. | Added a reversal table; verified in the browser. |
| **Fifth audit:** whitespace-only names/reasons were suspected to bypass validation. | Probed live: `[Required]` trims, so they already return 400. No change. |
| **Review feedback:** many decisions (months/installments, search semantics, mobile uniqueness, cross-branch reversal, cashier identity, enrollment corrections, idempotency, course-wise discount) existed only in code or in the author's head, not in DECISIONS.md. | All ten are now documented explicitly; the backdating bound was enforced in code, search became case-insensitive, and course-wise discount was added as a tested display-only allocation. |
| **Sixth round:** review asked for the missing `EnrollmentCourses.CourseId` FK and a real Students table. | Added both. The first generated migration would have dropped the name/mobile columns before backfilling; it was rewritten to create Students, copy data, backfill, then drop. Verified on populated data (105 enrollments → 104 students, 0 orphans) and on a fresh DB. |
| **Sixth round:** concurrent admissions of the same mobile could collide on the new unique index. | The losing request retries once and reuses the winner's Student row; 10 parallel admissions → 1 Student, 10 Enrollments, all 201. |
| **Eighth pass:** `DATABASE_URL` was ignored whenever appsettings had a connection string, and Npgsql cannot parse a `postgres://` URI. | Reproduced live: a backend with only `DATABASE_URL` tried `localhost:5432` and failed. Added a resolver + unit tests; re-ran and it was healthy with real data. |
| **Eighth pass:** a Redis outage made every cache read wait for a timeout, and the app never recovered after a Redis restart. | Skip operations while disconnected, keep the multiplexer with `AbortOnConnectFail=false`; suite back to ~16s. |
| **Eighth pass:** model-validation 400s used a different JSON shape from all other errors. | Normalized to `{ error, message }`. |
| **Eighth pass:** a reversal reason like `"  a  "` passed the DTO's length check. | Trimmed and re-validated in the service. |
| **Ninth pass (author feedback):** creating a program required typing comma-separated course names and fees, which is error-prone. | Replaced with a draft course list (add / edit / remove rows before saving), validated by a pure `draftToCourses` helper with 4 unit tests; verified in the browser. |
| **Tenth pass (author feedback):** the admin setup lived in a tab of the cashier dashboard, and the whole app shared one form object across screens. | Split into React Router pages (`/`, `/students`, `/students/:id`, `/collection`, `/admin`) with per-page form state and a small shared context; all routes browser-tested. |
| **Eleventh pass (author feedback):** the admin header still showed "Cashier branch", and admin code sat next to cashier code in one file. | Header hides the branch selector on `/admin`; frontend reorganized into `lib/`, `context/`, `components/`, `pages/cashier/`, `pages/admin/` with admin-specific subcomponents; both admin forms re-tested in the browser. |
| **Twelfth pass:** production hardening was missing (receipt reprint, idempotent retries, Redis health, nginx, runbook). | Implemented all five; idempotency and receipt lookup are covered by integration tests, and the backup was restored into a scratch database to prove it. |
| **Seventh audit:** the lower bound added to `receivedAt` in round six rejected legitimate entries (minute-precision times just before enrollment, payments taken before admission was recorded). | Re-read the brief (only the future is forbidden) and removed the bound; policy documented instead of enforced. |

## Verification performed

- Read all 4 PDF pages as rendered images to confirm the rules (text extraction was cross-checked).
- `docker compose up --build` and a full browser walkthrough: setup → admission → payment → reversal → collection report.
- UI bug found in walkthrough: student detail initially showed wrong paid/due (fixed before final).
- Backend: 33/33 tests (23 integration + 10 unit cases), 13/13 frontend unit tests, frontend build, API error codes (400/404/409/422) verified live.
- Third audit: a 53-check edge-case probe (validation, receipts, concurrency-adjacent paths, cross-day reports, 404/409/422) passed completely, plus a fresh `docker compose down -v && up --build` and a browser re-test of branch creation, admission preview, reversal reason and double-click.
- Fourth audit: race probes (12 parallel duplicate requests), cached-vs-DB timestamp comparison, duplicate course names, CI restore review, and a full re-run on a fresh database: 53/53 probe checks, 20/20 backend tests, 4/4 frontend tests and the load test (100 created, 900 × 422, 0 errors, no gaps/duplicates).
- Fifth audit: PostgreSQL lock-semantics review of the outbox, live whitespace-validation probes, browser check of the collection reversal table, and 20/20 backend + 4/4 frontend tests re-run after the changes.
- Sixth round: Students table + CourseId FK; migration exercised on a populated database and a fresh one; 24/24 backend tests (including 10 parallel same-mobile admissions) and the load test re-run.
- Seventh audit: ran the hand-written `Down` migration with real data (Down restored name/mobile and dropped Students; Up rebuilt and relinked it), re-probed the backdating policy, and re-ran 23/23 backend tests and the edge probe.
- Eighth pass: connection-string resolver verified with a `DATABASE_URL`-only container; Redis degradation measured by test duration; a fresh-volume run gave 47/47 probe checks, 27/27 backend tests, 9/9 frontend tests and a clean load test.
- Twelfth pass: idempotent payment replay and receipt reprint verified by integration tests; nginx SPA routes and the receipt page checked in the browser; a database dump was restored into a scratch database.
- Load test: 1,000 payments → 100 created, 900 × 422, no gaps/duplicates in receipt numbers.
- Second audit of every PDF rule line-by-line, including the cross-day reversal rule and "payment cannot be changed".

## Principle

AI drafts, the author verifies. Every rule in the brief was checked against live behaviour, and every
claim in README/DECISIONS is backed by a command or a test result.
