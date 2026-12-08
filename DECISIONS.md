# Student Fee & Due Ledger - Decisions

Where the brief was silent, these are the choices made and why. Also notes production changes.

## Money & enrollment

1. **All amounts are integer Taka (`long`).** The brief says "সব টাকা পূর্ণটাকায়". Discount percent is `decimal(5,2)` (0–100, max 2 decimals), validated on input.
2. **Discount rounding is half-up** (`MidpointRounding.AwayFromZero`): 87.5 → 88. Matches the brief's example.
3. **Payable/discount/fee are frozen at enrollment.** `Enrollment` stores `TotalFee`, `DiscountAmount`, `TotalPayable`; each `EnrollmentCourse` stores its own `CourseName` + `FeeAmount` snapshot. `PATCH /courses/{id}` changes only the course's current fee, so already-enrolled students are unaffected. This directly satisfies rule 3.
4. **Duplicate course IDs on enrollment are removed** (`Distinct()`), so the same course can't be charged twice in one admission.

## Receipt numbers (the audit-critical rule)

5. **Format:** `branch code (2 digits) + zero-padded 8-digit sequence = exactly 10 digits`. The branch is identifiable from the number, as required. Codes are unique per branch.
6. **Gap-free and duplicate-free:** each branch has a `Counters` row with `LastNumber`. In `POST /students/{id}/payments`, the counter row and the enrollment row are locked with `SELECT ... FOR UPDATE` inside one transaction. The counter is incremented and the payment (with its receipt number) is inserted in the **same `SaveChangesAsync`**. If anything fails, the whole transaction rolls back, so the number is never burned. Failed/overpaid attempts therefore leave no gap - verified in the load test.
7. **No reuse after reversal:** a reversed payment keeps its receipt number; no counter is decremented. Reversal is a separate immutable row, unique per payment.

## Concurrency & immutability

8. **Per-student serialization:** both payment and reversal lock the *enrollment* row `FOR UPDATE` before computing due or checking reversal state. That blocks concurrent cashiers (and concurrent reversal) on the same student across multiple app instances. The lock lives in PostgreSQL, not in a process.
9. **Overpayment → 422** (`OverpaymentException`, not 409), with due computed *after* acquiring the student lock: `due = totalPayable − SUM(non-reversed payments)`. Verified by a 40-request concurrency test (10 succeed, 30 × 422).
10. **Payments are never edited or deleted.** Corrections are `POST /payments/{id}/reversal`. A second reversal is rejected with `409 ALREADY_REVERSED` (unique constraint on `Reversals.PaymentId` plus an explicit check).
11. **`receivedAt` cannot be in the future**, validated in UTC. When omitted, the server uses `now()`. Any past instant is accepted (see item 47).

## Dates & reports (Asia/Dhaka)

12. **Bangladesh is permanently UTC+6 (no DST).** A day boundary is computed as `DateOnly 00:00 − 6h` in UTC - no `TimeZoneInfo`/tzdata dependency, correct regardless of server timezone. Verified by running the full suite under `TZ=UTC`, `America/New_York` and `Asia/Dhaka` (38/38 in each), including a timestamp sent with a `+06:00` offset.
13. **Collection report** for a Dhaka day = payments whose `receivedAt` falls in that Dhaka day **minus** reversals whose `ReversedAt` falls in that same day, attributed to the **original payment's branch**. This satisfies "reversal counted on the reversal day at the original branch" and "a later reversal never rewrites a past report" - the historical payment row is untouched; only the reversal day's report shows the negative entry. (A *new* backdated payment does land on its entered day; see item 47.)
14. **UI shows all times converted to UTC+6** (`bdTime()` helper), independent of the cashier's computer timezone.

## Redis usage

15. **Redis caches read-heavy setup data** (`branches:all`, `programs:all`, 30-min TTL), invalidated on create/patch. Daily collection reports are deliberately **not** cached: a cache-aside read racing a payment commit could re-populate a stale financial report for the whole TTL, and the report query is cheap. Setup data is safe because it changes rarely.
16. **Cache is an optimization, never the source of truth.** If Redis is unavailable, cache operations are skipped (fast degradation) and the app continues with DB-only reads. Correctness does not depend on the cache.

