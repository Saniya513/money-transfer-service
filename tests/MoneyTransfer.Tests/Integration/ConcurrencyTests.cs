using System.Net;
using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

/// <summary>
/// The tests that prove the money is safe when many requests arrive at the same moment.
/// Each one fires requests in parallel and then checks the totals. Fraud rules are relaxed here,
/// so only the locking is being measured.
/// </summary>
public class ConcurrencyTests(RelaxedFraudApiFactory factory) : IClassFixture<RelaxedFraudApiFactory>
{
    [Fact]
    public async Task Fifty_transfers_at_once_never_overspend()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 500);
        var to = await bob.OpenAccountAsync();

        // 50 transfers of $20 from an account holding $500: only 25 can fit.
        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => alice.TransferAsync(from.Id, to.AccountNumber, 20m)));

        Assert.Equal(25, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(25, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(0m, (await alice.GetAccountAsync(from.Id)).Balance);
        Assert.Equal(500m, (await bob.GetAccountAsync(to.Id)).Balance);
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }

    [Fact]
    public async Task Transfers_in_both_directions_at_once_dont_deadlock_and_keep_the_total()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var a = await alice.OpenAccountAsync(deposit: 1_000);
        var b = await bob.OpenAccountAsync(deposit: 1_000);

        // 100 transfers at once, half A to B and half B to A. Without a fixed lock order these deadlock.
        var tasks = Enumerable.Range(0, 100).Select(i => i % 2 == 0
            ? alice.TransferAsync(a.Id, b.AccountNumber, 7m)
            : bob.TransferAsync(b.Id, a.AccountNumber, 3m));
        var responses = await Task.WhenAll(tasks);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var balanceA = (await alice.GetAccountAsync(a.Id)).Balance;
        var balanceB = (await bob.GetAccountAsync(b.Id)).Balance;
        Assert.Equal(1_000m - 50 * 7m + 50 * 3m, balanceA);
        Assert.Equal(2_000m, balanceA + balanceB); // no money created or lost
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }

    [Fact]
    public async Task Same_key_sent_ten_times_at_once_creates_exactly_one_transfer()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var to = await bob.OpenAccountAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => alice.TransferAsync(from.Id, to.AccountNumber, 40m, key: "double-click")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var ids = await Task.WhenAll(responses.Select(r => r.ReadTransactionAsync()));
        Assert.Single(ids.Select(t => t.Id).Distinct());
        Assert.Equal(9, responses.Count(r => r.Headers.Contains("Idempotent-Replayed")));
        Assert.Equal(60m, (await alice.GetAccountAsync(from.Id)).Balance);
        Assert.Equal(1, await factory.WithDbAsync(db => db.Transactions.CountAsync(t => t.FromAccountId == from.Id)));
    }

    [Fact]
    public async Task Deposits_and_transfers_mixed_together_keep_ledger_and_balance_equal()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var a = await alice.OpenAccountAsync(deposit: 200);
        var b = await bob.OpenAccountAsync(deposit: 200);

        var tasks = Enumerable.Range(0, 60).Select(i => (i % 3) switch
        {
            0 => alice.DepositAsync(a.Id, 10m),
            1 => alice.TransferAsync(a.Id, b.AccountNumber, 15m),
            _ => bob.TransferAsync(b.Id, a.AccountNumber, 5m),
        });
        var responses = await Task.WhenAll(tasks);

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.UnprocessableEntity));
        var total = (await alice.GetAccountAsync(a.Id)).Balance + (await bob.GetAccountAsync(b.Id)).Balance;
        Assert.Equal(400m + 20 * 10m, total); // only deposits add money
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }

    [Fact]
    public async Task Approve_and_reject_racing_on_one_hold_only_one_wins()
    {
        // Big first payment rule is relaxed in this factory, so hold with the large-amount rule instead.
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 10_000);
        var to = await bob.OpenAccountAsync();
        var held = await (await alice.TransferAsync(from.Id, to.AccountNumber, 10_000m)).ReadTransactionAsync();
        Assert.Equal(TransactionStatus.OnHold, held.Status);

        var admin1 = await factory.CreateAdminAsync();
        var admin2 = await factory.CreateAdminAsync();
        var results = await Task.WhenAll(
            admin1.PostAsync($"/api/admin/transfers/{held.Id}/approve", null),
            admin2.SendJsonAsync(HttpMethod.Post, $"/api/admin/transfers/{held.Id}/reject", new { reason = "Suspicious" }, null));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var total = (await alice.GetAccountAsync(from.Id)).Balance + (await bob.GetAccountAsync(to.Id)).Balance;
        Assert.Equal(10_000m, total);
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }
}
