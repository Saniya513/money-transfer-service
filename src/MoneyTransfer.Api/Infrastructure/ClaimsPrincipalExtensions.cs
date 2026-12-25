using System.Security.Claims;

namespace MoneyTransfer.Api.Infrastructure;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The logged-in user's id, read from the "sub" claim in their JWT.</summary>
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return Guid.TryParse(value, out var id) ? id : throw AppException.Unauthorized("Missing user id in token.");
    }

    public static string? GetEmail(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");
}
