# AI Usage Disclosure

I used an AI coding assistant (SubQ Savant in the OpenCode harness) for scaffolding,
drafting and review. Every decision was checked against the rendered PDF and verified by
running the app and the test suites.

## Where AI was used

- .NET / EF Core project structure, migrations, Dockerfiles, Compose and CI.
- Drafting the domain entities, the service/controller layering and the React UI.
- Design discussion for gap-free receipt allocation (why DB sequences burn numbers on rollback).
- Writing the integration/unit tests and the load-test script.
- Converting the frontend to strict TypeScript and TanStack Query.
- The Playwright E2E specs and their Docker-only runner.

## Where AI erred, and how it was caught

| Mistake | Caught / fixed by |
|---|---|
| `Program` entity clashed with the top-level `Program` class | Renamed to `TrainingProgram` |
| Raw SQL used `"BranchReceiptCounters"`, EF created `"Counters"` | A real 500 (`relation does not exist`) in the API logs |
| Overpayment returned 409 instead of the required 422 | Integration test asserting 422 failed |
| Student details read an unloaded navigation → paid/due showed 0 | The concurrency test showed `TotalPaid=0` |
| `DATABASE_URL` was ignored when appsettings had a connection string | Reproduced with a `DATABASE_URL`-only container; added a resolver + tests |
| Collection report missed reversals whose payment was received on an earlier day | Rule-by-rule PDF review; rewrote the query and added a cross-day test |
| Outbox `FOR UPDATE SKIP LOCKED` ran without a transaction, so its locks were not held | PostgreSQL lock semantics; claim → save is now one transaction |
| Admin UI posted the wrong field names, so branch creation from the UI failed | Browser walkthrough reproduced it; fixed and retested |
| A lower bound on `receivedAt` rejected legitimate minute-precision entries | Re-read the brief (only the future is forbidden) and removed it |
| A null element in a course list caused a 500 | Live JSON probe; explicit validation returns 400 |
| `collections?date=0001-01-01` crashed on a `DateTime` underflow | Live probe; the day range is clamped at the `DateTime` bounds |
| A Redis outage left the setup cache stale after reconnect (invalidations were lost) | Reproduced by creating a branch while Redis was down; flush on `ConnectionRestored` verified |

## Verification

- Read all 4 PDF pages as rendered images, not just extracted text.
- `docker compose up --build` plus a browser walkthrough of every screen.
- 38 backend tests against real PostgreSQL, 13 frontend unit tests, a 47-check API edge probe.
- Load test: 1,000 payment attempts → 100 created, 900 × 422, 0 errors, no receipt gaps or duplicates.
- Clean-clone test: cloned the committed repo and ran the full stack on alternate ports.
