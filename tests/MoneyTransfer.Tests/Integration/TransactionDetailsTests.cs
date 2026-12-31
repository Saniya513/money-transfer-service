using System.Net;
using System.Net.Http.Json;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

public class TransactionDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static string Url(Guid account, Guid transaction) => $"/api/accounts/{account}/transactions/{transaction}";

    [Fact]
    public async Task Sender_and_receiver_each_see_their_own_side()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 500);
        var to = await bob.OpenAccountAsync();
        var t = await (await alice.TransferAsync(from.Id, to.AccountNumber, 120m, description: "Rent share")).ReadTransactionAsync();

        var sent = (await alice.GetFromJsonAsync<AccountTransactionDetails>(Url(from.Id, t.Id), TestApi.Json))!;
        Assert.False(sent.Incoming);
        Assert.Equal((120m, "Rent share", to.AccountNumber), (sent.Amount, sent.Description, sent.ToAccountNumber));
        Assert.Equal(380m, Assert.Single(sent.Entries).BalanceAfter);

        var received = (await bob.GetFromJsonAsync<AccountTransactionDetails>(Url(to.Id, t.Id), TestApi.Json))!;
        Assert.True(received.Incoming);
        Assert.Equal(120m, Assert.Single(received.Entries).BalanceAfter);
    }

    [Fact]
    public async Task Nobody_else_can_open_it()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var carol = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var to = await bob.OpenAccountAsync();
        var carolAccount = await carol.OpenAccountAsync();
        var t = await (await alice.TransferAsync(from.Id, to.AccountNumber, 10m)).ReadTransactionAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await carol.GetAsync(Url(from.Id, t.Id))).StatusCode);       // not her account
        Assert.Equal(HttpStatusCode.NotFound, (await carol.GetAsync(Url(carolAccount.Id, t.Id))).StatusCode); // not on her account
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(Url(from.Id, t.Id))).StatusCode);         // Alice's account
    }

    [Fact]
    public async Task Held_then_refunded_shows_both_steps_to_the_sender_with_plain_reasons()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 5_000);
        var to = await bob.OpenAccountAsync();
        var held = await (await alice.TransferAsync(from.Id, to.AccountNumber, 3_000m)).ReadTransactionAsync();
        Assert.Equal(TransactionStatus.OnHold, held.Status);

        // The receiver has nothing on their ledger yet, so there is nothing to open.
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(Url(to.Id, held.Id))).StatusCode);

        var admin = await factory.CreateAdminAsync();
        (await admin.PostAsJsonAsync($"/api/admin/transfers/{held.Id}/reject", new RejectRequest("Please call us to confirm"))).EnsureSuccessStatusCode();

        var details = (await alice.GetFromJsonAsync<AccountTransactionDetails>(Url(from.Id, held.Id), TestApi.Json))!;
        Assert.Equal(TransactionStatus.Reversed, details.Status);
        Assert.Equal("Please call us to confirm", details.StatusReason);
        Assert.NotNull(details.ReviewedAt);
        Assert.Equal([2_000m, 5_000m], details.Entries.Select(e => e.BalanceAfter));
        var reason = Assert.Single(details.Reasons);
        Assert.DoesNotContain("$", reason.Message);
    }

    [Fact]
    public async Task Receiver_of_a_released_transfer_sees_no_fraud_reasons()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 5_000);
        var to = await bob.OpenAccountAsync();
        var held = await (await alice.TransferAsync(from.Id, to.AccountNumber, 3_000m)).ReadTransactionAsync();
        var admin = await factory.CreateAdminAsync();
        (await admin.PostAsync($"/api/admin/transfers/{held.Id}/approve", null)).EnsureSuccessStatusCode();

        var received = (await bob.GetFromJsonAsync<AccountTransactionDetails>(Url(to.Id, held.Id), TestApi.Json))!;
        Assert.True(received.Incoming);
        Assert.Equal(TransactionStatus.Completed, received.Status);
        Assert.Empty(received.Reasons);
        Assert.Null(received.StatusReason);
        Assert.Equal(3_000m, Assert.Single(received.Entries).BalanceAfter);
    }
}
