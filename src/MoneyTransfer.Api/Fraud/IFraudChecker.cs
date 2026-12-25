using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Fraud;

/// <summary>
/// The only way the transfer code asks "is this transfer suspicious?". Today the answer comes from
/// the built-in C# rules. Later the Java Fraud Alert Service can answer through the same interface,
/// and the transfer code doesn't change.
/// </summary>
public interface IFraudChecker
{
    Task<FraudVerdict> CheckAsync(FraudCheckRequest request, CancellationToken ct = default);

    /// <summary>Tells the checker how a held transfer ended. Best effort: failures are ignored.</summary>
    Task ReportOutcomeAsync(Guid transferId, TransactionStatus status, DateTimeOffset decidedAt, CancellationToken ct = default);
}
