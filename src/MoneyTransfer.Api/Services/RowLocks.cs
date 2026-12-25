using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Services;

/// <summary>
/// Row locks in PostgreSQL. Must be called inside a database transaction; the locks are released
/// when it commits or rolls back.
/// </summary>
public static class RowLocks
{
    /// <summary>
    /// Locks the accounts with SELECT ... FOR UPDATE. Any other request that wants to lock the same
    /// rows waits until we finish. Rows are always locked in id order, so two transfers between the
    /// same two accounts (A to B and B to A) can never each hold one lock and wait for the other,
    /// which would be a deadlock.
    /// </summary>
    public static async Task<Dictionary<Guid, Account>> LockAccountsAsync(AppDbContext db, Guid[] ids, CancellationToken ct)
    {
        var accounts = await db.Accounts
            .FromSql($"SELECT * FROM accounts WHERE id = ANY({ids}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct);
        return accounts.ToDictionary(a => a.Id);
    }

    /// <summary>Locks one transaction row, so two admins can't approve and reject the same hold at once.</summary>
    public static Task<Transaction?> LockTransactionAsync(AppDbContext db, Guid id, CancellationToken ct) =>
        db.Transactions
            .FromSql($"SELECT * FROM transactions WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
}
