using MoneyTransfer.Api.Fraud;
using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Tests.Unit;

public class FraudRuleTests
{
    private static readonly FraudOptions Options = new();
    private static readonly FraudHistory Quiet = new(TransfersInWindow: 0, HasPaidReceiverBefore: true, SentToday: 0);

    private static FraudCheckRequest Transfer(decimal amount) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), amount, "CAD", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(-1));

    [Theory]
    [InlineData("9999.99", false)]
    [InlineData("10000", true)]
    public void Large_amount_holds_at_threshold(string amount, bool fires)
    {
        var hit = new LargeAmountRule(Options).Evaluate(Transfer(decimal.Parse(amount)), Quiet);
        Assert.Equal(fires, hit is not null);
        if (fires) Assert.Equal((FraudDecision.Hold, "LARGE_AMOUNT"), (hit!.Decision, hit.Reason.Code));
    }

    [Theory]
    [InlineData(4, false)] // this would be the 5th: allowed
    [InlineData(5, true)]  // this would be the 6th: more than 5, held
    public void Rapid_fire_holds_after_five_in_window(int earlier, bool fires)
    {
        var hit = new RapidFireRule(Options).Evaluate(Transfer(10), Quiet with { TransfersInWindow = earlier });
        Assert.Equal(fires, hit is not null);
    }

    [Theory]
    [InlineData(false, "3000", true)]
    [InlineData(false, "2999.99", false)]
    [InlineData(true, "5000", false)]
    public void Big_first_payment_holds_only_for_new_receivers(bool paidBefore, string amount, bool fires)
    {
        var hit = new BigFirstPaymentRule(Options).Evaluate(Transfer(decimal.Parse(amount)), Quiet with { HasPaidReceiverBefore = paidBefore });
        Assert.Equal(fires, hit is not null);
    }

    [Theory]
    [InlineData("20000", "5000", false)] // exactly at the limit is allowed
    [InlineData("20000", "5000.01", true)]
    public void Daily_limit_rejects_over_the_limit(string sentToday, string amount, bool fires)
    {
        var hit = new DailyLimitRule(Options).Evaluate(Transfer(decimal.Parse(amount)), Quiet with { SentToday = decimal.Parse(sentToday) });
        Assert.Equal(fires, hit is not null);
        if (fires) Assert.Equal(FraudDecision.Reject, hit!.Decision);
    }

    [Fact]
    public void Strictest_decision_wins_and_all_reasons_are_kept()
    {
        var rules = RuleBasedFraudChecker.CreateRules(Options);
        // 12,000 is large (hold) and goes over the daily limit (reject).
        var verdict = RuleBasedFraudChecker.Evaluate(Transfer(12_000), Quiet with { SentToday = 20_000 }, rules);
        Assert.Equal(FraudDecision.Reject, verdict.Decision);
        Assert.Equal(["LARGE_AMOUNT", "DAILY_LIMIT"], verdict.Reasons.Select(r => r.Code));
    }

    [Fact]
    public void Ordinary_transfer_is_allowed()
    {
        var verdict = RuleBasedFraudChecker.Evaluate(Transfer(50), Quiet, RuleBasedFraudChecker.CreateRules(Options));
        Assert.Equal(FraudDecision.Allow, verdict.Decision);
        Assert.Empty(verdict.Reasons);
    }
}
