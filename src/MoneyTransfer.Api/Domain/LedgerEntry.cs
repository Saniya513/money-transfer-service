namespace MoneyTransfer.Api.Domain;

/// <summary>
/// One line in an account's history. Entries are only ever added, never changed or deleted.
/// A refund is a new entry, the same way a paper ledger works.
/// </summary>
public class LedgerEntry
{
    public long Id { get; set; }

    public Guid AccountId { get; set; }

    public Guid TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    /// <summary>Positive when money comes in, negative when it goes out.</summary>
    public decimal Amount { get; set; }

    /// <summary>The account balance right after this entry, so history can show a running balance.</summary>
    public decimal BalanceAfter { get; set; }

    public required string Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
