using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Services;

namespace MoneyTransfer.Api.Data;

/// <summary>
/// Creates made-up demo users so the app can be tried right away. Runs only when Demo:Seed is true,
/// and only once (it does nothing if the users already exist). All names and amounts are fictional.
/// </summary>
public class DemoSeeder(AppDbContext db, AuthService auth, AccountService accounts, TransferService transfers, IConfiguration config, ILogger<DemoSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        var password = config["Demo:Password"];
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Demo:Seed is on but Demo:Password is empty; skipping demo data.");
            return;
        }
        if (await db.Users.AnyAsync(u => u.Email == "alice@example.com", ct)) return;

        await auth.CreateUserAsync("admin@example.com", password, "Riley Admin", UserRole.Admin, ct);
        var alice = await auth.CreateUserAsync("alice@example.com", password, "Alice Martin", UserRole.Customer, ct);
        var bob = await auth.CreateUserAsync("bob@example.com", password, "Bob Singh", UserRole.Customer, ct);

        var aliceChequing = (await accounts.OpenAsync(alice.Id, new OpenAccountRequest(AccountType.Chequing), "seed-account-1", ct, preApproved: true)).Account;
        var aliceSavings = (await accounts.OpenAsync(alice.Id, new OpenAccountRequest(AccountType.Savings), "seed-account-2", ct, preApproved: true)).Account;
        var bobChequing = (await accounts.OpenAsync(bob.Id, new OpenAccountRequest(AccountType.Chequing), "seed-account-3", ct, preApproved: true)).Account;

        await accounts.DepositAsync(alice.Id, aliceChequing.Id, new DepositRequest(8_500m, "Opening deposit"), "seed-1", ct);
        await accounts.DepositAsync(alice.Id, aliceSavings.Id, new DepositRequest(5_000m, "Opening deposit"), "seed-2", ct);
        await accounts.DepositAsync(bob.Id, bobChequing.Id, new DepositRequest(2_400m, "Opening deposit"), "seed-3", ct);

        await transfers.TransferAsync(alice.Id, new TransferRequest(aliceChequing.Id, bobChequing.AccountNumber, 120.50m, "Concert tickets"), "seed-4", ct);
        await transfers.TransferAsync(bob.Id, new TransferRequest(bobChequing.Id, aliceChequing.AccountNumber, 45m, "Lunch"), "seed-5", ct);
        // A big first payment from Alice's savings to Bob, so the admin review queue has something in it.
        await transfers.TransferAsync(alice.Id, new TransferRequest(aliceSavings.Id, bobChequing.AccountNumber, 3_200m, "Car repair"), "seed-6", ct);

        logger.LogInformation("Demo data created: admin@example.com, alice@example.com, bob@example.com.");
    }
}
