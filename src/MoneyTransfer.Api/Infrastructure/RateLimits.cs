namespace MoneyTransfer.Api.Infrastructure;

public static class RateLimits
{
    /// <summary>Policy for login and register: a few tries per minute per IP address, to slow down password guessing.</summary>
    public const string Auth = "auth";
}
