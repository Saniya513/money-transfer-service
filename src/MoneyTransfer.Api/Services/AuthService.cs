using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Api.Services;

public class AuthService(
    AppDbContext db,
    IPasswordHasher<User> hasher,
    AuditLogger audit,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider clock)
{
    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var email = NormalizeEmail(request.Email);
        var name = request.FullName?.Trim() ?? "";
        if (name.Length is 0 or > 100)
            throw AppException.BadRequest("Full name is required (up to 100 characters).");
        ValidatePassword(request.Password);

        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw AppException.Conflict("An account with this email already exists.");

        var user = new User { Email = email, FullName = name, Role = UserRole.Customer, CreatedAt = clock.GetUtcNow() };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        audit.Add(AuditActions.Registered, nameof(User), user.Id, actorId: user.Id, actorEmail: email);
        await db.SaveChangesAsync(ct);

        return CreateToken(user);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var email = (request.Email ?? "").Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);

        // Same message whether the email or the password is wrong, so nobody can find out which emails exist.
        var result = user is null
            ? HashDummy(request.Password)
            : hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password ?? "");

        if (user is null || result == PasswordVerificationResult.Failed)
        {
            audit.Add(AuditActions.LoginFailed, nameof(User), user?.Id, actorId: user?.Id, actorEmail: email);
            await db.SaveChangesAsync(ct);
            throw AppException.Unauthorized("Email or password is incorrect.");
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, request.Password!);

        audit.Add(AuditActions.LoginSucceeded, nameof(User), user.Id, actorId: user.Id, actorEmail: user.Email);
        await db.SaveChangesAsync(ct);
        return CreateToken(user);
    }

    public async Task<UserResponse> GetAsync(Guid userId, CancellationToken ct) =>
        (await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct))?.ToResponse()
        ?? throw AppException.Unauthorized("User no longer exists.");

    /// <summary>Creates a user directly. Used by the demo seeder and tests to make admins, who can't sign up.</summary>
    public async Task<User> CreateUserAsync(string email, string password, string fullName, UserRole role, CancellationToken ct)
    {
        var user = new User { Email = NormalizeEmail(email), FullName = fullName, Role = role, CreatedAt = clock.GetUtcNow() };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return user;
    }

    private AuthResponse CreateToken(User user)
    {
        var o = jwtOptions.Value;
        var expires = clock.GetUtcNow().AddMinutes(o.LifetimeMinutes);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim("name", user.FullName),
                new Claim("role", user.Role.ToString()),
            ]),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.SigningKey)), SecurityAlgorithms.HmacSha256),
        });
        return new AuthResponse(token, expires, user.ToResponse());
    }

    private PasswordVerificationResult HashDummy(string? password)
    {
        // Spend the same time as a real check, so response time doesn't reveal whether the email exists.
        hasher.HashPassword(new User { Email = "", FullName = "" }, password ?? "");
        return PasswordVerificationResult.Failed;
    }

    private static string NormalizeEmail(string? email)
    {
        var value = (email ?? "").Trim().ToLowerInvariant();
        if (value.Length > 254 || !MailAddress.TryCreate(value, out var parsed) || parsed.Address != value)
            throw AppException.BadRequest("Enter a valid email address.");
        return value;
    }

    /// <summary>
    /// Rules for new passwords. Existing passwords are only checked against their hash at sign-in,
    /// so tightening these rules never locks anyone out.
    /// </summary>
    public static IReadOnlyList<string> PasswordProblems(string? password)
    {
        password ??= "";
        var problems = new List<string>();
        if (password.Length < 8) problems.Add("at least 8 characters");
        if (password.Length > 128) problems.Add("at most 128 characters");
        if (!password.Any(char.IsUpper)) problems.Add("a capital letter");
        if (!password.Any(char.IsLower)) problems.Add("a lowercase letter");
        if (password.Count(char.IsDigit) < 2) problems.Add("at least 2 numbers");
        if (!password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c))) problems.Add("a special character, like ! or #");
        return problems;
    }

    private static void ValidatePassword(string? password)
    {
        var problems = PasswordProblems(password);
        if (problems.Count > 0)
            throw AppException.BadRequest($"Password needs {string.Join(", ", problems)}.");
    }
}
