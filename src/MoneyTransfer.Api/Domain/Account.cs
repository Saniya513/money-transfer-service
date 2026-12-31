namespace MoneyTransfer.Api.Domain;

public class Account
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The 10-digit number people share to receive money. The Id stays internal.</summary>
    public required string AccountNumber { get; set; }

    public Guid OwnerId { get; set; }
    public User? Owner { get; set; }

    public AccountType Type { get; set; }

    public string Currency { get; set; } = "CAD";

    /// <summary>
    /// A fast copy of the sum of this account's ledger entries.
    /// The database has a check constraint so this can never go below zero.
    /// </summary>
    public decimal Balance { get; set; }

    public AccountStatus Status { get; set; } = AccountStatus.Active;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>
    /// The Idempotency-Key sent when the account was opened. Unique per owner, so a double click
    /// or a retry opens one account, not two.
    /// </summary>
    public string? IdempotencyKey { get; set; }
}