## Event-driven production readiness (from the job description)

17. **Transactional outbox:** `OutboxEvent` rows are written in the *same DB transaction* as enrollment/payment/reversal, so no event is lost if the process dies. A background `OutboxWorker` claims batches transactionally. In production the publish step would go to **RabbitMQ/Kafka** with retry/backoff and a dead-letter queue; the local worker only marks events dispatched.
18. **Microservices/cloud-native:** the code is layered Controller → Service → EF Core DbContext with interfaces and DI (DbSets act as repositories and the DbContext as the unit of work), so each bounded context (branches, programs, students, payments, reports) can be extracted into a service. Env-var configuration, health check, Docker images and a CI workflow are in place.
19. **Resilience patterns** (retry/circuit breaker for external payment/SMS providers) would live at the service boundary; there is no external provider in this assignment, so none is faked.
20. **CI:** GitHub Actions runs backend build + 43 backend tests (32 real-Postgres integration + 11 unit cases) and 24 frontend unit tests (Dhaka time, discount allocation, program draft, branch reconciliation, pagination, shortcuts) + build on every push/PR.

## Bonuses delivered

21. **Branch due report** `GET /branches/{id}/dues` - total due split by program.
22. **Own load test** `loadtest/loadtest.js` - 1,000 payment attempts through a 50-worker concurrent pool; results in README.

## Corrections found in the second audit (important)

