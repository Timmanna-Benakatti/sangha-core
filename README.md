# Sangha Core

Software for co-operative credit societies (pattina sahakari sanghas) in Karnataka.
One installation serves many sanghas, each sangha can run many branches, and every
screen works in Kannada and English.

The first version covers the daily counter: members, shares, savings deposits and
withdrawals, maker-checker approvals, day-begin and day-end, reversals, and the trial
balance and day book.

## Run it

You need Docker Desktop.

```sh
docker compose up -d --build
```

Open http://localhost:8080 and sign in to sangha `sadguru-sai` with one of the demo users
(password `Sangha@2026`):

| User | Role at Kaladagi head office | Try |
| --- | --- | --- |
| `cashier1` | Cashier | Counter: deposits and withdrawals |
| `clerk1` | Clerk | Admit a member, counter |
| `manager1` | Manager | Open and close the day, approve large withdrawals, reverse vouchers, reports |
| `admin` | Administrator at both branches | Switch branches |

The demo opens 30 Oct 2026 with three members. Withdrawals above ₹50,000 wait for a
manager's approval; savings keep a ₹500 minimum balance. `docker compose down -v` resets everything.

## If something goes wrong

- **`database "sangha" does not exist` in the db logs:** an old health check caused this (fixed). Run `git pull`, then `docker compose up -d --build`. Your data is kept.
- **Check the whole stack:** after `docker compose up -d --build`, run `sh scripts/smoke-test.sh` (Git Bash on Windows). It checks the app, the demo login and the database logs, and ends with `PASS`.
- **App says it cannot reach the database:** start Docker Desktop and wait until it says "Engine running", then run `docker compose up -d` again. The app waits up to a minute for the database by itself.
- **Start completely fresh (deletes all data):** `docker compose down -v`, then `docker compose up -d --build`.

## Develop

Needs .NET 10 SDK, Node 22 and PostgreSQL 16 (or `docker compose up -d db`).

```sh
# API on http://localhost:5080 (builds and seeds the demo databases on first start)
cd api/src/Sangha.Api
ASPNETCORE_URLS=http://localhost:5080 dotnet run --no-launch-profile

# Web on http://localhost:5173 (proxies /api to the API)
cd web
npm install
npm run dev
```

On Windows PowerShell set the URL with `$env:ASPNETCORE_URLS="http://localhost:5080"` first.

## Tests

```sh
sh db/setup-local.sh            # 22 ledger rule tests inside PostgreSQL
dotnet test api/Sangha.slnx     # 17 API integration tests (needs PostgreSQL on localhost:5432)
cd web && npm test              # money and amount-in-words tests
```

GitHub Actions runs all three on every push.

## How it is built

| Part | Where | Notes |
| --- | --- | --- |
| Database | `db/` | PostgreSQL. A catalog database lists the sanghas; each sangha has its own database. Numbered scripts in `db/tenant` run once each, in order. |
| API | `api/` | .NET 10 minimal API, Dapper, JWT. Modules: platform, ledger, members, accounts, reports. Contract in `api/openapi.yaml`. |
| Web | `web/` | React, TypeScript, Ant Design, TanStack Query, i18next. Built into the API's `wwwroot`, so one container serves both. |

Rules that protect the books are enforced in the database as well as the API:

- every voucher balances and has at least two lines
- control ledgers (deposits, shares, cash drawers) only move through member or cashier sub-accounts
- accounts belong to a branch and can only be posted at that branch
- each branch posts only on its own open business day
- no balance goes below zero; savings keep their minimum balance
- posted vouchers are never edited or deleted, only reversed
- the person who approves cannot be the person who asked
- day-end refuses to close if any control ledger differs from its sub-ledger or a request is still waiting

### Many sanghas, many branches

- New sangha: `Migrator.CreateSanghaAsync` creates its database, registers it in the catalog and applies every tenant script. (An admin screen for this comes next.)
- New branch: a row in `branch`; staff get a role per branch in `user_branch_role`. Account and voucher numbers carry the branch code (`SB-KLD-000001`, `KLD/2026-27/000001`).
- Schema changes: add a new numbered script to `db/tenant`; `dotnet Sangha.Api.dll migrate` applies it to every sangha. Applied scripts are checksummed and must not be edited.

### Configuration

| Setting | Meaning |
| --- | --- |
| `Database__Catalog` | Connection string to the catalog database |
| `Database__TenantTemplate` | Optional; tenant connection string with `{database}` |
| `Auth__SigningKey` | At least 32 characters; keep it secret outside development |
| `Auth__TokenMinutes` | Sign-in lifetime, default 600 |
| `Auth__LoginsPerMinute` | Login attempts per client address per minute, default 10 |
| `Demo__AutoSeed`, `Demo__Password` | Development only: build the demo sangha and set demo passwords |

## Not done yet

Fixed, recurring and pigmy deposits; loans; interest runs; the pigmy agent app; sponsor
bank payments (NEFT, RTGS, IMPS, UPI); statutory reports; an admin screen for sanghas,
branches, users and products; amount in words in Kannada. Kannada screen text should be
reviewed by sangha staff before go-live.
