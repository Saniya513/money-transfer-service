using System.Text.Json;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Api.Services;

/// <summary>
/// Adds audit rows to the current unit of work. It does not save on its own: the row is saved by
/// the same SaveChanges and database transaction as the change it describes.
/// </summary>
public class AuditLogger(AppDbContext db, IHttpContextAccessor http, TimeProvider clock)
{
    public void Add(string action, string entityType, object? entityId, object? details = null, Guid? actorId = null, string? actorEmail = null)
    {
        var user = http.HttpContext?.User;
        if (actorId is null && user?.Identity?.IsAuthenticated == true)
        {
            actorId = user.GetUserId();
            actorEmail ??= user.GetEmail();
        }
        // No logged-in user and no HTTP request at all means the app itself did it (e.g. the demo seeder).
        if (actorId is null && actorEmail is null && http.HttpContext is null)
            actorEmail = "system";

        db.AuditLogs.Add(new AuditLog
        {
            ActorId = actorId,
            ActorEmail = actorEmail,
            Action = action,
            EntityType = entityType,
            EntityId = entityId?.ToString(),
            Details = details is null ? null : JsonSerializer.Serialize(details, JsonSerializerOptions.Web),
            IpAddress = ClientIp(),
            CreatedAt = clock.GetUtcNow(),
        });
    }

    /// <summary>IPv4 callers can show up as "::ffff:1.2.3.4" on a dual-stack server; store them as "1.2.3.4".</summary>
    private string? ClientIp()
    {
        var ip = http.HttpContext?.Connection.RemoteIpAddress;
        if (ip is null) return null;
        return (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
    }
}
