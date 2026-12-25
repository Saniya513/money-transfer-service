# Money Transfer Service

[![CI](https://github.com/Saniya513/money-transfer-service/actions/workflows/ci.yml/badge.svg)](https://github.com/Saniya513/money-transfer-service/actions/workflows/ci.yml)

A bank-style web app where customers open accounts and send money to each other, and admins review suspicious transfers.

It's built around three promises that real payment systems have to keep:

1. **All or nothing.** A transfer either fully completes or doesn't happen. Money is never taken from one account without reaching the other.
2. **Never charge twice.** If the network drops and the user clicks Send again, the money still moves only once.
3. **Everything is on record.** Every login, transfer, hold and admin action is written to an audit log.

**Stack:** C# / .NET 10 · ASP.NET Core Web API · Entity Framework Core · PostgreSQL · React 19 + TypeScript (Vite) · xUnit · Docker · GitHub Actions

> All people, accounts and amounts in this project are made up. It isn't connected to any real bank.
>
> I used AI coding tools for help along the way, as many developers do today.

| Customer: accounts | Customer: send money | Admin: review queue |
|---|---|---|
| ![Accounts](docs/screenshots/accounts.png) | ![Send money](docs/screenshots/send-money.png) | ![Review queue](docs/screenshots/review-queue.png) |

---

## Contents

- [What it does](#what-it-does)
- [How the parts connect](#how-the-parts-connect)
- [How one transfer works](#how-one-transfer-works)
- [The database](#the-database)
- [Fraud rules](#fraud-rules)
- [API](#api)
- [Tests](#tests)
- [Run it yourself](#run-it-yourself)
- [Deploy a free demo](#deploy-a-free-demo)
- [Design decisions](#design-decisions)
- [Interview questions this project answers](#interview-questions-this-project-answers)
- [Project layout](#project-layout)

---

## What it does

| Customers can | Admins can |
|---|---|
| Register and sign in | See transfers held by fraud rules |
| Open chequing and savings accounts (CAD) | Approve them (money reaches the receiver) |
| Make a pretend deposit | Reject them (the sender is refunded automatically) |
| Send money to any account number | Freeze and unfreeze accounts |
| See balances and full history | Search the audit log |

Admins can't move a customer's money anywhere else. This *separation of duties* is how banks stop one insider from doing too much alone.

---

## How the parts connect

```mermaid
flowchart LR
    B["React app<br/>(browser)"] -- "JSON over HTTPS<br/>JWT + Idempotency-Key" --> C
    subgraph API [".NET API"]
        C[Controllers<br/>check login + role] --> S[Services<br/>TransferService<br/>AdminService<br/>AuditLogger]
        S --> F{{IFraudChecker}}
        S --> E[EF Core]
    end
    E -- "SQL, row locks,<br/>transactions" --> D[(PostgreSQL)]
    F -. "later: HTTP, 2s timeout" .-> J["Java Fraud Alert Service<br/>(separate project)"]
```

- The browser never talks to the database. Every request goes through the API's login and role checks first.
- Controllers stay thin. All money logic lives in the services, which makes it testable.
- Fraud checks go through one interface, `IFraudChecker`. Today the built-in C# rules answer. A separate Java service can answer later without changing the transfer code (see [Fraud rules](#fraud-rules)).

---

## How one transfer works

This is the heart of the project: [`TransferService.cs`](src/MoneyTransfer.Api/Services/TransferService.cs). The comments in the code use the same step numbers.

```mermaid
sequenceDiagram
    participant App as React app
    participant API as TransferService
    participant DB as PostgreSQL
    App->>App: 1. Make a random Idempotency-Key (UUID)
    App->>API: POST /api/transfers + key
    API->>API: 2-3. Check token, amount, account ownership
    API->>DB: 4. Seen this key before?
    DB-->>API: no
    API->>DB: 5. BEGIN, then SELECT ... FOR UPDATE (both accounts, lowest id first)
    API->>API: 6. Active? Same currency? Enough money?
    API->>API: 7. Fraud rules: Allow / Hold / Reject
    API->>DB: 8. Update balances, 2 ledger entries, transaction row, audit row
    API->>DB: 9. COMMIT (or ROLLBACK everything)
    API-->>App: 201 Completed / 201 OnHold / 422 Rejected
```

**Why each step matters**

| Step | What could go wrong without it | How it's prevented |
|---|---|---|
| Idempotency-Key | User double-clicks or retries after a timeout and pays twice | The key is saved on the transaction row with a **unique index** on `(created_by_id, idempotency_key)`. The same key returns the first result again with an `Idempotent-Replayed: true` header. The same key with *different* details is refused (409). |
| `SELECT ... FOR UPDATE` | Two transfers read a $500 balance at the same moment and both spend it | The row lock makes the second transfer wait until the first commits, then it reads the new balance. |
| Lock order (lowest id first) | A→B and B→A each lock one account and wait forever for the other (a **deadlock**) | Every request locks accounts in the same order, so they can't wait on each other in a circle. |
| One database transaction | A crash after debiting the sender but before crediting the receiver | Everything commits together or nothing does. |
| `decimal`, `numeric(18,2)` | `double` can't store 0.10 exactly, so cents drift | Money is always `decimal` in C# and `numeric(18,2)` in PostgreSQL. |
| `CHECK (balance >= 0)` | A future bug lets a balance go negative | The database itself refuses, as a last line of defence. |

**What if two retries with the same key arrive at the same time?** Both pass step 4 (the key isn't saved yet). The second waits on the row lock. When it finally tries to commit, the unique index refuses its insert, so it rolls back and returns the first one's result. A test fires the same key 10 times at once and checks that exactly one transfer exists.

### The states a transfer can be in

```mermaid
stateDiagram-v2
    [*] --> Rejected: fails a check<br/>(no money moves, record kept)
    [*] --> Completed: all clear
    [*] --> OnHold: fraud rule fires<br/>(money leaves sender)
    OnHold --> Completed: admin approves
    OnHold --> Reversed: admin rejects<br/>(sender refunded)
```

A rejected transfer is still saved, so the customer can see why. A held transfer's money leaves the sender straight away, so it can't be spent twice while it waits for review.

---

## The database

```mermaid
erDiagram
    users ||--o{ accounts : owns
    accounts ||--o{ ledger_entries : has
    transactions ||--|{ ledger_entries : creates
    accounts ||--o{ transactions : "from / to"
    users ||--o{ audit_logs : "actor of"

    users { uuid id string email string password_hash string role }
    accounts { uuid id char10 account_number numeric balance string status }
    transactions { uuid id string kind string status numeric amount string idempotency_key jsonb flag_reasons }
    ledger_entries { bigint id uuid account_id numeric amount numeric balance_after }
    audit_logs { bigint id uuid actor_id string action jsonb details timestamptz created_at }
```

- **ledger_entries** are the real record: one row per money movement, never edited or deleted. A refund is a *new* entry, like a paper ledger. `accounts.balance` is a fast copy, and the tests check after every scenario that each balance equals the sum of its ledger entries.
- **audit_logs** rows are written in the *same* database transaction as the change they describe, so there's never a change without its audit row.
- IDs are UUID v7 (time-ordered, so indexes stay efficient). Account numbers are random 10-digit numbers so they can't be guessed in order.
- The schema is created by an EF Core migration: [`Data/Migrations`](src/MoneyTransfer.Api/Data/Migrations).

---

## Fraud rules

Each rule is a small class with one job, with no database or clock inside it, so each has its own unit test ([`FraudRules.cs`](src/MoneyTransfer.Api/Fraud/FraudRules.cs)). Limits live in `appsettings.json`, not the code.

| Rule | Fires when | Decision |
|---|---|---|
| `LARGE_AMOUNT` | $10,000 or more in one transfer | Hold |
| `RAPID_FIRE` | More than 5 transfers from one account in 10 minutes | Hold |
| `BIG_FIRST_PAYMENT` | First ever completed transfer to this receiver, and $3,000 or more | Hold |
| `DAILY_LIMIT` | Would take today's total sent over $25,000 | Reject |

If several rules fire, the strictest decision wins (Reject > Hold > Allow) and all reasons are kept. Amounts over $50,000 are refused before any rule runs.

### Plugging in the Java Fraud Alert Service

Set `FraudService:BaseUrl` and the API sends each transfer to that service instead ([`HttpFraudChecker.cs`](src/MoneyTransfer.Api/Fraud/HttpFraudChecker.cs)):

```http
POST {BaseUrl}/api/v1/fraud-checks
X-Api-Key: <from configuration>
X-Correlation-Id: <transferId>

{ "transferId": "…", "fromAccountId": "…", "toAccountId": "…", "senderUserId": "…",
  "amount": 125.00, "currency": "CAD",
  "requestedAt": "2026-12-25T22:00:00Z", "fromAccountOpenedAt": "2026-01-10T15:30:00Z" }

200 → { "transferId": "…", "decision": "Allow" | "Hold" | "Reject", "riskScore": 0-100,
        "reasons": [{ "code": "LARGE_AMOUNT", "message": "…" }] }
```

If the service is slow (2 second timeout), down, or answers with anything unexpected, the built-in C# rules answer instead, so customers can always send money. After an admin approves or rejects a hold, the API also reports the outcome (`POST /api/v1/fraud-checks/{id}/outcome`), best effort. Tests cover each of these paths with a fake HTTP server.

---

## API

Interactive docs are at **`/swagger`** when the app is running. Every error uses the same JSON shape ([Problem Details, RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)).

| Method | Endpoint | Who | What it does |
|---|---|---|---|
| POST | `/api/auth/register` | Anyone | Create a customer login |
| POST | `/api/auth/login` | Anyone | Get a JWT (rate-limited per IP) |
| GET | `/api/auth/me` | Signed in | Current user and role |
| GET | `/api/accounts` | Customer | My accounts |
| POST | `/api/accounts` | Customer | Open an account (max 5) |
| GET | `/api/accounts/{id}` | Owner | One account |
| GET | `/api/accounts/{id}/history` | Owner | Ledger entries, newest first, paged |
| POST | `/api/accounts/{id}/deposits` | Owner | Pretend deposit (**Idempotency-Key** required) |
| POST | `/api/transfers` | Customer | Send money (**Idempotency-Key** required) |
| GET | `/api/transfers/{id}` | Sender or receiver | One transfer |
| GET | `/api/admin/transfers?status=OnHold` | Admin | Review queue |
| POST | `/api/admin/transfers/{id}/approve` | Admin | Release held money |
| POST | `/api/admin/transfers/{id}/reject` | Admin | Refund the sender (reason required) |
| GET | `/api/admin/accounts?search=` | Admin | Find accounts by number, email or name |
| POST | `/api/admin/accounts/{id}/freeze` · `/unfreeze` | Admin | Freeze or unfreeze |
| GET | `/api/admin/audit-logs` | Admin | Search by user, action and date |

Someone else's account returns **404, not 403**, so nobody can find out which account IDs exist.

Example:

```bash
curl -X POST http://localhost:5080/api/transfers \
  -H "Authorization: Bearer $TOKEN" \
  -H "Idempotency-Key: $(uuidgen)" \
  -H "Content-Type: application/json" \
  -d '{"fromAccountId":"…","toAccountNumber":"4123456789","amount":25.00,"description":"Lunch"}'
```

---

## Tests

**68 tests** (xUnit v3). Integration tests start the real API in memory ([`WebApplicationFactory`](tests/MoneyTransfer.Tests/Infrastructure/ApiFactory.cs)) against a **real PostgreSQL database**, created fresh for each test class and dropped afterwards. An in-memory fake database wouldn't do here, because row locks only behave truly on the real thing.

**Concurrency tests** ([`ConcurrencyTests.cs`](tests/MoneyTransfer.Tests/Integration/ConcurrencyTests.cs)):

| Test | Checks |
|---|---|
| 50 transfers of $20 at once from an account holding $500 | Exactly 25 succeed, the balance ends at $0, never negative |
| 100 transfers at once, half A→B and half B→A | No deadlock, and the total money is unchanged |
| The same Idempotency-Key sent 10 times at once | Exactly one transfer is created, 9 replies are replays |
| 60 mixed deposits and transfers at once | Every balance equals its ledger total |
| Two admins approve and reject the same hold at once | Only one wins, the other gets 409 |

**Do the tests really catch bugs?** To check, I removed `FOR UPDATE` from the lock query and ran them. Four of the five concurrency tests failed: all 50 transfers "succeeded" from a $500 account, spending $1,000 that didn't exist. With the lock back, they all pass.

Other tests cover each fraud rule, amount rules, login and roles (customer vs admin, tampered tokens, same error for unknown email and wrong password), frozen accounts, access to other people's accounts, approve/reject with refunds, the audit log, and the fallback when the Java fraud service is broken or slow.

```bash
dotnet test                       # needs PostgreSQL on localhost (user/pass postgres/postgres)
MTS_TEST_DB="Host=…;Username=…;Password=…" dotnet test   # or point at another server
```

GitHub Actions runs the tests, the React build and the Docker build on every push ([`ci.yml`](.github/workflows/ci.yml)).

---

## Run it yourself

### Option A: Docker (easiest)

```bash
cp .env.example .env        # then edit the values
docker compose up --build
```

Open <http://localhost:8080>. Demo users (made up): `alice@example.com`, `bob@example.com` (customers) and `admin@example.com`, all with the `DEMO_PASSWORD` from `.env`.

### Option B: run the parts separately

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download), Node.js 22 and PostgreSQL with a `postgres` user whose password is `postgres` (only for local development).

```bash
# Terminal 1: the API on http://localhost:5080 (creates the database and demo users on first run)
cd src/MoneyTransfer.Api
dotnet run

# Terminal 2: the React app on http://localhost:5173 (forwards /api calls to the API)
cd web
npm install
npm run dev
```

In development the demo password is `Demo1234!` (set in `appsettings.Development.json`, for the made-up users only).

### Configuration

Settings come from `appsettings.json` and can be overridden by environment variables (use `__` for nesting, e.g. `Jwt__SigningKey`). **Secrets are never in the code.**

| Setting | Purpose |
|---|---|
| `ConnectionStrings__Default` or `DATABASE_URL` | PostgreSQL connection |
| `Jwt__SigningKey` | Signs login tokens. Required outside development, 32+ characters |
| `Fraud__*` | Rule limits (see `appsettings.json`) |
| `Limits__MaxTransferAmount`, `Limits__MaxDepositAmount` | Hard limits |
| `FraudService__BaseUrl`, `FraudService__ApiKey` | Optional Java Fraud Alert Service |
| `Demo__Seed`, `Demo__Password` | Create the made-up demo users on startup |

---

## Deploy a free demo

[`render.yaml`](render.yaml) describes a free [Render](https://render.com) deployment: the Docker image plus a PostgreSQL database.

1. Push this repo to GitHub.
2. On Render: **New → Blueprint**, pick the repo.
3. Enter a demo password when asked. Render generates the JWT key and connects the database.
4. Open the URL Render gives you. The free plan sleeps after 15 minutes idle, so the first visit takes about a minute.

---

## Design decisions

- **Pessimistic locking (`FOR UPDATE`) over optimistic concurrency.** Optimistic concurrency (a version column, retry on conflict) is great when conflicts are rare. Payments from one busy account conflict often, and retries would make users wait unpredictably. Locks make them queue in order instead.
- **Read Committed + row locks, not Serializable.** Serializable would also be safe, but it fails conflicting transactions, which then need retry loops. Row locks give the same safety for this case with simpler code.
- **Rejections return 422 and are saved.** The request was understood but refused for a business reason. Saving it means retries get the same answer and support can see what happened.
- **Holds take the money immediately.** Otherwise a customer could start a $10,000 transfer, have it held, and spend the same money elsewhere while it waits.
- **Ledger plus a balance column.** The ledger is the full, unchangeable history. The balance makes reads fast. A test checks they always agree.

**What I'd add for production:** refresh tokens and multi-factor login; an *outbox* table so outcome reports to the fraud service survive restarts; not holding row locks during the remote fraud call (check first, then lock); multiple currencies with exchange rates; monitoring and alerts; and partitioning the ledger table by month as it grows.

---

## Interview questions this project answers

<details>
<summary><b>What stops two transfers from spending the same money?</b></summary>

Both run inside a database transaction and lock the account rows with `SELECT ... FOR UPDATE`. The second one waits until the first commits, then reads the new balance. The concurrency test with 50 parallel transfers proves it.
</details>

<details>
<summary><b>What happens if the user clicks Send twice?</b></summary>

The React app makes one Idempotency-Key per payment and sends it with every retry. The key is saved with a unique index, so the database itself refuses a second transfer with the same key, and the API returns the first result again.
</details>

<details>
<summary><b>How do you avoid deadlocks?</b></summary>

Deadlocks happen when two transactions each hold a lock the other needs. Every transfer locks its two accounts in the same order (lowest ID first), so that circle can't form. A test runs 100 transfers in both directions at once.
</details>

<details>
<summary><b>Why decimal and not double?</b></summary>

`double` is binary floating point and can't represent 0.10 exactly, so adding ten 10-cent payments doesn't give exactly $1.00. `decimal` stores base-10 digits exactly. There's a unit test that shows the difference.
</details>

<details>
<summary><b>How do you know the audit log is complete?</b></summary>

Audit rows are added to the same EF Core unit of work as the change, so they're saved by the same `SaveChanges` and committed in the same database transaction. If the change rolls back, so does its audit row, and the other way round.
</details>

<details>
<summary><b>Why does someone else's account return 404 instead of 403?</b></summary>

403 would confirm the account exists. 404 reveals nothing, which makes it harder to probe the system.
</details>

<details>
<summary><b>How would this connect to another system?</b></summary>

Through the `IFraudChecker` interface. The HTTP version calls a separate Java service with a 2 second timeout and falls back to the built-in rules if it fails, so an outage in one system doesn't stop payments.
</details>

---

## Project layout

```
src/MoneyTransfer.Api/
  Controllers/     HTTP endpoints (thin: they call services)
  Services/        TransferService, AccountService, AdminService, AuthService, AuditLogger, RowLocks, Idempotency
  Fraud/           IFraudChecker, rules, built-in checker, HTTP checker for the Java service
  Domain/          User, Account, Transaction, LedgerEntry, AuditLog
  Data/            AppDbContext, migrations, demo seeder
  Infrastructure/  Errors, settings, health check
tests/MoneyTransfer.Tests/
  Unit/            Fraud rules, money rules
  Integration/     Auth, accounts, transfers, fraud review, concurrency, fraud service
web/src/
  pages/           Login, Accounts, AccountHistory, SendMoney, ReviewQueue, AdminAccounts, AuditLog
  api.ts           Typed API client
```
