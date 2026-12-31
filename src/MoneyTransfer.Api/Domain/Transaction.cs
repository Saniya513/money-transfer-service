namespace MoneyTransfer.Api.Domain;

/// <summary>
/// A deposit or a transfer (not a database transaction).
/// </summary>
public class Transaction
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public TransactionKind Kind { get; set; }

    /// <summary>Empty for deposits, because deposit money comes from outside the system.</summary>
    public Guid? FromAccountId { get; set; }
    public Account? FromAccount { get; set; }

    public Guid ToAccountId { get; set; }
    public Account? ToAccount { get; set; }

    public decimal Amount { get; set; }

    public string Currency { get; set; } = "CAD";

    public TransactionStatus Status { get; set; }

    public string? Description { get; set; }

    /// <summary>Why fraud rules held or rejected it. Stored as JSON, e.g. [{"code":"LARGE_AMOUNT","message":"..."}].</summary>
    public List<FlagReason> FlagReasons { get; set; } = [];

    /// <summary>Why it was rejected or reversed, in plain words for the customer.</summary>
    public string? StatusReason { get; set; }

    /// <summary>
    /// Which system made the fraud decision: "fraud-alert-service" (the Java service), "local-rules"
    /// (the built-in rules), or "local-rules-fallback" (built-in rules because the Java service didn't answer).
    /// </summary>
    public string? CheckedBy { get; set; }

    public Guid CreatedById { get; set; }

    /// <summary>
    /// The Idempotency-Key header the client sent. Unique per user, which is what stops a
    /// retried request from moving money twice.
    /// </summary>
    public required string IdempotencyKey { get; set; }

    /// <summary>A fingerprint of the request body, so the same key with different details is refused.</summary>
    public required string RequestHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Guid? ReviewedById { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

public record FlagReason(string Code, string Message);
