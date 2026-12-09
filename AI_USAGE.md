# AI Usage Disclosure

I used an AI coding assistant (SubQ Savant in the OpenCode harness) for scaffolding,
drafting and review. Every decision was checked against the rendered PDF and verified by
running the app and the test suites.

## Where AI was used

- .NET / EF Core project structure, migrations, Dockerfiles, Compose and CI.
- Drafting the domain entities, the service/controller layering and the React UI.
- Design discussion for gap-free receipt allocation (why DB sequences burn numbers on rollback).
- Writing the integration/unit tests, the load-test script and the Playwright E2E specs.
- Converting the frontend to strict TypeScript and TanStack Query.
- An independent AI-assisted review, provided by a friend of the author, was used for the final
  audit of identity modelling, API edge cases and documentation consistency.

## Where AI erred, and how it was caught

- `Program` entity clashed with the top-level `Program` class: renamed to `TrainingProgram`.
- Raw SQL used `"BranchReceiptCounters"` while EF created `"Counters"`: a real 500 (`relation does not exist`) in the API logs.
- Overpayment returned 409 instead of the required 422: an integration test asserting 422 failed.
- Student details read an unloaded navigation, so paid/due showed 0: the concurrency test showed `TotalPaid=0`.
- `DATABASE_URL` was ignored when appsettings had a connection string: reproduced with a `DATABASE_URL`-only container; added a resolver and tests.
- The collection report missed reversals whose payment was received on an earlier day: rule-by-rule PDF review; rewrote the query and added a cross-day test.
- Outbox `FOR UPDATE SKIP LOCKED` ran without a transaction, so its locks were not held: PostgreSQL lock semantics; claim and save are now one transaction.
- The admin UI posted the wrong field names, so branch creation from the UI failed: the browser walkthrough reproduced it; fixed and retested.
- A lower bound on `receivedAt` rejected legitimate minute-precision entries: re-read the brief (only the future is forbidden) and removed it.
- A null element in a course list caused a 500: live JSON probe; explicit validation now returns 400.
- `collections?date=0001-01-01` crashed on a `DateTime` underflow: live probe; the day range is clamped at the `DateTime` bounds.
- A Redis outage left the setup cache stale after reconnect: reproduced by creating a branch while Redis was down; flush on reconnect verified.
- After the TypeScript rewrite, a failed branch load cleared the remembered branch and a network outage was shown as "not found": reproduced with the backend stopped; fixed and covered by 4 unit tests.

## Verification

- Read all 4 PDF pages as rendered images, not just extracted text.
- `docker compose up --build` plus a browser walkthrough of every screen.
- 70 backend tests against real PostgreSQL, 30 frontend tests (unit + component), 2 Playwright browser tests, a 47-check API edge probe.
- Load test: 1,000 payment attempts with 100 created, 900 rejected with 422, 0 errors, no receipt gaps or duplicates.
- Clean-clone test: cloned the committed repo and ran the full stack on alternate ports.
