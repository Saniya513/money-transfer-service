namespace MoneyTransfer.Api.Domain;

public class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Always stored in lower case so "Alice@Example.com" and "alice@example.com" are the same login.</summary>
    public required string Email { get; set; }

    public required string FullName { get; set; }

    /// <summary>A salted hash made by ASP.NET Core's PasswordHasher. The real password is never stored.</summary>
    public string PasswordHash { get; set; } = "";

    public UserRole Role { get; set; } = UserRole.Customer;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<Account> Accounts { get; set; } = [];
}
