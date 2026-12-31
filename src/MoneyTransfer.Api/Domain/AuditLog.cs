namespace MoneyTransfer.Api.Domain;

/// <summary>
/// Who did what, and when. Rows are written in the same database transaction as the change
/// they describe, so there is never a change without its audit row (or the other way round).
/// </summary>
public class AuditLog
{
    public long Id { get; set; }

    /// <summary>Empty for actions by someone not logged in, such as a failed login.</summary>
    public Guid? ActorId { get; set; }

    public string? ActorEmail { get; set; }

    public required string Action { get; set; }

    public required string EntityType { get; set; }

    public string? EntityId { get; set; }

    public string? Details { get; set; }

    public string? IpAddress { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class AuditActions
{
    public const string Registered = "UserRegistered";
    public const string LoginSucceeded = "LoginSucceeded";
    public const string LoginFailed = "LoginFailed";
    public const string AccountOpened = "AccountOpened";
    public const string AccountClosed = "AccountClosed";
    public const string AccountCloseRequested = "AccountCloseRequested";
    public const string AccountCloseRejected = "AccountCloseRejected";
    public const string AccountApproved = "AccountApproved";
    public const string AccountDeclined = "AccountDeclined";
    public const string AccountFrozen = "AccountFrozen";
    public const string AccountUnfrozen = "AccountUnfrozen";
    public const string Deposit = "Deposit";
    public const string TransferCompleted = "TransferCompleted";
    public const string TransferHeld = "TransferHeld";
    public const string TransferRejected = "TransferRejected";
    public const string TransferApproved = "TransferApproved";
    public const string TransferReversed = "TransferReversed";
}
