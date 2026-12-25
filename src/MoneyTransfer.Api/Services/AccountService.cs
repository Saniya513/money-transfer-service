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
            .Select(a => new AccountResponse(a.Id, a.AccountNumber, a.Type, a.Currency, a.Balance, a.Status, a.CreatedAt))
            .ToListAsync(ct);

    public async Task<AccountResponse> GetAsync(Guid userId, Guid accountId, CancellationToken ct) =>
        (await FindOwnedAsync(userId, accountId, ct)).ToResponse();

    public async Task<AccountResponse> OpenAsync(Guid userId, OpenAccountRequest request, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Type))
            throw AppException.BadRequest("Account type must be Chequing or Savings.");
        if (await db.Accounts.CountAsync(a => a.OwnerId == userId, ct) >= MaxAccountsPerCustomer)
            throw AppException.Conflict($"You can have at most {MaxAccountsPerCustomer} accounts.");

        // Account numbers are random, so they can't be guessed in order. On the rare clash, try again.
        for (var attempt = 0; ; attempt++)
        {
            var account = new Account
            {
                AccountNumber = NewAccountNumber(),
                OwnerId = userId,
                Type = request.Type,
                Currency = Money.Currency,
                CreatedAt = clock.GetUtcNow(),
            };
            db.Accounts.Add(account);
            audit.Add(AuditActions.AccountOpened, nameof(Account), account.Id, new { account.AccountNumber, account.Type });
            try
            {
                await db.SaveChangesAsync(ct);
                return account.ToResponse();
            }
            catch (DbUpdateException ex) when (attempt < 5 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear();
            }
        }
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
            throw AppException.Conflict("This account is frozen. Contact support.");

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
