# Money Transfer Service

[![CI](https://github.com/Saniya513/money-transfer-service/actions/workflows/ci.yml/badge.svg)](https://github.com/Saniya513/money-transfer-service/actions/workflows/ci.yml)

**Live demo:** https://money-transfer-service-krca.onrender.com, connected to the live [Fraud Alert Service](https://github.com/Saniya513/fraud-alert-service). It's on a free plan, so the first load can take about a minute.

A small banking app: customers open accounts and send money to each other, and an admin reviews transfers that the fraud rules hold. The backend is ASP.NET Core with PostgreSQL and the frontend is React + TypeScript.

What I focused on is the part that's easy to get wrong with money: a transfer has to be all or nothing, a retry must never charge twice, and two transfers running at the same time must not spend the same balance.

All accounts and amounts are made up. I used AI coding tools for help along the way.

| Accounts | Send money | Admin review queue |
|---|---|---|
| ![Accounts](docs/screenshots/accounts.png) | ![Send money](docs/screenshots/send-money.png) | ![Review queue](docs/screenshots/review-queue.png) |

Stack: C# / .NET 10, ASP.NET Core, EF Core, PostgreSQL, React 19, TypeScript, Vite, xUnit, Docker, GitHub Actions.

## Features

**Customers:** register (with a confirmed password that needs a capital letter, 2 numbers and a special character) and log in, open chequing or savings accounts (CAD), ask to close an empty account, make a pretend deposit, send money by account number, see balances and history (newest first), and open any transaction to see its details, including what happened to a held payment. If the bank declines a new account or keeps an account open, the customer sees the decision, the reason and the date. The review step warns if you sent the same amount to the same account in the last 10 minutes.

**Admins:** approve or decline new accounts and requests to close one, open each held transfer to see both customers, account ages, earlier transfers between them and which system held it, then approve (with a confirmation) or reject (rejecting refunds the sender), freeze and unfreeze accounts, search the audit log. Admins can't send a customer's money anywhere themselves.

## How a transfer works

The code is in [`TransferService.cs`](src/MoneyTransfer.Api/Services/TransferService.cs).

1. The React app creates an `Idempotency-Key` (a UUID) for each payment and reuses it on retries.
2. If that key was already used by this user, the API returns the saved result and moves no money. Same key with different details gets a 409.
3. Inside one database transaction, both accounts are locked with `SELECT ... FOR UPDATE`, always lowest id first so A→B and B→A can't deadlock.
4. Status, currency and balance are checked after the lock, then the fraud rules run.
5. Balances, two ledger entries, the transaction row and the audit row are saved and committed together.

A transfer ends up `Completed`, `OnHold` (money has left the sender, waiting for an admin), `Rejected` (nothing moved, but the record is kept), or `Reversed` (admin rejected a hold and the sender was refunded).

Some details:

- Money is `decimal` in C# and `numeric(18,2)` in Postgres, and there's a `CHECK (balance >= 0)` on accounts.
- `ledger_entries` is append only. `accounts.balance` is a cached sum, and the tests check they always match.
- Audit rows are saved in the same transaction as the change.
- Opening an account uses an `Idempotency-Key` too, so a double click opens one account, not two. The customer's row is locked while opening, so parallel requests can't get past the 5-account limit.
- New accounts start as "waiting for approval" and can't move money until an admin approves them. Declined accounts don't count toward the limit of 5. Demo accounts are created already approved.
- Closing needs a $0 balance and no transfers on hold. The customer asks, the account waits (it can't send or receive, so the balance stays at $0), and an admin closes it or keeps it open. A closed account keeps its history.
- A customer can only open transactions on their own accounts, and only sees their own side: the person who received money doesn't see why it was held or the bank's note.
- Every decision is in the audit log. Turn the approval step off with `Limits__AccountChangesNeedApproval=false`.
- Someone else's account returns 404, not 403.
- If two retries with the same key race, the unique index on `(created_by_id, idempotency_key)` rejects the second insert, which then rolls back and returns the first result.

## Fraud rules

| Rule | Fires when | Decision |
|---|---|---|
| `LARGE_AMOUNT` | $10,000 or more | Hold |
| `RAPID_FIRE` | More than 5 transfers from one account in 10 minutes | Hold |
| `BIG_FIRST_PAYMENT` | First transfer to this receiver, $3,000 or more | Hold |
| `DAILY_LIMIT` | Today's total would go over $25,000 | Reject |

The strictest decision wins. Limits are in `appsettings.json`.

Customers only see a plain reason, like "We check larger transfers from newly opened accounts." The exact amounts and rule details are shown to the review team only, so the checks can't be worked around ([`CustomerReasons.cs`](src/MoneyTransfer.Api/Fraud/CustomerReasons.cs)). The daily limit is the exception, since it's an account limit customers should know.

If `FraudService:BaseUrl` is set, transfers are checked by my [Fraud Alert Service](https://github.com/Saniya513/fraud-alert-service) (Java / Spring Boot) instead, through [`HttpFraudChecker.cs`](src/MoneyTransfer.Api/Fraud/HttpFraudChecker.cs). It has a 2 second timeout, and if the call fails the C# rules decide, so transfers keep working when that service is down. When an admin approves or rejects a hold, the outcome is posted back to it.

## Running it

With Docker:

```bash
cp .env.example .env        # set the values
docker compose up --build
```

Then open http://localhost:8080. Demo users are `alice@example.com` and `bob@example.com` (customers) and `admin@example.com`, with `DEMO_PASSWORD` from `.env`.

Without Docker you need the .NET 10 SDK, Node 22 and PostgreSQL (user and password `postgres` locally):

```bash
cd src/MoneyTransfer.Api && dotnet run     # API on :5080, creates the DB and demo users
cd web && npm install && npm run dev       # React on :5173, proxies /api
```

The development demo password is `Demo1234!`. Swagger is at `/swagger`.

Main settings (environment variables): `ConnectionStrings__Default` or `DATABASE_URL`, `Jwt__SigningKey` (32+ characters, required outside development), `Fraud__*` and `Limits__*`, `FraudService__BaseUrl` and `FraudService__ApiKey`, `Demo__Seed` and `Demo__Password`.

### Online (free)

[`render.yaml`](render.yaml) runs it on Render's free plan with the database on Neon's free plan (Render's own free databases are deleted after 30 days):

1. On https://neon.com, create a project `money-transfer` with a database `money_transfer`. Under **Connect**, turn connection pooling off and copy the connection string.
2. On https://render.com, **New → Blueprint**, pick this repo, and fill in `DATABASE_URL` (the Neon string) and `Demo__Password`.
3. To use the Java fraud service, deploy [fraud-alert-service](https://github.com/Saniya513/fraud-alert-service) first, then fill in `FraudService__BaseUrl` with its address and `FraudService__ApiKey` with its key. Left empty, the C# rules decide.

Free services sleep after 15 minutes without visits. If the fraud service is asleep, the 2 second timeout runs out and the C# rules decide; the admin review page shows `local-rules-fallback` for those.

## Tests

```bash
dotnet test     # needs PostgreSQL on localhost, or set MTS_TEST_DB
```

103 xUnit tests. The integration tests run the API with `WebApplicationFactory` against a real Postgres database, because row locks don't mean anything on an in-memory fake. The concurrency tests include 50 parallel $20 transfers from a $500 account (exactly 25 succeed), 100 transfers in both directions at once (no deadlock), and the same idempotency key sent 10 times at once (one transfer). When I removed `FOR UPDATE`, four of the five concurrency tests failed.

CI runs the tests, the React build and the Docker build on every push.

## What I'd do next

- Refresh tokens and 2FA
- An outbox table so outcome reports to the fraud service survive a restart
- Call the fraud service before taking the row locks instead of while holding them
