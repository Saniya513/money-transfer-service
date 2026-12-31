using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Fraud;

/// <summary>
/// What a customer is told about a fraud check. The full reasons (with amounts, day counts and
/// limits) stay for the review team; customers get a plain sentence that doesn't show them where
/// the lines are, so the checks can't be worked around. The daily limit is the exception: it is a
/// published account limit, so the customer is told about it.
/// </summary>
public static class CustomerReasons
{
    private const string General = "We check some transfers before the money goes through.";

    private static readonly Dictionary<string, string> Messages = new()
    {
        ["LARGE_AMOUNT"] = "We check larger transfers before the money goes through.",
        ["NEW_ACCOUNT_BIG_SEND"] = "We check larger transfers from newly opened accounts.",
        ["BIG_FIRST_PAYMENT"] = "We check large first payments to someone new.",
        ["RAPID_FIRE"] = "We check when several transfers are sent close together.",
        ["JUST_UNDER_LIMIT"] = General,
        ["DAILY_LIMIT"] = "This transfer would go over your daily sending limit.",
    };

    public static string MessageFor(string code) => Messages.GetValueOrDefault(code, General);

    /// <summary>The same reasons with customer wording, one line per different message.</summary>
    public static List<FlagReason> For(IEnumerable<FlagReason> reasons) =>
        reasons.Select(r => new FlagReason(r.Code, MessageFor(r.Code)))
            .DistinctBy(r => r.Message)
            .ToList();

    public static TransactionResponse ForCustomer(this TransactionResponse t) =>
        t with { FlagReasons = For(t.FlagReasons) };
}
