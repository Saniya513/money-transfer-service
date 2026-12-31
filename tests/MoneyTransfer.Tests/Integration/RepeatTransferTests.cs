using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

/// <summary>The "you sent this a few minutes ago, send again?" check on the review step.</summary>
public class RepeatTransferTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static string Url(string to, decimal amount) =>
        $"/api/transfers/recent-repeat?toAccountNumber={to}&amount={amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    [Fact]
    public async Task Finds_the_same_amount_to_the_same_account_sent_minutes_ago()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 2000);
        var to = await bob.OpenAccountAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await alice.GetAsync(Url(to.AccountNumber, 500m))).StatusCode);

        var sent = await (await alice.TransferAsync(from.Id, to.AccountNumber, 500m, description: "Rent")).ReadTransactionAsync();

        var repeat = await alice.GetAsync(Url(to.AccountNumber, 500m));
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(sent.Id, (await repeat.Content.ReadFromJsonAsync<TransactionResponse>(TestApi.Json))!.Id);

        // A different amount, or the same payment from someone else, is not a repeat.
        Assert.Equal(HttpStatusCode.NoContent, (await alice.GetAsync(Url(to.AccountNumber, 500.01m))).StatusCode);
        var carol = await factory.RegisterCustomerAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await carol.GetAsync(Url(to.AccountNumber, 500m))).StatusCode);
    }

    [Fact]
    public async Task Ignores_transfers_older_than_ten_minutes_and_rejected_ones()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var to = await bob.OpenAccountAsync();

        var old = await (await alice.TransferAsync(from.Id, to.AccountNumber, 40m)).ReadTransactionAsync();
        await factory.WithDbAsync(db => db.Transactions.Where(t => t.Id == old.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-11))));
        Assert.Equal(HttpStatusCode.NoContent, (await alice.GetAsync(Url(to.AccountNumber, 40m))).StatusCode);

        // Not enough money: rejected, so nothing was sent and there is nothing to warn about.
        var rejected = await alice.TransferAsync(from.Id, to.AccountNumber, 90m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.GetAsync(Url(to.AccountNumber, 90m))).StatusCode);
    }

    [Fact]
    public async Task Sending_again_is_still_allowed()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var to = await bob.OpenAccountAsync();

        Assert.Equal(HttpStatusCode.Created, (await alice.TransferAsync(from.Id, to.AccountNumber, 30m)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await alice.TransferAsync(from.Id, to.AccountNumber, 30m)).StatusCode);
        Assert.Equal(40m, (await alice.GetAccountAsync(from.Id)).Balance);
    }
}
