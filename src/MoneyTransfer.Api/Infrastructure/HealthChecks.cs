using Microsoft.Extensions.Diagnostics.HealthChecks;
using MoneyTransfer.Api.Data;

namespace MoneyTransfer.Api.Infrastructure;

/// <summary>/health answers "Healthy" only when the database can be reached. Hosting platforms use it to restart a broken app.</summary>
public class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Database unreachable");
}

public static class HealthCheckExtensions
{
    public static IHealthChecksBuilder AddDbContextCheck(this IHealthChecksBuilder builder) =>
        builder.AddCheck<DatabaseHealthCheck>("database");
}
