using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyTransfer.Api.Data;
using Npgsql;

namespace MoneyTransfer.Tests.Infrastructure;

/// <summary>
/// Starts the real API in memory against a real PostgreSQL database. Each factory gets its own
/// empty database, which is dropped at the end. Row locks only behave truly on the real database,
/// which is why these tests don't use an in-memory fake.
///
/// Set MTS_TEST_DB to point at another server, e.g. "Host=localhost;Username=postgres;Password=postgres".
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _databaseName = $"mts_test_{Guid.NewGuid():N}";

    public static string ServerConnectionString =>
        Environment.GetEnvironmentVariable("MTS_TEST_DB") ?? "Host=localhost;Username=postgres;Password=postgres";

    public string ConnectionString => new NpgsqlConnectionStringBuilder(ServerConnectionString)
    {
        Database = _databaseName,
        MaxPoolSize = 40,
    }.ConnectionString;

    /// <summary>Extra settings for a test class, e.g. different fraud limits.</summary>
    protected virtual IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Jwt:SigningKey", "test-signing-key-that-is-long-enough-1234567890");
        builder.UseSetting("RateLimiting:AuthPermitsPerMinute", "100000");
        builder.UseSetting("Demo:Seed", "false");
        // Most tests use accounts straight away; AccountApprovalTests turns the approval step back on.
        builder.UseSetting("Limits:AccountChangesNeedApproval", "false");
        foreach (var (key, value) in ExtraSettings) builder.UseSetting(key, value);
    }

    public ValueTask InitializeAsync()
    {
        _ = Server; // starts the app, which creates the database and runs migrations
        return ValueTask.CompletedTask;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(ServerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Runs code with a fresh DbContext, for checking what's really in the database.</summary>
    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>
    /// The core money invariant: for every account, the balance equals the sum of its ledger
    /// entries, and no balance is negative. Returns the accounts that break it (should be none).
    /// </summary>
    public Task<List<string>> FindLedgerMismatchesAsync() => WithDbAsync(db => db.Database.SqlQueryRaw<string>("""
        SELECT a.account_number AS "Value"
        FROM accounts a
        LEFT JOIN ledger_entries l ON l.account_id = a.id
        GROUP BY a.id, a.account_number, a.balance
        HAVING a.balance <> COALESCE(SUM(l.amount), 0) OR a.balance < 0
        """).ToListAsync());
}

/// <summary>Fraud rules turned way up, so concurrency tests measure locking only, not holds.</summary>
public class RelaxedFraudApiFactory : ApiFactory
{
    protected override IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>
    {
        ["Fraud:RapidFireMaxTransfers"] = "100000",
        ["Fraud:DailyLimit"] = "100000000",
        ["Fraud:BigFirstPaymentThreshold"] = "100000",
    };
}

/// <summary>The normal setting: new accounts wait for an admin to approve them.</summary>
public class ApprovalApiFactory : ApiFactory
{
    protected override IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>
    {
        ["Limits:AccountChangesNeedApproval"] = "true",
    };
}
