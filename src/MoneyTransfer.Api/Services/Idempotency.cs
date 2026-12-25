using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;
using Npgsql;

namespace MoneyTransfer.Api.Services;

/// <summary>
/// Helpers for "a retry never charges twice". Every request that moves money carries an
/// Idempotency-Key header. The key is saved on the transaction row, and a unique index on
/// (created_by_id, idempotency_key) means the database itself refuses a second row with the same key.
/// </summary>
public static class Idempotency
{
    public static void ValidateKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw AppException.BadRequest("The Idempotency-Key header is required. Send a new random value (such as a UUID) for each new payment, and the same value when retrying.");
        if (key.Length > 100)
            throw AppException.BadRequest("The Idempotency-Key header can be at most 100 characters.");
    }

    /// <summary>A SHA-256 fingerprint of the request, so we can tell "same request again" from "same key, different request".</summary>
    public static string Hash(params object?[] parts)
    {
        var text = string.Join('|', parts.Select(p => p switch
        {
            decimal d => d.ToString("F2", CultureInfo.InvariantCulture),
            null => "",
            _ => Convert.ToString(p, CultureInfo.InvariantCulture)
        }));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// Returns the earlier transaction for this key, or null if the key is new.
    /// Throws 409 if the key was already used for a different request.
    /// </summary>
    public static async Task<Transaction?> FindExistingAsync(AppDbContext db, Guid userId, string key, string requestHash, CancellationToken ct)
    {
        var existing = await db.Transactions.AsNoTracking()
            .Include(t => t.FromAccount).Include(t => t.ToAccount)
            .SingleOrDefaultAsync(t => t.CreatedById == userId && t.IdempotencyKey == key, ct);

        if (existing is not null && existing.RequestHash != requestHash)
            throw AppException.Conflict("This Idempotency-Key was already used for a different request. Use a new key for a new payment.");

        return existing;
    }

    /// <summary>True when SaveChanges failed because another request with the same key won the race.</summary>
    public static bool IsDuplicateKey(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg &&
        pg.ConstraintName == AppDbContext.IdempotencyIndex;
}
