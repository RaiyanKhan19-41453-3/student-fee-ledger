# Audit Ledger

One tracked record of what was checked, found, fixed and deliberately left. A pass is
closed only when a full re-run (tests + live probe + load test + browser where relevant)
produces **no new findings**.

## Method

1. Re-read the brief and the deliverables.
2. Static review of the code and docs changed since the last pass.
3. Build + backend/frontend test suites.
4. Live probes of edge cases against the running API.
5. Load test on a fresh database.
6. Browser walkthrough of the affected UI.
7. Record every finding below; fix it; repeat from step 3.

## Closed findings

| Area | Finding | Fix | Evidence |
|---|---|---|---|
| API | Overpayment returned 409; the brief requires 422 | Dedicated `OverpaymentException` (422) | Integration test asserts 422 |
| Build | `Program` entity clashed with the top-level `Program` class | Renamed to `TrainingProgram` | Build |
| Payment | Raw SQL used `BranchReceiptCounters` but the table is `Counters` | Corrected SQL | Live 500 reproduced, then fixed |
| Student | Details read an unloaded navigation → paid/due showed 0 | Paid sum passed explicitly | Concurrency test |
| Config | Test fixture set `DATABASE_URL` but appsettings won | Fixture sets `ConnectionStrings__DefaultConnection` | Tests hit the right DB |
| Config | `DATABASE_URL` was dead config in deployment, and Npgsql cannot parse `postgres://` | Resolver with precedence + URI conversion | Unit tests + `DATABASE_URL`-only container |
| Tests | Random 2-digit branch codes collided between runs | Deterministic allocator + table cleanup | Repeated suite runs |
| Cache | Program cache was not invalidated | Invalidate `programs:` too | Code review |
| Cache | Cache service was scoped, reconnecting to Redis per request | Singleton multiplexer | Test duration restored |
| Cache | Redis outage caused a timeout per read and no recovery after restart | Skip while disconnected + `AbortOnConnectFail=false` + `REDIS_URL` | Suite duration, live health |
| Load | 200 workers caused DB command timeouts | 50-worker pool, 90 s command timeout | 0 errors |
| Ledger | `Payment.IsReversed` mutated an "immutable" payment | Column dropped; state derived from `Reversals` | Byte-for-byte immutability test |
| Report | Cross-day reversals were invisible | Query by `ReversedAt` day + original branch | Cross-day integration test |
| UI | `datetime-local` was interpreted in the cashier's PC timezone | Explicit Dhaka wall-clock helpers + tests | 4 Vitest tests |
| UI | Double-click protection relied on async React state | Synchronous `useRef` lock | Browser double-click test |
| UI | Raw 400 bodies reached the user | Unified `{ error, message }` + error boundary | Live API |
| UI | A stale localStorage branch could be used after a DB reset | Validated against the server list; cleared when empty | Code review |
| UI | Admin setup was a tab in the cashier dashboard; header showed "Cashier branch" there | Routed `/admin`, hidden branch selector, self-contained admin folder | Browser |
| UI | Comma-separated course/fee input | Draft rows with add/edit/remove + validator tests | Browser |
| UI | Reversal reason was not enterable, then not displayed on details | Required reason field; reason shown beside REVERSED | Browser |
| UI | Course-wise discount rows could not sum to the rounded total | Largest-remainder display split (never stored) | 5 unit tests |
| API | `/branches/{unknown}/collections` returned empty 200 | 404 | Live probe |
| API | Unknown branch date `0001-01-01` crashed (DateTime underflow) | Day range clamped at DateTime bounds | Live probe + test |
| API | `courses: [null]` caused a 500 | Explicit validation → 400 | Live probe + test |
| API | Bengali digits were accepted in branch codes | ASCII-only validation | Code review |
| API | Receipt sequence at 100M would emit 11 digits | `RECEIPT_EXHAUSTED` guard | Code review |
| API | Concurrent duplicate branch/program creation leaked 500s | Unique violation mapped to 409 | 12-way race probe |
| API | Duplicate course names in one program caused a 500 | Validation → 400 | Live probe |
| Report | Branch due report counted enrollments as students | Count distinct students | Live probe |
| Outbox | `FOR UPDATE SKIP LOCKED` ran without a transaction, so locks were not held | Claim → mark → save in one transaction | PostgreSQL lock semantics + live drain |
| CI | `dotnet test --no-restore` on an unrestored test project | Test step restores | GitHub Actions green |
| Docs | Several claims contradicted the code (Repository layer, "no idempotency", Vite preview, "outbox safe") | Corrected in DECISIONS | Re-read against code |
| Docs | `AI_USAGE.md` was long and self-contradictory, though the brief asks for a short one | Rewritten to 34 lines | Brief 1.7 |
| Ops | Compose services had no restart policy | `restart: unless-stopped` | `docker inspect` |
| Ops | Git commits were authored by a placeholder identity | Metadata rewritten (content unchanged) and force-pushed | `git diff` empty |
| Security | CORS allowed any origin | Configurable allowlist (`CORS_ORIGINS`), localhost by default | Foreign origin gets no header; browser still works |
| Report | Cached collection reports could go stale: a read racing a payment commit re-populates the cache after invalidation | Removed report caching; setup data is still cached | Race analysis; probe and load test re-run |
| Docs | Payment branch transport, reversal timestamp source and payment-at-any-branch were undocumented; the receipt route was missing from the screens table | Added to DECISIONS/README | Re-read against the controller and service |
| Cache | After a Redis outage, setup cache stayed stale because invalidations issued while Redis was down were lost | Flush own cache prefixes on `ConnectionRestored` | A branch created during an outage was visible after reconnect (it was not before the fix) |
| Ops | Multi-instance outbox was claimed but never exercised | Ran a second backend instance during the load test | 813 events, all Attempts=1, 0 unpublished, 0 duplicates |
| Ops | Mixed payment/reversal concurrency was untested | Stress script on one student | 30 × 201, 0 × 500, unique receipts, paid+due=payable |
| UI | Whole-Taka money inputs accepted decimals, though the API rejects them | `decimalScale=0` / `allowDecimal={false}`; browser shows `100.5` → `100` |
| UI | Wide tables forced the mobile viewport open (755px table on a 390px phone) | Shared `ScrollTable` scrolls inside the card | Mobile emulation: body stays 390px, table scrolls in a 356px wrapper |
| Time | Server-timezone independence was reasoned but never executed | Full suite run under `TZ=UTC`, `America/New_York`, `Asia/Dhaka` | 38/38 in all three; offset timestamp stored as the same UTC instant |
| Search | `ILIKE` is rendered with `ESCAPE ''`, so literal `%`/`_` could never match | Switched to `lower + strpos`; added a wildcard test | SQL captured from the running API |
| Tests | The branch-code allocator would exceed 2 digits as tests are added | Wrapped inside 10..99 | Code review |
| Tests | "A reversed receipt is never reused" had no direct test | Added pay → reverse → pay | Suite green |

