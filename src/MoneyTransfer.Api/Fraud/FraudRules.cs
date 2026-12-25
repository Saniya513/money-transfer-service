using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;
using MoneyTransfer.Api.Services;

namespace MoneyTransfer.Api.Fraud;

/// <summary>
/// One fraud rule. Rules are pure functions (no database, no clock), which makes each one
/// easy to unit test and easy to add without touching the others.
/// </summary>
public interface IFraudRule
{
    /// <returns>A hit with its decision, or null when the rule doesn't fire.</returns>
    RuleHit? Evaluate(FraudCheckRequest request, FraudHistory history);
}

/// <summary>A rule that fired: what it decided and why.</summary>
public record RuleHit(FraudDecision Decision, FlagReason Reason);

public class LargeAmountRule(FraudOptions options) : IFraudRule
{
    public RuleHit? Evaluate(FraudCheckRequest r, FraudHistory h) =>
        r.Amount >= options.LargeAmountThreshold
            ? new RuleHit(FraudDecision.Hold, new FlagReason("LARGE_AMOUNT", $"Transfers of {Money.Format(options.LargeAmountThreshold)} or more are reviewed."))
            : null;
}

public class RapidFireRule(FraudOptions options) : IFraudRule
{
    // The history counts earlier transfers, so this one would be number (count + 1).
    public RuleHit? Evaluate(FraudCheckRequest r, FraudHistory h) =>
        h.TransfersInWindow + 1 > options.RapidFireMaxTransfers
            ? new RuleHit(FraudDecision.Hold, new FlagReason("RAPID_FIRE", $"More than {options.RapidFireMaxTransfers} transfers in {options.RapidFireWindowMinutes} minutes."))
            : null;
}

public class BigFirstPaymentRule(FraudOptions options) : IFraudRule
{
    public RuleHit? Evaluate(FraudCheckRequest r, FraudHistory h) =>
        !h.HasPaidReceiverBefore && r.Amount >= options.BigFirstPaymentThreshold
            ? new RuleHit(FraudDecision.Hold, new FlagReason("BIG_FIRST_PAYMENT", $"First payment to this account is {Money.Format(options.BigFirstPaymentThreshold)} or more."))
            : null;
}

public class DailyLimitRule(FraudOptions options) : IFraudRule
{
    public RuleHit? Evaluate(FraudCheckRequest r, FraudHistory h) =>
        h.SentToday + r.Amount > options.DailyLimit
            ? new RuleHit(FraudDecision.Reject, new FlagReason("DAILY_LIMIT", $"This would take today's total over the {Money.Format(options.DailyLimit)} daily limit."))
            : null;
}
