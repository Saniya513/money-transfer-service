using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Fraud;
using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Api.Services;

/// <summary>
/// Sends money between accounts. This is the heart of the project: see "How one transfer runs"
/// in the README for the same steps as a diagram.
/// </summary>
public class TransferService(
    AppDbContext db,
    IFraudChecker fraud,
    AuditLogger audit,
    IOptions<LimitsOptions> limits,
    TimeProvider clock)
{
    public async Task<MoneyResult> TransferAsync(Guid userId, TransferRequest request, string? idempotencyKey, CancellationToken ct)
    {
        // Steps 1-3: check the key, the amount and the request details. Nothing is locked yet.
        Idempotency.ValidateKey(idempotencyKey);
        var key = idempotencyKey!;
        Money.Validate(request.Amount, limits.Value.MaxTransferAmount);
        var toNumber = (request.ToAccountNumber ?? "").Trim();
        var description = AccountService.Clean(request.Description);
        var hash = Idempotency.Hash("transfer", request.FromAccountId, toNumber, request.Amount, description);

        // Step 4: has this key been seen before? Then answer the same way again, and move no money.
        var existing = await Idempotency.FindExistingAsync(db, userId, key, hash, ct);
        if (existing is not null) return new MoneyResult(existing.ToResponse(), Replayed: true);

        var fromId = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == request.FromAccountId && a.OwnerId == userId)
            .Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct)
            ?? throw AppException.NotFound("Sending account not found.");
        var toId = await db.Accounts.AsNoTracking()
            .Where(a => a.AccountNumber == toNumber)
            .Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct)
            ?? throw AppException.NotFound("No account has that account number.");
        if (fromId == toId)
            throw AppException.BadRequest("You can't send money to the same account.");

        // Step 5: start a database transaction and lock both accounts (lowest id first).
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var locked = await RowLocks.LockAccountsAsync(db, [fromId, toId], ct);
        var from = locked[fromId];
        var to = locked[toId];
        var now = clock.GetUtcNow();

        var transaction = new Transaction
        {
            Kind = TransactionKind.Transfer,
            FromAccountId = from.Id,
            ToAccountId = to.Id,
            Amount = request.Amount,
            Currency = from.Currency,
            Description = description,
            CreatedById = userId,
            IdempotencyKey = key,
            RequestHash = hash,
            CreatedAt = now,
        };

        // Step 6: business checks. These read the balance *after* taking the lock, so it is up to date.
        var problem =
            from.Status != AccountStatus.Active ? "Your account is frozen. Contact support." :
            to.Status != AccountStatus.Active ? "The receiving account can't accept money right now." :
            from.Currency != to.Currency ? "Both accounts must use the same currency." :
            from.Balance < request.Amount ? "Not enough money in the account." :
            null;

        // Step 7: fraud rules (only when the transfer could otherwise go ahead).
        FraudVerdict? verdict = null;
        if (problem is null)
        {
            verdict = await fraud.CheckAsync(new FraudCheckRequest(
                transaction.Id, from.Id, to.Id, userId, request.Amount, from.Currency, now, from.CreatedAt), ct);
            transaction.FlagReasons = verdict.Reasons.ToList();
            if (verdict.Decision == FraudDecision.Reject)
                problem = string.Join(" ", verdict.Reasons.Select(r => r.Message));
        }

        // Step 8: move the money, or record the rejection, and write the audit row.
        if (problem is not null)
        {
            transaction.Status = TransactionStatus.Rejected;
            transaction.StatusReason = problem;
            audit.Add(AuditActions.TransferRejected, nameof(Transaction), transaction.Id,
                new { from = from.AccountNumber, to = to.AccountNumber, request.Amount, reason = problem });
        }
        else
        {
            var held = verdict!.Decision == FraudDecision.Hold;
            transaction.Status = held ? TransactionStatus.OnHold : TransactionStatus.Completed;

            from.Balance -= request.Amount;
            db.LedgerEntries.Add(new LedgerEntry
            {
                AccountId = from.Id,
                TransactionId = transaction.Id,
                Amount = -request.Amount,
                BalanceAfter = from.Balance,
                Description = $"Transfer to {to.AccountNumber}" + (description is null ? "" : $": {description}"),
                CreatedAt = now,
            });

            if (!held)
                Credit(to, transaction, $"Transfer from {from.AccountNumber}" + (description is null ? "" : $": {description}"), now);

            audit.Add(held ? AuditActions.TransferHeld : AuditActions.TransferCompleted, nameof(Transaction), transaction.Id,
                new { from = from.AccountNumber, to = to.AccountNumber, request.Amount, flags = transaction.FlagReasons, checkedBy = verdict.Source });
        }

        db.Transactions.Add(transaction);

        // Step 9: commit, so everything above is saved together, or nothing is.
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (Idempotency.IsDuplicateKey(ex))
        {
            // Two retries raced each other and the other one committed first. Undo ours, return theirs.
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await Idempotency.FindExistingAsync(db, userId, key, hash, ct);
            return new MoneyResult(winner!.ToResponse(), Replayed: true);
        }

        return new MoneyResult(transaction.ToResponse(from, to), Replayed: false);
    }

    /// <summary>A transfer can be seen by the person who sent it or the owner of the receiving account.</summary>
    public async Task<TransactionResponse> GetAsync(Guid userId, Guid transactionId, CancellationToken ct)
    {
        var t = await db.Transactions.AsNoTracking()
            .Include(x => x.FromAccount).Include(x => x.ToAccount)
            .SingleOrDefaultAsync(x => x.Id == transactionId, ct);
        if (t is null || (t.CreatedById != userId && t.ToAccount!.OwnerId != userId && t.FromAccount?.OwnerId != userId))
            throw AppException.NotFound("Transfer not found.");
        return t.ToResponse();
    }

    /// <summary>Adds money to an account and writes the matching ledger entry. The account must already be locked.</summary>
    internal void Credit(Account to, Transaction transaction, string description, DateTimeOffset now)
    {
        to.Balance += transaction.Amount;
        db.LedgerEntries.Add(new LedgerEntry
        {
            AccountId = to.Id,
            TransactionId = transaction.Id,
            Amount = transaction.Amount,
            BalanceAfter = to.Balance,
            Description = description,
            CreatedAt = now,
        });
    }
}
