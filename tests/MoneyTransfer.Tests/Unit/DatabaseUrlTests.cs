using MoneyTransfer.Api.Infrastructure;
using Npgsql;

namespace MoneyTransfer.Tests.Unit;

public class DatabaseUrlTests
{
    [Fact]
    public void Converts_a_hosting_style_url()
    {
        var cs = new NpgsqlConnectionStringBuilder(DatabaseUrl.ToConnectionString("postgres://app:p%40ss@db.example.com:6543/money"));
        Assert.Equal(("db.example.com", 6543, "money", "app", "p@ss", SslMode.Require), (cs.Host, cs.Port, cs.Database, cs.Username, cs.Password, cs.SslMode));
    }

    [Fact]
    public void Empty_means_not_set() => Assert.Null(DatabaseUrl.ToConnectionString(""));
}