23. **Payments are now truly immutable.** The first version had a `Payment.IsReversed` boolean that the reversal flipped. The brief says a payment "মোছা বা বদলানো যাবে না" (cannot be deleted or changed), so even a status flag is a mutation. The column was dropped in migration `DropPaymentIsReversedFlag`. Reversal state is derived *only* from the existence of a `Reversal` row (`NOT EXISTS` in due sums; a `HashSet` of reversed IDs on the details screen). A test snapshots every payment column before/after reversal and asserts equality, and asserts the EF model has no such property.
24. **Cross-day reversal reporting fixed.** The first collection query looked for reversals of payments *received on that day*. That silently dropped the exact case the brief describes - a payment received yesterday and reversed today. The query now selects reversals by `ReversedAt` day **and** the original payment's `BranchId`, independent of when the payment was received. Yesterday's report stays unchanged; today's shows the negative entry.
25. **`receivedAt` must carry a timezone.** A bare local DateTime would be interpreted in the *server's* timezone and could land on the wrong Dhaka day. Unspecified-kind values are rejected with a friendly 400; UI sends explicit UTC (`Z`) instants.
26. **All Dhaka-date UI conversions are explicit.** The collection date defaults to `dhakaToday()` (UTC+6 calendar date, not the browser's UTC date). `datetime-local` input is parsed as Dhaka wall-clock components and converted to UTC - using `new Date(value).toISOString()` would have interpreted it in the cashier's PC timezone. Four Vitest tests cover these conversions.
27. **Double-click protection uses a ref lock, not just a disabled button.** React state updates are asynchronous; two fast clicks could both pass the `busy` check. `actionLock.current` is set synchronously before the async work starts.
28. **Validation errors are readable.** ASP.NET model binding originally returned `{ errors: { field: [msg] } }`; the API now normalizes it to `{ error, message }` (item 63) and the client handles both shapes, showing the first real message in the alert instead of a raw "Request failed (400)". An error boundary guarantees no blank page on a render failure.
29. **Outbox draining is multi-instance safe** because `FOR UPDATE SKIP LOCKED` gives each app instance a disjoint batch - provided the claim and update run in one transaction, as fixed in item 43.
30. **No arbitrary 500-student cap** on `/students` - the brief says "সব student" (all students).

## Third audit (actual re-check, not from memory)

31. **Branch codes are exactly 2 ASCII digits.** `char.IsDigit` also accepts Bengali digits (`০১`), which would produce a non-numeric receipt; validation is now `'0'–'9'` only.
32. **Receipt overflow is refused.** 2-digit code + 8-digit sequence is exactly 10 digits; at 100 million payments the counter would have produced an 11-digit receipt, so it now returns `409 RECEIPT_EXHAUSTED` instead.
33. **Collection report for an unknown branch returns 404**, matching the branch due report, instead of an empty 200.
34. **Redis connection is a singleton.** `ConnectionMultiplexer` is thread-safe; registering the cache service as scoped reconnected to Redis on every request.
35. **UI fixes found by real browser testing:** the Setup branch form now posts the field names the API expects; the admission preview is actually rendered after Save; a reversal reason is required before the Reverse button enables; a stale localStorage branch is replaced by a real one after a DB reset.
36. **Date parsing is culture-invariant** on both the controller and the service.
37. **Verification method:** an edge-case probe against the running API plus a fresh `docker compose down -v && up --build`, the 43 backend tests, 24 frontend unit tests, 2 Playwright browser tests and the load test. Four initial probe failures were wrong probe assumptions (the backend was correct); one was a real 404 inconsistency, fixed.

## Fourth audit (another actual re-check)

38. **Concurrent duplicate setup requests no longer leak 500s.** Two simultaneous `POST /branches` (or `/programs`) with the same code/name could both pass the `AnyAsync` pre-check and then hit the unique index. The unique index remains the real guard; its `23505` violation is translated to the same `409` as the pre-check. Verified with 12 parallel identical requests: 1 × 201, 11 × 409, 0 × 500.
39. **Duplicate course names inside one program return 400** instead of a 500 from the `(ProgramId, Name)` unique index.
40. **CI restore fixed.** The workflow restored only the main project, then ran `dotnet test tests/... --no-restore`, which cannot work for an unrestored test project. The test step now restores.
41. **Cached report timestamps were checked, not assumed.** Redis round-trips `DateTime` values; a probe compared DB-served and cache-served collection JSON and confirmed `Z`/UTC is preserved, so no converter is needed.
42. **Docs corrected:** an earlier claim of a separate Repository layer was inaccurate - the layering is Controller → Service → EF Core DbContext (DbSets as repositories, DbContext as unit of work).

## Fifth audit

43. **Outbox claiming needed an explicit transaction.** In PostgreSQL autocommit mode, the row locks taken by `SELECT ... FOR UPDATE SKIP LOCKED` are released as soon as that statement finishes, so two app instances could still claim the same events before either updated them. The worker now wraps claim → mark → save in one transaction, which is what makes the multi-instance claim true. (Reasoned from PostgreSQL lock semantics and verified that events drain normally afterwards.)
44. **Daily collection UI now lists reversals**, not just the net totals, so a cashier can reconcile the report without calling the API.
45. **Whitespace-only inputs were re-checked, not assumed:** ASP.NET `[Required]` trims strings, so `"  "` for student name, branch name or reversal reason is already rejected with 400. No change was needed.

## Ambiguities raised in review (each resolved explicitly)

46. **Reversal reason is mandatory.** `POST /payments/{id}/reversal` requires `reason` (2–300 chars). It is stored on the `Reversal` row (never on the payment), shown on the student details screen and in the daily collection reversal table, and the UI keeps the Reverse button disabled until a reason is typed. The brief's "কারণ লিখতে হবে" is therefore enforced by both API and UI.
47. **Backdating policy for `receivedAt`: any past instant is accepted; only the future is rejected.** The brief lets the cashier enter when the money was actually taken. A payment can legitimately precede the admission data entry (money taken, paperwork recorded later), and the UI time input has minute precision, so a lower bound tied to the enrollment instant would reject valid entries. Reports attribute the payment to the Dhaka day of `receivedAt`, so backdating intentionally moves it to that day's report. A production institute that closes its books per day would lock days instead of distrusting timestamps.
48. **No month or installment dimension exists.** The brief speaks of paying "এক বা একাধিক দফায়" (in one or more installments); each installment is simply one `Payment` row against the enrollment's total due. There is no month, course, or installment ledger, and none is required. If an institute needed month-wise tracking, it would be a separate receivable schedule that allocates payments.
49. **Course-wise discount is a display computation, not stored data.** The brief requires the discount to be rounded once on the total (half-up). For the admission screen's course-wise breakdown, the already-rounded total is split across courses with the largest-remainder method, so the per-course rows sum *exactly* to the stored total discount. It is never persisted and never used for due. An alternative (rounding each course independently) would not add back up to the total, so it was rejected.
50. **Search semantics:** case-insensitive substring on student name **or** mobile, trimmed; a partial phone number works. Implemented as `lower(col) LIKE`-free `strpos(lower(col), term)` (`ToLower().Contains`), because EF renders `ILIKE` with `ESCAPE ''`, which makes literal `%`/`_` searches impossible; `strpos` treats them literally. Empty search returns all students. The list is ordered newest first and paginated client-side (item 102); server-side paging remains a production change for very large datasets.
51. **Mobile is the student identity (updated after review).** A separate `Students` table now stores one row per mobile number (`Mobile` unique); each admission creates a new `Enrollment` pointing at that student, so a returning student keeps one identity but gets a new enrollment per program. The most recent admission updates the stored name (there is no other way to correct a typo). Historical screens show the current name because it is master data, not ledger data. Duplicate course IDs inside one admission are still de-duplicated.
52. **Cross-branch reversal is allowed.** There is no login or role model (per the brief), so a cashier sitting on branch B can reverse a payment taken at branch A. The collection report always attributes the reversal to the **original payment's branch** and the **day it was reversed**, never to the branch where the reversal was clicked.
53. **No cashier identity is recorded.** Because the brief requires no login, the audit trail is branch + receipt number + timestamps + reversal reason. Attributing an action to a person would require authentication, which is listed as a production change.
54. **Enrollment corrections are accepted as impossible through the fixed API.** There is no `PATCH /students`, so a wrong name, discount or course selection cannot be edited. This is deliberate: the ledger is append-only. The workaround is to reverse all non-reversed payments and create a new enrollment (the old receipt numbers stay consumed). Production would add an adjustment/credit-note workflow rather than mutating history.
55. **Double-click vs server-side idempotency.** The UI prevents rapid double submits with a synchronous ref lock. Originally the API had no idempotency key; it now accepts an optional `Idempotency-Key` header (item 73), so a retry after a timeout returns the original payment instead of creating a second one. The due check still bounds any damage, and every payment has a unique receipt.

## Students table (normalization change after review)

56. **`Students` master table.** One row per person with `Mobile` unique; `Enrollments.StudentId` is a required FK. The duplicated `StudentName`/`Mobile` columns were removed from `Enrollments`, so a person's identity exists once. Search joins this table (case-insensitive on name or mobile).
57. **Name policy:** because there is no `PATCH /students` in the fixed API, the most recent admission updates the stored name (otherwise a first typo would be permanent). The `Students` row is master data, not ledger data; historical enrollment screens show the current name.
58. **Backfill migration:** existing enrollments were grouped by mobile (newest name kept) into Students, then `StudentId` was backfilled, set NOT NULL, and the old columns dropped. Verified on real data: 105 enrollments → 104 Students, 0 orphans; also verified on a fresh database.
59. **`EnrollmentCourses.CourseId` now has a FK to `Courses`** (`ON DELETE RESTRICT`), closing the one referential-integrity gap (0 orphans existed).
60. **Concurrent admissions of the same mobile** race on the unique index; the loser retries once, reuses the winner's Student row, and succeeds. Verified with 10 parallel admissions: 1 Student, 10 Enrollments, all 201.

## Eighth pass (self-driven, no prompt needed)

61. **Connection configuration precedence:** `ConnectionStrings__DefaultConnection` (env) → `DATABASE_URL` → `appsettings.json`. `DATABASE_URL` may be a key-value string or a `postgres://`/`postgresql://` URI (converted to Npgsql, URL options such as `sslmode` preserved). Before this, `DATABASE_URL` was silently ignored whenever appsettings had a connection string, and a URI was not valid for Npgsql at all. Verified by running the backend with *only* `DATABASE_URL` and reading real rows.
62. **Redis resilience:** `REDIS_URL` is accepted as a fallback to `Redis:ConnectionString`. `AbortOnConnectFail = false` lets the multiplexer recover after a Redis restart, while operations are skipped whenever `IsConnected` is false so an outage costs no per-request timeout. Short connect/async timeouts keep degradation fast.
63. **One error shape for the whole API:** model-validation failures now return `{ error: "VALIDATION", message: "<first real message>" }` like every other error, instead of ASP.NET's separate `ProblemDetails`.
64. **Reversal reason is trimmed and re-validated** (min 2 chars) after trimming, so `"  a  "` cannot be stored as a one-character reason.
65. **`VITE_API_URL` is a build-time variable** (Vite inlines it). Docker Compose now defaults it to the configured `BACKEND_PORT`, so changing the backend port keeps the frontend consistent.

## Ninth pass (UI structure)

66. **Admin is a separate route, not a tab.** Routes: `/` admission, `/students` list, `/students/:studentId` details, `/collection` daily report, `/receipts/:receiptNo` receipt, `/admin` setup. `react-router-dom` was already a dependency but unused; it is now the navigation model.
67. **No login, per the brief**, so `/admin` is unprotected. In production it would sit behind authentication/authorization; that remains in the production-changes list.
68. **Each page owns its form state.** Shared state (selected branch, branches/programs, action lock, banner) lives in one small context. Previously a single shared form object served every tab, so a draft on one screen could leak into another; that class of bug is now impossible.
69. **SPA routing falls back to `index.html`.** It was first served by the Vite preview server, later by nginx (item 75); the routes were checked with HTTP 200 and exercised in a real browser (list → details, admin branch creation, admission with preview, receipt), with no console errors.
70. **The frontend is organized by responsibility:** `lib/` (pure API/time/money/program helpers and their tests), `context/` (shared branch + setup state), `components/` (header, cashier nav, banners), `pages/cashier/` and `pages/admin/`. The admin area is self-contained: its page and every admin form/list component live under `pages/admin/`, and nothing in it is imported by cashier pages.
71. **The "Cashier branch" label and branch selector are hidden on `/admin`** (the admin header shows only a back link), because branch selection is a cashier concept.

## Production additions kept inside the assignment contract

72. **Receipt reprint is a read-only bonus endpoint** (`GET /receipts/{receiptNo}`), in the same spirit as the bonus due report. The 11 required endpoints are unchanged. The UI renders a print-only receipt reachable from student details and the collection report.
73. **Payment idempotency is an optional header**, not a new endpoint: `POST /students/{id}/payments` behaves exactly as before when `Idempotency-Key` is absent. With a key, a replay returns the original payment with **200** (not 201), backed by a unique index; reusing a key for another student is **409**. The UI creates one key per attempt and keeps it across retries, so a timeout retry cannot double-charge.
74. **Observability without changing the API:** `/health` now reports PostgreSQL and Redis, `/health/live` is liveness, every request logs one structured line with an `X-Request-Id` correlation id, and Production emits JSON logs.
75. **The frontend is served by nginx** (`nginx-unprivileged`, non-root, port 8080) with React Router fallback, instead of the Vite preview server. Base images are pinned to exact version tags that were verified to exist.
76. **Operations are documented, not hand-waved:** `OPERATIONS.md` covers secrets, TLS, deployment, scaling, monitoring/alerts, incidents and a security checklist; `scripts/backup.sh` and `scripts/restore.sh` are real (the dump was validated and restored into a scratch database).
77. **No login was added**, because the brief explicitly says none is needed. `/admin` stays unprotected in this assignment; the runbook lists auth/roles as the first go-live requirement.

## Twelfth pass (edge cases found by probing, not guessing)

78. **A null element in a course list returns 400.** JSON can carry `[null]` even though the C# type is non-nullable, which caused a 500; it is now validated explicitly.
79. **Extreme collection dates no longer crash.** `0001-01-01` underflowed when subtracting the Dhaka offset; the day range is clamped at the `DateTime` bounds (verified for `0001-01-01` and `9999-12-31`).
80. **The branch due report counts distinct students**, not enrollments, per program. A person with two enrollments in one program is one student.
81. **Compose services restart automatically** (`restart: unless-stopped`) so a host reboot or crash does not leave the stack down.
82. **A remembered branch is cleared when the branch list is empty** (e.g. after a database reset), instead of keeping a phantom selection in the dropdown.
83. **Reversal reason is now visible on the student details table** beside the REVERSED badge (time and reason), not only in the collection report.
84. **CORS is an allowlist.** `CORS_ORIGINS` (comma separated) controls browser origins; with none set, only localhost/127.0.0.1/::1 are allowed. This replaces the earlier allow-any policy; a deployed frontend must set the variable.

85. **How a payment knows its branch:** the cashier's selected branch is sent in the `X-Branch-Id` header; the brief says the payment is recorded under the cashier's branch but does not define the transport. Missing/blank header → 400.
86. **Reversal time is server time** (`ReversedAt = now UTC`), never client-supplied. The collection report attributes the reversal to that instant's Dhaka day.
87. **A payment may be taken at any branch**, not only the enrollment branch (the brief says "any branch counter"). The collection report attributes it to the branch that received the money; the student's due is global to the enrollment.
88. **Collection reports are not cached** (see item 15), so a report always reflects committed payments and reversals.

89. **Search uses literal substring matching.** `EF.Functions.ILike` is translated with `ESCAPE ''`, so a name containing `%` or `_` could never be searched literally; `ToLower().Contains` becomes `strpos(lower(...))` and behaves as users expect (verified with names containing both characters).
90. **The test branch-code allocator wraps inside 10..99** instead of eventually producing a 3-digit code as tests are added.
91. **A direct test proves a reversed receipt number is never reused:** pay → reverse → pay again yields the next sequence number, not the old one.

92. **Cache invalidations lost during a Redis outage are repaired on reconnect.** If Redis is down, writes still succeed but their cache invalidation is skipped; the multiplexer's `ConnectionRestored` event now flushes the `branches:`/`programs:` prefixes so stale setup data is never served. Verified: a branch created while Redis was stopped appears immediately after Redis returns (it did not before the fix).
93. **Multi-instance operation was verified, not just claimed:** a second backend instance shared the same PostgreSQL/Redis while the load test generated events. The outbox showed every event dispatched exactly once (813 × Attempts=1, 0 unpublished, 0 duplicates).
94. **Mixed payment/reversal stress:** 10 payments, then 10 reversals + 10 payments concurrently on one student. All 201, no 500s, unique receipts, and `paid + due = payable` held.

## Thirteenth pass (TypeScript + TanStack Query, requested)

89. **The frontend is strict TypeScript.** `tsc --noEmit` runs as part of `npm run build`, so a type error fails the Docker build and CI. Domain shapes live in `lib/types.ts`.
90. **TanStack Query owns server state.** Queries are keyed per resource (`branches`, `programs`, `students`, `student(id)`, `collection(branch,date)`, `dues(branch)`, `receipt(no)`); mutations invalidate the affected keys. Local UI state (drafts, selected branch, banners) stays in React state/context.
91. **The synchronous double-submit lock remains.** A `useGuardedMutation` wrapper keeps a ref lock around TanStack mutations because `isPending` is still asynchronous state.
92. **Client errors are not retried.** Only 5xx/network failures retry (twice); 4xx responses fail immediately and keep the friendly-message mapping.

93. **A failed branch load must not clear the cashier's branch.** The TypeScript rewrite initially treated an errored query as "no branches", wiping the remembered selection during a server outage. The rule now lives in a pure, unit-tested helper (`reconcileBranch`): pending or failed loads keep the selection; only a successful empty load clears it.
94. **Query errors are translated honestly in the UI.** A network outage on the receipt or details page now says "Cannot reach the server" instead of "not found"; a 404 still says not found.

95. **Browser E2E tests are additive** (Playwright). Chromium runs inside the official Playwright container against a disposable Compose project (`-p ledger-e2e`); Playwright starts Vite inside the same container and the backend is reached over the Compose network. No host Node, browser or display is needed, and the main stack is untouched. Two specs cover the cashier and admin flows.
96. **E2E is not part of CI.** It needs a ~2 GB browser image and a full second stack per run; the unit/integration suites already gate the workflow. The exact command is in the README.

## Fourteenth pass (cashier UX)

97. **Live admission totals before saving:** total fee, half-up discount and payable are shown as courses and discount are chosen. It uses the same integer half-up rule as the server (`discountAmount`), which is unit-tested; the server remains authoritative.
98. **Immediate receipt after payment:** a success panel shows the receipt number, amount and Dhaka time with a Print button, instead of making the cashier find the row in the table.
99. **Reversal is two-step:** Reverse reveals Confirm and Cancel; the reason is still required. An accidental single click can no longer reverse money.
100. **Payment form conveniences:** Enter submits, and "Pay full due" fills the remaining amount.
101. **Loading and empty states:** the student list shows a loading line, and the admin program list says when it is empty.

## Fifteenth pass (P2, P3 and pagination)

102. **Pagination:** server-side on the student list (20 per page, via `page`/`pageSize` and the `X-Total-Count` header), client-side on payment history (10), collection payments and reversals (20), and the admin program list (10). The pure `paginate` function is unit-tested.
103. **Accessibility and feedback:** banner messages are `aria-live` regions, loading and empty states are explicit, and the receipt reprint field submits with Enter.
104. **Duplicate admission warning:** if that mobile already has an enrollment in the selected program, the admission screen warns before saving. It does not block, because the API deliberately allows a second enrollment.
105. **Returning student hint:** the student list flagged repeated mobile numbers, but it was dropped when the list moved to server-side paging (the count would only be page-local and misleading). A mobile search still shows every enrollment for that number.
106. **Dashboard (`/dashboard`):** today's collected, reversed and net per branch plus totals, built from the existing collection endpoint per branch (no new API).
107. **Keyboard shortcuts:** `Alt+1` to `Alt+5` navigate to admission, students, collection, dashboard and admin. The mapping is data and is unit-tested.
108. **Bengali localization was deliberately not implemented.** The brief does not require it, and unreviewed machine-style Bengali across a money UI is a liability. The right next step is a reviewed dictionary using the client's own terminology. The UI stays English, and the brief itself mixes English technical terms.

109. **Student details renders the course-wise fee, discount and payable table** the brief requires there, using the same shared `CourseBreakdown` component as the admission preview (one rounded total split for display only). The payments table shows branch names, not raw ids. `ToResponse` now requires the paid amount explicitly, so an unloaded or reversed-payment sum can no longer be counted as paid by accident.

110. **The backend targets .NET 10** (`net10.0`), which the brief allows (.NET 8 or newer). .NET 10 is an LTS release. It is *not* a zero-change retarget to .NET 8: the project uses EF Core 10 and Npgsql 10 packages, so moving to .NET 8 LTS would also mean downgrading those packages. The choice is documented here rather than claimed as free.

111. **`.env.example` lists every supported variable with working values**, and Compose forwards them: host ports, `VITE_API_URL` (build-time), `CORS_ORIGINS`, `DATABASE_URL` and `REDIS_URL`. Copy it to `.env` (git-ignored). Verified by running the stack from a real `.env`: the backend container received the `postgres://` URI and a payment succeeded, and a backend started with `CORS_ORIGINS=http://example.com` allowed exactly that origin and no other.

112. **The backend has no host port, so scaling needs no override.** An nginx balancer always owns `BACKEND_PORT` and fronts the backend; `docker compose up -d --scale backend=N` simply adds replicas. The balancer resolves replica addresses dynamically (`upstream ... resolve`), which was verified to round-robin. Every replica uses the same PostgreSQL and Redis, which is what keeps receipts gapless and payments serialized.
113. **Scaling was verified, not assumed:** with three replicas, 90-request bursts were split 30/30/30 on every round, the load test through the balancer produced no receipt gaps or duplicates, and every outbox event was dispatched exactly once.

114. **Deployment portability hooks, but no platform manifests.** The frontend reads a runtime `/config.js` (build-time `VITE_API_URL` remains the fallback), the API exposes `/health/live` and `/health/ready`, and `--migrate-only` plus `RUN_MIGRATIONS=false` allow a separate migration step. Actual Kubernetes or AWS deployment descriptors are deliberately not part of the assignment; item 7 of OPERATIONS lists what a deploying team would change.

115. **Each instance caps its Npgsql pool at 20 by default.** A 300-request burst against 3 replicas with the default pool of 100 each exhausted PostgreSQL (`max_connections=100`, "too many clients already") and returned 500s. With the cap (3 × 20 = 60) the same burst returned 300 × 200 and PostgreSQL logged zero refusals. Size it with: replicas × pool < max_connections.

116. **Outbox scaling:** the claim query uses a partial index `(CreatedAt) WHERE Published = false` instead of an index on the boolean, and published events are purged after 7 days (checked hourly). Verified live: an 8-day-old published event was deleted on the next cleanup, a fresh event was dispatched once and kept, with zero unpublished or duplicate rows.
117. **Paid aggregates are scoped per request:** the student list and the branch due report aggregate payments only for the enrollment IDs they return, instead of every payment in the system.

118. **Server-side pagination is the real one, not just UI slicing.** `GET /students` accepts optional `page` and `pageSize` (1..200), applies the search filter, count, order, `Skip`/`Take` in SQL, and returns the same array body with an `X-Total-Count` header (exposed through CORS). Without the parameters it returns everything, so the brief's contract is unchanged. The React list drives it page by page (verified: 306 students, 16 pages, Next requested `page=2&pageSize=20`).

119. **Every list read is server-paged.** Programs, the student list, payment history and both collection row lists accept optional page/size parameters (all-or-nothing pairs, size 1..200) and keep whole-set totals: `X-Total-Count` for programs and students, `X-Payments-Total-Count` for a student's payments, and `paymentTotal`/`reversalTotal` plus unchanged money totals in the collection report. Without parameters each endpoint returns everything, so the brief's contract still holds.
120. **Paged query keys must share a prefix for invalidation.** After a payment the details query was not refetched because the invalidation key `['student', id, null, null]` is not a prefix of `['student', id, 1, 10]`. It is now `['student', id]` plus page/size. The Playwright cashier flow caught it (payment alert shown while Collected stayed 0).

## Fifteenth pass (UI polish, requested)

121. **A small design system instead of ad-hoc styling:** a Mantine theme (indigo primary, rounded corners, soft shadows), plus shared `PageHeader`, `StatCard`, `EmptyState` and `ScrollTable` components.
122. **Every screen was restyled** (header with brand mark, icon navigation, admission split into form and live preview, stat cards on details/collection/dashboard, receipt styled as a receipt), **without changing labels or flows** that tests and cashiers rely on; the Playwright suite still passes.
123. **Responsive check:** all seven routes were measured at a 390 px viewport with no horizontal overflow.

124. **Two dashboards, one per audience.** The all-branch view is admin-only (`/admin/dashboard`) because it exposes every branch's collection and company totals; the cashier's `/dashboard` is branch-scoped to the selected branch (today's collected, reversed, net and latest payments) and keeps the branch selector. With no login in the brief this is placement, not access control, but the structure states the intent.

## What would change in production

- Real payment gateway integration with settlement reconciliation (server-side idempotency already exists, item 73).
- Move receipts to a dedicated allocation service/table per branch with advisory locks if a single branch exceeds ~1k payments/sec.
- Object storage for receipts (PDF) instead of returning rows only.
- Replace the local outbox drain with a real broker publisher + dead-letter queue.
- Add authentication/roles (cashier vs admin) - the brief explicitly says no login.
- Read replicas for collection reports; partition `Payments` by month.
- For very large student tables, `pg_trgm` GIN indexes on `lower(Name)` and `lower(Mobile)` so substring search stays fast.
- If historical name spellings must be auditable, a `StudentNameHistory` table instead of updating the master name.
- Observability: metrics on receipt allocation latency, lock wait time, and outbox backlog; alert on any receipt gap (auditors treat gaps as theft).