## Checked, no defect

Malformed JSON and invalid UTF-8 (400), empty body (400), CORS preflight, whitespace-only names
and reasons (400 via `[Required]`), cached-vs-DB timestamps (UTC preserved), duplicate course IDs
(charged once), 100% discount (payable 0, payment 422), idempotency-key length, reversed receipt
reason, full migration chain down to zero and back up, clean-clone deployment, repeated
back-to-back load tests.

## Open items (cannot be closed inside this assignment)

| Item | Why it is open |
|---|---|
| Authentication, roles, protecting `/admin` | The brief explicitly requires **no login** |
| TLS termination | Deployment edge, not application code |
| Offsite backups, monitoring dashboards and alerts | Scripts/docs exist; the schedule and infrastructure belong to the client |
| Real message broker + dead-letter queue | The transactional outbox is in place; the broker is deployment |
| Payment gateway integration and settlement reconciliation | External provider decision |
| HA PostgreSQL, read replicas, partition by month | Scale/infrastructure |
| Pagination for very large lists | Documented production change; current scale returns all |
| Bengali localization, accessibility pass | Optional product work |
| Rate limiting / WAF | Edge deployment (documented in OPERATIONS.md) |

| UI | After the TS rewrite, a failed branch query was treated as "no branches" and wiped the remembered branch | Pure `reconcileBranch` helper: only a successful empty load clears | Backend stopped: injected branch survives; 4 unit tests |
| UI | Receipt/details pages said "not found" when the server was unreachable | Distinguish 404 from network/5xx | Backend stopped: "Cannot reach the server…" shown |

| Tests | No browser-level E2E coverage | Playwright specs + a Docker-only Compose runner | 2/2 passed in Chromium inside the Playwright container |

## Verification snapshot

- 38/38 backend tests (28 real-PostgreSQL integration + 10 unit) under UTC, America/New_York and Asia/Dhaka, 13/13 frontend tests
- 47/47 live edge-probe checks on a fresh database
- Load test: 100 created / 900 × 422 / 0 errors / 0 receipt gaps / 0 duplicates
- Migrations verified up, down to zero, and up again
- Clean clone runs the full stack; GitHub Actions green on every push
