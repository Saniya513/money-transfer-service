using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Api.Services;

/// <summary>Rules every amount of money must follow.</summary>
public static class Money
{
    public const string Currency = "CAD";

    /// <summary>Checks an amount is positive, has at most two decimal places (whole cents) and is under the limit.</summary>
    public static void Validate(decimal amount, decimal max)
    {
        if (amount <= 0)
            throw AppException.BadRequest("Amount must be more than zero.");
        if (decimal.Round(amount, 2) != amount)
            throw AppException.BadRequest("Amount can have at most two decimal places.");
        if (amount > max)
            throw AppException.BadRequest($"Amount can't be more than {Format(max)}.");
    }

    public static string Format(decimal amount) => "$" + amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
}
