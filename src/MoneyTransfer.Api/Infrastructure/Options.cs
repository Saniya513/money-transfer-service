namespace MoneyTransfer.Api.Infrastructure;

public class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "money-transfer-service";
    public string Audience { get; set; } = "money-transfer-web";
    /// <summary>At least 32 characters. Comes from configuration or an environment variable, never from the code.</summary>
    public string SigningKey { get; set; } = "";
    public int LifetimeMinutes { get; set; } = 60;
}

public class LimitsOptions
{
    public const string Section = "Limits";
    /// <summary>Largest single transfer allowed at all. Anything above is refused before any checks.</summary>
    public decimal MaxTransferAmount { get; set; } = 50_000m;
    /// <summary>Largest single pretend deposit, so the demo stays realistic.</summary>
    public decimal MaxDepositAmount { get; set; } = 10_000m;
    /// <summary>New accounts, and requests to close one, wait for an admin to approve them.</summary>
    public bool AccountChangesNeedApproval { get; set; } = true;
}

public class FraudOptions
{
    public const string Section = "Fraud";
    public decimal LargeAmountThreshold { get; set; } = 10_000m;
    public int RapidFireMaxTransfers { get; set; } = 5;
    public int RapidFireWindowMinutes { get; set; } = 10;
    public decimal BigFirstPaymentThreshold { get; set; } = 3_000m;
    public decimal DailyLimit { get; set; } = 25_000m;
}

public class FraudServiceOptions
{
    public const string Section = "FraudService";
    /// <summary>Base URL of the Java Fraud Alert Service. Empty means use only the built-in C# rules.</summary>
    public string? BaseUrl { get; set; }
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 2;
}
