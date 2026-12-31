using System.Data;
using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Fraud;
using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Api.Services;

/// <summary>
/// What admins can do. Admins can release or refund held money and freeze accounts, but they can't
/// send a customer's money anywhere else.
/// </summary>
public class AdminService(AppDbContext db, AuditLogger audit, TransferService transfers, IFraudChecker fraud, TimeProvider clock)
{
    public async Task<IReadOnlyList<AdminTransferResponse>> ListTransfersAsync(TransactionStatus? status, CancellationToken ct)
    {
        var query = TransfersWithOwners();
        if (status is not null) query = query.Where(t => t.Status == status);
        var list = await query.OrderByDescending(t => t.CreatedAt).Take(200).ToListAsync(ct);
        return list.Select(ToAdminResponse).ToList();
    }

    /// <summary>One transfer with both customers, their accounts, and the history between them.</summary>
    public async Task<AdminTransferDetails> GetTransferAsync(Guid id, CancellationToken ct)
    {
        var t = await TransfersWithOwners().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw AppException.NotFound("Transfer not found.");
        var from = t.FromAccount!;
        var to = t.ToAccount!;

        var since = t.CreatedAt.AddHours(-24);
        var sentLast24h = await db.Transactions.AsNoTracking()
            .Where(x => x.Kind == TransactionKind.Transfer && x.FromAccount!.OwnerId == from.OwnerId
                && x.CreatedAt >= since && x.CreatedAt <= t.CreatedAt
                && (x.Status == TransactionStatus.Completed || x.Status == TransactionStatus.OnHold))
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Total = g.Sum(x => x.Amount) })
            .SingleOrDefaultAsync(ct);

        var between = await TransfersWithOwners()
            .Where(x => x.Id != t.Id
                && ((x.FromAccountId == from.Id && x.ToAccountId == to.Id) || (x.FromAccountId == to.Id && x.ToAccountId == from.Id)))
            .OrderByDescending(x => x.CreatedAt).Take(10).ToListAsync(ct);

        var reviewer = t.ReviewedById is null ? null
            : await db.Users.AsNoTracking().Where(u => u.Id == t.ReviewedById).Select(u => u.Email).SingleOrDefaultAsync(ct);

        return new AdminTransferDetails(
            ToAdminResponse(t), Party(from), Party(to), reviewer,
            sentLast24h?.Count ?? 0, sentLast24h?.Total ?? 0m,
            between.Select(ToAdminResponse).ToList());
    }

    private IQueryable<Transaction> TransfersWithOwners() => db.Transactions.AsNoTracking()
        .Include(t => t.FromAccount).ThenInclude(a => a!.Owner)
        .Include(t => t.ToAccount).ThenInclude(a => a!.Owner)
        .Where(t => t.Kind == TransactionKind.Transfer);

    private static AdminTransferResponse ToAdminResponse(Transaction t) => new(
        t.Id, t.Status, t.Amount, t.Currency,
        t.FromAccount!.AccountNumber, t.ToAccount!.AccountNumber,
        t.FromAccount.Owner!.FullName, t.ToAccount.Owner!.FullName,
        t.Description, t.FlagReasons, t.StatusReason, t.CheckedBy, t.CreatedAt, t.ReviewedAt);

    private static ReviewParty Party(Account a) => new(
        a.Id, a.AccountNumber, a.Type, a.Status, a.Balance, a.CreatedAt, a.Owner!.FullName, a.Owner.Email, a.Owner.CreatedAt);

    public async Task<TransactionResponse> ApproveAsync(Guid adminId, Guid transactionId, CancellationToken ct)
    {
        TransactionResponse result;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            var t = await LockHeldAsync(transactionId, ct);
            var accounts = await RowLocks.LockAccountsAsync(db, [t.FromAccountId!.Value, t.ToAccountId], ct);
            var from = accounts[t.FromAccountId.Value];
            var to = accounts[t.ToAccountId];
            if (to.Status != AccountStatus.Active)
                throw AppException.Conflict("The receiving account is frozen. Reject this transfer to refund the sender instead.");

            var now = clock.GetUtcNow();
            transfers.Credit(to, t, $"Transfer from {from.AccountNumber} (released after review)", now);
            t.Status = TransactionStatus.Completed;
            t.ReviewedById = adminId;
            t.ReviewedAt = now;
            audit.Add(AuditActions.TransferApproved, nameof(Transaction), t.Id, new { t.Amount, to = to.AccountNumber });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            result = t.ToResponse(from, to);
        }

        // Tell the fraud checker after the commit. A failure here must never undo the approval.
        await fraud.ReportOutcomeAsync(transactionId, TransactionStatus.Completed, result.ReviewedAt!.Value, ct);
        return result;
    }

    /// <summary>Refunds held money to the sender. The refund is a new ledger entry; nothing is deleted.</summary>
    public async Task<TransactionResponse> RejectAsync(Guid adminId, Guid transactionId, RejectRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 300)
            throw AppException.BadRequest("Give a reason (up to 300 characters). The customer will see it.");

        TransactionResponse result;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            var t = await LockHeldAsync(transactionId, ct);
            var accounts = await RowLocks.LockAccountsAsync(db, [t.FromAccountId!.Value, t.ToAccountId], ct);
            var from = accounts[t.FromAccountId.Value];
            var to = accounts[t.ToAccountId];

            var now = clock.GetUtcNow();
            from.Balance += t.Amount;
            db.LedgerEntries.Add(new LedgerEntry
            {
                AccountId = from.Id,
                TransactionId = t.Id,
                Amount = t.Amount,
                BalanceAfter = from.Balance,
                Description = $"Refund: transfer to {to.AccountNumber} was reversed",
                CreatedAt = now,
            });
            t.Status = TransactionStatus.Reversed;
            t.StatusReason = reason;
            t.ReviewedById = adminId;
            t.ReviewedAt = now;
            audit.Add(AuditActions.TransferReversed, nameof(Transaction), t.Id, new { t.Amount, from = from.AccountNumber, reason });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            result = t.ToResponse(from, to);
        }

        await fraud.ReportOutcomeAsync(transactionId, TransactionStatus.Reversed, result.ReviewedAt!.Value, ct);
        return result;
    }

    public async Task<IReadOnlyList<AdminAccountResponse>> ListAccountsAsync(string? search, AccountStatus? status, CancellationToken ct)
    {
        var query = db.Accounts.AsNoTracking();
        if (status is not null) query = query.Where(a => a.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            query = query.Where(a => a.AccountNumber.StartsWith(s) || a.Owner!.Email.Contains(s) || a.Owner.FullName.ToLower().Contains(s));
        }
        return await query.OrderByDescending(a => a.CreatedAt).Take(200)
            .Select(a => new AdminAccountResponse(a.Id, a.AccountNumber, a.Type, a.Balance, a.Status, a.Owner!.Email, a.Owner.FullName, a.CreatedAt))
            .ToListAsync(ct);
    }

    /// <summary>Lets a new account be used, or closes an account whose owner asked to close it.</summary>
    public async Task<AccountResponse> ApproveAccountAsync(Guid accountId, CancellationToken ct) =>
        await DecideAccountAsync(accountId, approve: true, reason: null, ct);

    /// <summary>
    /// Turns down a new account (it can never be used and no longer counts toward the limit), or
    /// turns down a request to close one (it becomes active again).
    /// </summary>
    public async Task<AccountResponse> DeclineAccountAsync(Guid accountId, RejectRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 300)
            throw AppException.BadRequest("Give a reason (up to 300 characters). The customer will see it.");
        return await DecideAccountAsync(accountId, approve: false, reason, ct);
    }

    private async Task<AccountResponse> DecideAccountAsync(Guid accountId, bool approve, string? reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var account = (await RowLocks.LockAccountsAsync(db, [accountId], ct)).GetValueOrDefault(accountId)
            ?? throw AppException.NotFound("Account not found.");
        account.ReviewedAt = clock.GetUtcNow();
        switch (account.Status, approve)
        {
            case (AccountStatus.Pending, true):
                account.Status = AccountStatus.Active;
                account.ReviewNote = null;
                audit.Add(AuditActions.AccountApproved, nameof(Account), account.Id, new { account.AccountNumber });
                break;
            case (AccountStatus.Pending, false):
                account.Status = AccountStatus.Declined;
                account.ClosedAt = clock.GetUtcNow();
                account.ReviewNote = reason;
                audit.Add(AuditActions.AccountDeclined, nameof(Account), account.Id, new { account.AccountNumber, reason });
                break;
            case (AccountStatus.Closing, true):
                // Nothing can move money in or out while it waits, but check anyway: money is never closed away.
                if (account.Balance != 0)
                    throw AppException.Conflict($"This account still holds {Money.Format(account.Balance)}. Reject the request instead.");
                account.Status = AccountStatus.Closed;
                account.ClosedAt = clock.GetUtcNow();
                account.ReviewNote = null;
                audit.Add(AuditActions.AccountClosed, nameof(Account), account.Id, new { account.AccountNumber });
                break;
            case (AccountStatus.Closing, false):
                account.Status = AccountStatus.Active;
                account.ReviewNote = reason;
                audit.Add(AuditActions.AccountCloseRejected, nameof(Account), account.Id, new { account.AccountNumber, reason });
                break;
            default:
                throw AppException.Conflict($"Only new accounts and accounts waiting to be closed can be approved or declined. This one is {account.Status}.");
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return account.ToResponse();
    }

    public async Task<AccountResponse> SetFrozenAsync(Guid accountId, bool frozen, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        // Locking means a freeze waits for any transfer already in progress on this account to finish.
        var account = (await RowLocks.LockAccountsAsync(db, [accountId], ct)).GetValueOrDefault(accountId)
            ?? throw AppException.NotFound("Account not found.");
        if (account.Status is not (AccountStatus.Active or AccountStatus.Frozen))
            throw AppException.Conflict(account.Status is AccountStatus.Pending or AccountStatus.Closing
                ? "This account is waiting for a decision. Approve or decline it instead."
                : "This account is closed, so it can't be frozen or unfrozen.");
        var target = frozen ? AccountStatus.Frozen : AccountStatus.Active;
        if (account.Status != target)
        {
            account.Status = target;
            audit.Add(frozen ? AuditActions.AccountFrozen : AuditActions.AccountUnfrozen, nameof(Account), account.Id, new { account.AccountNumber });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return account.ToResponse();
    }

    public async Task<PagedResponse<AuditLogResponse>> SearchAuditAsync(
        string? actorEmail, string? action, DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(actorEmail)) query = query.Where(a => a.ActorEmail!.Contains(actorEmail.Trim().ToLower()));
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(a => a.Action == action.Trim());
        if (from is not null) query = query.Where(a => a.CreatedAt >= from);
        if (to is not null) query = query.Where(a => a.CreatedAt < to);

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new AuditLogResponse(a.Id, a.ActorId, a.ActorEmail, a.Action, a.EntityType, a.EntityId, a.Details, a.IpAddress, a.CreatedAt))
            .ToListAsync(ct);
        return new PagedResponse<AuditLogResponse>(items, page, pageSize, total);
    }

    private async Task<Transaction> LockHeldAsync(Guid id, CancellationToken ct)
    {
        var t = await RowLocks.LockTransactionAsync(db, id, ct) ?? throw AppException.NotFound("Transfer not found.");
        if (t.Status != TransactionStatus.OnHold)
            throw AppException.Conflict($"Only transfers on hold can be reviewed. This one is {t.Status}.");
        return t;
    }
}
