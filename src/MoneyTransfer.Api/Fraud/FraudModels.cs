using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Fraud;

public enum FraudDecision { Allow, Hold, Reject }

/// <summary>
/// What a fraud checker is told about a transfer. The field names match the JSON the Java
/// Fraud Alert Service expects, so the same object can be sent over HTTP.
/// </summary>
public record FraudCheckRequest(
    Guid TransferId,
    Guid FromAccountId,
    Guid ToAccountId,
    Guid SenderUserId,
    decimal Amount,
    string Currency,
    DateTimeOffset RequestedAt,
    DateTimeOffset FromAccountOpenedAt);

public record FraudVerdict(FraudDecision Decision, IReadOnlyList<FlagReason> Reasons, string Source)
{
    public static FraudVerdict Allow(string source) => new(FraudDecision.Allow, [], source);
}

/// <summary>Facts about the sending account's recent activity, looked up once and shared by all rules.</summary>
public record FraudHistory(int TransfersInWindow, bool HasPaidReceiverBefore, decimal SentToday);
