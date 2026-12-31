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
    /// The admin's remark on their last decision, shown to the owner: why a new account was declined,
    /// or why a request to close it was refused.
    /// </summary>
    public string? ReviewNote { get; set; }

    /// <summary>When the admin made the decision that <see cref="ReviewNote"/> explains.</summary>
    public DateTimeOffset? ReviewedAt { get; set; }

    /// <summary>
    /// The Idempotency-Key sent when the account was opened. Unique per owner, so a double click
    /// or a retry opens one account, not two.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Why an account that isn't active can't move money, in words for its owner.</summary>
    public static string WhyNotUsable(AccountStatus status) => status switch
    {
        AccountStatus.Pending => "This account is waiting for approval. You can use it once our team approves it.",
        AccountStatus.Frozen => "This account is frozen. Contact support.",
        AccountStatus.Declined => "This account wasn't approved.",
        AccountStatus.Closing => "This account is waiting to be closed, so it can't send or receive money.",
        _ => "This account is closed.",
    };
}
