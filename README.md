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

Sponsor bank payments (NEFT, RTGS, IMPS, UPI); year-end closing;
share capital and dividend; a member portal; amount in words in Kannada. Kannada screen
text should be reviewed by sangha staff before go-live.

## Pigmy (daily deposits)

- **Agents** are staff users with the AGENT role. They sign in on a phone and see only
  their own members (`/pigmy/my`). Each collection is credited at once and counted as cash
  with the agent until a cashier receives it (Cash and handover, or Agents and commission).
- **No signal:** the agent keeps collecting. Each collection is kept on the phone with its
  own key and sent by itself when the signal returns; the office posts it once however many
  times it is sent, and keeps the time it was really taken. A collection the office refuses
  (for example, an account closed meanwhile) stays on the phone, marked, until settled.
  The app must already be open on the phone when the signal drops.
- **Receipts:** after each collection the agent can send the member a receipt on WhatsApp
  (until text messages are set up).
- **Commission** is booked after each month: the agent's share of what they collected,
  less the commission already paid on accounts that closed early within the scheme's
  recovery months (default 6). Anything not covered is carried to the next month.
- **Moving accounts:** when an agent leaves or areas change, a manager moves the agent's
  running accounts (all, or chosen ones) to another agent. An agent with running accounts
  cannot be stopped.
- **Loans against pigmy:** up to 75% of the balance (Settings, Loans against deposits).
  If the account is closed while the loan is open, the loan is paid from it first.
- **Report:** Reports, Pigmy collection by agent.

## Finding a member

Type three letters or digits and matching members appear: in the "Member or screen" box at the top of
every page, on the Counter (picking a member opens their savings account; just the digits, e.g. "13",
open SB-<branch>-000013 when it exists),
on the Members list, and wherever a form starts by finding the member. It matches part of the
name (English or Kannada), father's or spouse's name, member or account number (zeros can be left out),
part of the mobile number, the village, or the last four digits of Aadhaar. A hit that matched on
something other than the name says so (for example "Aadhaar ••••4821"). Names that start with the text
come first. Migration 027 adds trigram indexes (pg_trgm) so this stays fast as membership grows.

## Savings opened after admission

A member admitted without an opening deposit has no savings account, so Deposit and Withdraw stay off.
The member page then shows **Open savings account**: the clerk takes the opening deposit in cash (same
minimum as at admission) and a receipt is printed. One savings account per member.

## Cheques

Cheques follow the usual co-operative practice (Daily work, Cheques):

1. **Received:** the clerk enters the cheque and prints an acknowledgement marked "subject to
   realisation". It is not a receipt and nothing is posted. Cheques over three months old are refused;
   post-dated ones wait in the office until their date.
2. **Paid into bank:** the clerk marks which of the sangha's bank accounts it went into.
3. **Cleared:** after checking the bank statement, the manager marks it cleared. The bank is debited
   and the member's savings credited.
4. **Applied:** the loan (or deposit) is then paid from savings in the usual way. The cheque row
   links straight to it.

A bounced cheque changes nothing in the books; the manager records the bank's reason and any return
charge (taken from savings or cash, to GL 4409). Loan, gold and deposit-loan payment screens show a
"Take the cheque in first" link.

## Text messages (SMS)

Settings, Text messages. Three modes:

- **Off.**
- **Record only:** messages are made from every posting and from the daily reminders and kept in
  Reports, Text messages sent, but nothing is sent. Use it until DLT registration is approved.
- **Send:** messages go out through the SMS company. The page refuses Send until the DLT entity ID,
  sender name, office number, the sangha's short names, the SMS company's address and every
  template ID are entered.

Messages: savings in and out, pigmy collection, loan payment, loan paid out, gold returned;
reminders for loan due, loan overdue, RD instalment and FD maturity, once a day at the set time.
Each is made once (a repeated run makes nothing new). The page shows the exact text to register
on the DLT portal for each message in both languages. Members choose Kannada or English and may
stop some messages at the counter; withdrawal, pigmy and gold messages cannot be stopped.

The SMS company is set by one HTTPS address with `{key} {header} {entity} {template} {mobile}
{mobile91} {text} {unicode}` filled in, which suits MSG91, Fast2SMS and most Indian gateways.
A reply that is not 2xx or mentions an error is tried twice more, 5 and 10 minutes apart.
`Sms__Enabled=false` stops the background outbox; `Sms__EverySeconds` (default 30) sets how often it runs.

## Backups

Every night at 22:30 (India time) the app copies the catalog and every sangha's database into the
`backups` folder next to `docker-compose.yml`, one sub-folder per sangha. Each copy is checked as it is
made. Old copies are removed automatically: the last 14 days, 8 Sundays and 12 month-starts are kept.
If the computer was off at 22:30, a copy is taken a few minutes after the app next starts.

Administrators see the backup history under **Settings › Backups**, can take a copy at any time and
download it (for example to a USB drive). The Today page warns them if no backup has succeeded for a day.

**Encryption.** Set a long passphrase before starting, and keep it somewhere safe and separate from the
files. Without it the files cannot be opened by anyone.

```
# Windows PowerShell
$env:BACKUP_KEY = "a long passphrase only the board knows"
docker compose up -d
```

Settings (environment variables or `appsettings.json` under `Backup`):

| Setting | Default | Meaning |
|---|---|---|
| `Backup__Key` | (none) | Passphrase that encrypts every file. Without it, files are written plain and the screen warns. |
| `Backup__Time` | `22:30` | Time of the nightly copy, India time. |
| `Backup__Folder` | `backups` | Where copies are written. |
| `Backup__KeepDays` / `KeepWeeks` / `KeepMonths` | 14 / 8 / 12 | How many daily, Sunday and month-start copies to keep. |
| `Backup__Enabled` | `true` | `false` stops the nightly copy (copies on request still work). |

**Take a copy now** (all sanghas): `docker compose exec app dotnet Sangha.Api.dll backup`

**Restore.** A copy is always restored into a *new* database, never over an existing one:

```
docker compose exec app dotnet Sangha.Api.dll restore /app/backups/sadguru-sai/sadguru-sai_20261216-223000.dump.enc sangha_sadguru_sai_restored
```

Check the restored data, then point the sangha at it in the catalog
(`UPDATE sangha SET database_name = 'sangha_sadguru_sai_restored' WHERE code = 'sadguru-sai'`) and restart the app.
