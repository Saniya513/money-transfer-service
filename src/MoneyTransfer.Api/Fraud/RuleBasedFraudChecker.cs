using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Api.Fraud;

/// <summary>The built-in fraud checker: looks up the sender's recent activity, then runs every rule.</summary>
public class RuleBasedFraudChecker(AppDbContext db, IOptions<FraudOptions> options, TimeProvider clock) : IFraudChecker
{
    public const string SourceName = "local-rules";

    public static IReadOnlyList<IFraudRule> CreateRules(FraudOptions o) =>
        [new LargeAmountRule(o), new RapidFireRule(o), new BigFirstPaymentRule(o), new DailyLimitRule(o)];

    public async Task<FraudVerdict> CheckAsync(FraudCheckRequest request, CancellationToken ct = default)
    {
        var o = options.Value;
        var now = clock.GetUtcNow();
        var windowStart = now.AddMinutes(-o.RapidFireWindowMinutes);
        var dayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);

        // Only money that actually left the account counts: completed or on hold, not rejected or reversed.
        var outgoing = db.Transactions.Where(t =>
            t.FromAccountId == request.FromAccountId &&
            t.Kind == TransactionKind.Transfer &&
            (t.Status == TransactionStatus.Completed || t.Status == TransactionStatus.OnHold));

        var history = new FraudHistory(
            TransfersInWindow: await outgoing.CountAsync(t => t.CreatedAt >= windowStart, ct),
            HasPaidReceiverBefore: await outgoing.AnyAsync(t => t.ToAccountId == request.ToAccountId && t.Status == TransactionStatus.Completed, ct),
            SentToday: await outgoing.Where(t => t.CreatedAt >= dayStart).SumAsync(t => (decimal?)t.Amount, ct) ?? 0m);

        return Evaluate(request, history, CreateRules(o));
    }

    /// <summary>Runs every rule. The strictest decision wins: Reject beats Hold, Hold beats Allow.</summary>
    public static FraudVerdict Evaluate(FraudCheckRequest request, FraudHistory history, IEnumerable<IFraudRule> rules)
    {
        var hits = rules.Select(r => r.Evaluate(request, history)).OfType<RuleHit>().ToList();
        var decision = hits.Count == 0 ? FraudDecision.Allow : hits.Max(h => h.Decision);
        return new FraudVerdict(decision, hits.Select(h => h.Reason).ToList(), SourceName);
    }

    public Task ReportOutcomeAsync(Guid transferId, TransactionStatus status, DateTimeOffset decidedAt, CancellationToken ct = default) => Task.CompletedTask;
}
