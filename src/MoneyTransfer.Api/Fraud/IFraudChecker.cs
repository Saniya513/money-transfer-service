using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Fraud;

/// <summary>
/// Answered by the built-in rules, or by the Java fraud service when FraudService:BaseUrl is set.
/// </summary>
public interface IFraudChecker
{
    Task<FraudVerdict> CheckAsync(FraudCheckRequest request, CancellationToken ct = default);

    /// <summary>Tells the checker how a held transfer ended. Best effort: failures are ignored.</summary>
    Task ReportOutcomeAsync(Guid transferId, TransactionStatus status, DateTimeOffset decidedAt, CancellationToken ct = default);
}
