using MoneyTransfer.Api.Infrastructure;
using MoneyTransfer.Api.Services;

namespace MoneyTransfer.Tests.Unit;

public class MoneyTests
{
    [Theory]
    [InlineData("0.01")]
    [InlineData("10")]
    [InlineData("999.99")]
    [InlineData("1000")]
    public void Valid_amounts_pass(string amount) => Money.Validate(decimal.Parse(amount), 1000m);

    [Theory]
    [InlineData("0", "more than zero")]
    [InlineData("-5", "more than zero")]
    [InlineData("10.001", "two decimal places")]
    [InlineData("1000.01", "can't be more than")]
    public void Invalid_amounts_are_refused(string amount, string message)
    {
        var ex = Assert.Throws<AppException>(() => Money.Validate(decimal.Parse(amount), 1000m));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains(message, ex.Detail);
    }

    [Fact]
    public void Decimal_keeps_cents_exact_where_double_drifts()
    {
        // The reason money is decimal: ten 10-cent payments must add up to exactly one dollar.
        decimal d = 0; double f = 0;
        for (var i = 0; i < 10; i++) { d += 0.10m; f += 0.10; }
        Assert.Equal(1.00m, d);
        Assert.NotEqual(1.00, f);
    }

    [Fact]
    public void Request_hash_is_stable_and_sensitive_to_details()
    {
        var a = Idempotency.Hash("transfer", Guid.Empty, "4000000001", 10m, null);
        Assert.Equal(a, Idempotency.Hash("transfer", Guid.Empty, "4000000001", 10.00m, null));
        Assert.NotEqual(a, Idempotency.Hash("transfer", Guid.Empty, "4000000001", 10.01m, null));
        Assert.Equal(64, a.Length);
    }
}
