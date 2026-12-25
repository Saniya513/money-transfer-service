using Npgsql;

namespace MoneyTransfer.Api.Infrastructure;

public static class DatabaseUrl
{
    /// <summary>Turns postgres://user:pass@host:port/db into an Npgsql connection string. Returns null when empty.</summary>
    public static string? ToConnectionString(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var uri = new Uri(url);
        var userInfo = uri.UserInfo.Split(':', 2);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
            SslMode = uri.Host is "localhost" or "127.0.0.1" ? SslMode.Prefer : SslMode.Require,
        }.ConnectionString;
    }
}
