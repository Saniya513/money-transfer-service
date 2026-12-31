using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;
using Npgsql;

namespace MoneyTransfer.Api.Services;

public class AccountService(AppDbContext db, AuditLogger audit, IOptions<LimitsOptions> limits, TimeProvider clock)
{
    public const int MaxAccountsPerCustomer = 5;

    public async Task<IReadOnlyList<AccountResponse>> ListAsync(Guid userId, CancellationToken ct) =>
        await db.Accounts.AsNoTracking()
            .Where(a => a.OwnerId == userId)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new AccountResponse(a.Id, a.AccountNumber, a.Type, a.Currency, a.Balance, a.Status, a.CreatedAt, a.ClosedAt, a.ReviewNote, a.ReviewedAt))
            .ToListAsync(ct);

    public async Task<AccountResponse> GetAsync(Guid userId, Guid accountId, CancellationToken ct) =>
        (await FindOwnedAsync(userId, accountId, ct)).ToResponse();

    /// <summary>
    /// Opens an account. Needs an Idempotency-Key, so a double click or a retry opens one account,
    /// not two: the same key returns the account it already opened.
    /// </summary>
    /// <param name="preApproved">True for accounts the app creates itself (demo data), which skip the admin review.</param>
    public async Task<OpenAccountResult> OpenAsync(Guid userId, OpenAccountRequest request, string? idempotencyKey, CancellationToken ct, bool preApproved = false)
    {
        Idempotency.ValidateKey(idempotencyKey);
        var key = idempotencyKey!;
        if (!Enum.IsDefined(request.Type))
            throw AppException.BadRequest("Account type must be Chequing or Savings.");

        var existing = await FindOpenedWithKeyAsync(userId, key, request.Type, ct);
        if (existing is not null) return new OpenAccountResult(existing, Replayed: true);

        // Account numbers are random, so they can't be guessed in order. On the rare clash, try again.
        for (var attempt = 0; ; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            // Lock the customer's row, so two requests at once can't both get under the account limit.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM users WHERE id = {userId} FOR UPDATE", ct);

            if (await db.Accounts.CountAsync(a => a.OwnerId == userId && a.Status != AccountStatus.Closed && a.Status != AccountStatus.Declined, ct) >= MaxAccountsPerCustomer)
                throw AppException.Conflict($"You can have at most {MaxAccountsPerCustomer} open accounts.");

            var account = new Account
            {
                AccountNumber = NewAccountNumber(),
                OwnerId = userId,
                Type = request.Type,
                Currency = Money.Currency,
                CreatedAt = clock.GetUtcNow(),
                IdempotencyKey = key,
                Status = preApproved || !limits.Value.AccountChangesNeedApproval ? AccountStatus.Active : AccountStatus.Pending,
            };
            db.Accounts.Add(account);
            audit.Add(AuditActions.AccountOpened, nameof(Account), account.Id, new { account.AccountNumber, type = account.Type.ToString(), status = account.Status.ToString() });
            try
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new OpenAccountResult(account.ToResponse(), Replayed: false);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                if (pg.ConstraintName == AppDbContext.AccountIdempotencyIndex)
                {
                    // Another request with the same key opened the account first. Return that one.
                    var winner = await FindOpenedWithKeyAsync(userId, key, request.Type, ct);
                    return new OpenAccountResult(winner!, Replayed: true);
                }
                if (attempt >= 5) throw;
            }
        }
    }

    /// <summary>
    /// Closes an empty account. The account and its history stay (banks keep records), but it can't
    /// be used again. It must be active, have a $0 balance, and have no transfers waiting on review.
    /// </summary>
    public async Task<AccountResponse> CloseAsync(Guid userId, Guid accountId, CancellationToken ct)
    {
        await FindOwnedAsync(userId, accountId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        // The lock makes a transfer or deposit that is running right now finish first, so the balance we check is final.
        var account = (await RowLocks.LockAccountsAsync(db, [accountId], ct))[accountId];

        if (account.Status is AccountStatus.Closed or AccountStatus.Declined)
            throw AppException.Conflict("This account is already closed.");
        if (account.Status == AccountStatus.Closing)
            throw AppException.Conflict("This account is already waiting to be closed.");
        if (account.Status == AccountStatus.Frozen)
            throw AppException.Conflict("A frozen account can't be closed. Contact support.");
        if (account.Balance != 0)
            throw AppException.Conflict($"Move the {Money.Format(account.Balance)} out of this account before closing it.");
        if (await db.Transactions.AnyAsync(t => t.Status == TransactionStatus.OnHold && (t.FromAccountId == accountId || t.ToAccountId == accountId), ct))
            throw AppException.Conflict("This account has a transfer waiting for review. Try again once it's decided.");

        // An account that was never approved can be cancelled straight away. Closing a working account
        // goes to an admin first; while it waits, it can't send or receive, so the balance stays at $0.
        if (account.Status == AccountStatus.Active && limits.Value.AccountChangesNeedApproval)
        {
            account.Status = AccountStatus.Closing;
            account.ReviewNote = null; // a remark on an earlier refused request no longer applies
            audit.Add(AuditActions.AccountCloseRequested, nameof(Account), account.Id, new { account.AccountNumber });
        }
        else
        {
            account.Status = AccountStatus.Closed;
            account.ClosedAt = clock.GetUtcNow();
            audit.Add(AuditActions.AccountClosed, nameof(Account), account.Id, new { account.AccountNumber });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return account.ToResponse();
    }

    private async Task<AccountResponse?> FindOpenedWithKeyAsync(Guid userId, string key, AccountType type, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.OwnerId == userId && a.IdempotencyKey == key, ct);
        if (account is not null && account.Type != type)
            throw AppException.Conflict("This Idempotency-Key was already used to open a different account. Use a new key.");
        return account?.ToResponse();
    }

    public async Task<PagedResponse<HistoryItem>> HistoryAsync(Guid userId, Guid accountId, int page, int pageSize, CancellationToken ct)
    {
        await FindOwnedAsync(userId, accountId, ct);
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.LedgerEntries.AsNoTracking().Where(l => l.AccountId == accountId);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(l => l.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(l => new HistoryItem(l.Id, l.TransactionId, l.Transaction!.Kind, l.Transaction.Status, l.Amount, l.BalanceAfter, l.Description, l.CreatedAt))
            .ToListAsync(ct);
        return new PagedResponse<HistoryItem>(items, page, pageSize, total);
    }

    /// <summary>One transaction on one of the user's accounts. 404 unless it touched that account's ledger.</summary>
    public async Task<AccountTransactionDetails> TransactionAsync(Guid userId, Guid accountId, Guid transactionId, CancellationToken ct)
    {
        var account = await FindOwnedAsync(userId, accountId, ct);
        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(l => l.AccountId == accountId && l.TransactionId == transactionId)
            .OrderBy(l => l.Id)
            .Select(l => new LedgerLine(l.Amount, l.BalanceAfter, l.Description, l.CreatedAt))
            .ToListAsync(ct);
        if (entries.Count == 0) throw AppException.NotFound("Transaction not found.");

        var t = await db.Transactions.AsNoTracking()
            .Include(x => x.FromAccount).Include(x => x.ToAccount)
            .SingleAsync(x => x.Id == transactionId, ct);
        var incoming = t.ToAccountId == account.Id;
        // The receiver doesn't see why the sender's transfer was checked, or an admin's note to the sender.
        var reasons = incoming ? [] : Fraud.CustomerReasons.For(t.FlagReasons);
        return new AccountTransactionDetails(
            t.Id, t.Kind, t.Status, incoming, t.Amount, t.Currency,
            t.FromAccount?.AccountNumber, t.ToAccount!.AccountNumber, t.Description,
            incoming ? null : t.StatusReason, reasons, t.CreatedAt, t.ReviewedAt, entries);
    }

    /// <summary>A pretend deposit (like cash at a branch). Idempotent: retrying with the same key adds the money once.</summary>
    public async Task<MoneyResult> DepositAsync(Guid userId, Guid accountId, DepositRequest request, string? idempotencyKey, CancellationToken ct)
    {
        Idempotency.ValidateKey(idempotencyKey);
        var key = idempotencyKey!;
        Money.Validate(request.Amount, limits.Value.MaxDepositAmount);
        var description = Clean(request.Description);
        var hash = Idempotency.Hash("deposit", accountId, request.Amount, description);

        var existing = await Idempotency.FindExistingAsync(db, userId, key, hash, ct);
        if (existing is not null) return new MoneyResult(existing.ToResponse(), Replayed: true);

        await FindOwnedAsync(userId, accountId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var account = (await RowLocks.LockAccountsAsync(db, [accountId], ct))[accountId];
        if (account.Status != AccountStatus.Active)
            throw AppException.Conflict(Account.WhyNotUsable(account.Status));

        var now = clock.GetUtcNow();
        account.Balance += request.Amount;
        var transaction = new Transaction
        {
            Kind = TransactionKind.Deposit,
            ToAccountId = account.Id,
            Amount = request.Amount,
            Currency = account.Currency,
            Status = TransactionStatus.Completed,
            Description = description,
            CreatedById = userId,
            IdempotencyKey = key,
            RequestHash = hash,
            CreatedAt = now,
        };
        db.Transactions.Add(transaction);
        db.LedgerEntries.Add(new LedgerEntry
        {
            AccountId = account.Id,
            TransactionId = transaction.Id,
            Amount = request.Amount,
            BalanceAfter = account.Balance,
            Description = description ?? "Deposit",
            CreatedAt = now,
        });
        audit.Add(AuditActions.Deposit, nameof(Transaction), transaction.Id, new { account.AccountNumber, request.Amount });

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (Idempotency.IsDuplicateKey(ex))
        {
            // Another request with the same key finished first. Undo ours and return theirs.
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await Idempotency.FindExistingAsync(db, userId, key, hash, ct);
            return new MoneyResult(winner!.ToResponse(), Replayed: true);
        }

        return new MoneyResult(transaction.ToResponse(null, account), Replayed: false);
    }

    /// <summary>
    /// Finds an account the user owns. Someone else's account gets the same "not found" as a missing
    /// one, so nobody can probe which account ids exist.
    /// </summary>
    private async Task<Account> FindOwnedAsync(Guid userId, Guid accountId, CancellationToken ct) =>
        await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId && a.OwnerId == userId, ct)
        ?? throw AppException.NotFound("Account not found.");

    internal static string? Clean(string? description)
    {
        var value = description?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (value.Length > 140) throw AppException.BadRequest("Description can be at most 140 characters.");
        return value;
    }

    private static string NewAccountNumber() =>
        "4" + RandomNumberGenerator.GetInt32(0, 1_000_000_000).ToString("D9");
}
