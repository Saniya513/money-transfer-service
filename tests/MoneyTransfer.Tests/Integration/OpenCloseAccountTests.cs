using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

public class OpenCloseAccountTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static async Task<List<AccountResponse>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<AccountResponse>>("/api/accounts", TestApi.Json))!;


    [Fact]
    public async Task Opening_twice_with_the_same_key_opens_one_account()
    {
        var client = await factory.RegisterCustomerAsync();
        var first = await client.OpenAccountRequestAsync(key: "open-1");
        var second = await client.OpenAccountRequestAsync(key: "open-1");

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal("true", second.Headers.GetValues("Idempotent-Replayed").Single());
        var a = await first.Content.ReadFromJsonAsync<AccountResponse>(TestApi.Json);
        var b = await second.Content.ReadFromJsonAsync<AccountResponse>(TestApi.Json);
        Assert.Equal(a!.Id, b!.Id);
        Assert.Single(await ListAsync(client));
    }

    [Fact]
    public async Task Ten_clicks_at_once_with_the_same_key_open_one_account()
    {
        var client = await factory.RegisterCustomerAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.OpenAccountRequestAsync(key: "double-click")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Single(await ListAsync(client));
        Assert.Equal(9, responses.Count(r => r.Headers.Contains("Idempotent-Replayed")));
    }

    [Fact]
    public async Task Different_keys_at_once_never_go_over_the_limit()
    {
        var client = await factory.RegisterCustomerAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => client.OpenAccountRequestAsync()));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(5, (await ListAsync(client)).Count);
    }

    [Fact]
    public async Task Opening_without_a_key_is_refused()
    {
        var client = await factory.RegisterCustomerAsync();
        var response = await client.PostAsJsonAsync("/api/accounts", new OpenAccountRequest(AccountType.Chequing), TestApi.Json);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await ListAsync(client));
    }

    [Fact]
    public async Task Same_key_for_a_different_account_type_is_refused()
    {
        var client = await factory.RegisterCustomerAsync();
        await client.OpenAccountRequestAsync(AccountType.Chequing, key: "k");
        Assert.Equal(HttpStatusCode.Conflict, (await client.OpenAccountRequestAsync(AccountType.Savings, key: "k")).StatusCode);
    }


    [Fact]
    public async Task Empty_account_can_be_closed_and_keeps_its_history()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var account = await alice.OpenAccountAsync(deposit: 40);
        var other = await bob.OpenAccountAsync();
        (await alice.TransferAsync(account.Id, other.AccountNumber, 40m)).EnsureSuccessStatusCode();

        var close = await alice.CloseAccountAsync(account.Id);
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        var closed = (await close.Content.ReadFromJsonAsync<AccountResponse>(TestApi.Json))!;
        Assert.Equal(AccountStatus.Closed, closed.Status);
        Assert.NotNull(closed.ClosedAt);

        var history = await alice.GetFromJsonAsync<PagedResponse<HistoryItem>>($"/api/accounts/{account.Id}/history", TestApi.Json);
        Assert.Equal(2, history!.TotalCount);

        var audited = await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(l => l.Action == AuditActions.AccountClosed && l.EntityId == account.Id.ToString()));
        Assert.True(audited);
    }

    [Fact]
    public async Task Account_with_money_cant_be_closed()
    {
        var client = await factory.RegisterCustomerAsync();
        var account = await client.OpenAccountAsync(deposit: 0.01m);
        var response = await client.CloseAccountAsync(account.Id);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("$0.01", await response.ReadDetailAsync());
        Assert.Equal(AccountStatus.Active, (await client.GetAccountAsync(account.Id)).Status);
    }

    [Fact]
    public async Task Account_with_a_transfer_on_hold_cant_be_closed()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 3_000);
        var to = await bob.OpenAccountAsync();
        var held = await (await alice.TransferAsync(from.Id, to.AccountNumber, 3_000m)).ReadTransactionAsync();
        Assert.Equal(TransactionStatus.OnHold, held.Status);

        // The sender's balance is now $0, but the money is still on its way: neither side can close.
        Assert.Equal(HttpStatusCode.Conflict, (await alice.CloseAccountAsync(from.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await bob.CloseAccountAsync(to.Id)).StatusCode);
    }

    [Fact]
    public async Task Closed_account_cant_send_receive_or_take_deposits()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var closed = await alice.OpenAccountAsync();
        var bobAccount = await bob.OpenAccountAsync(deposit: 100);
        (await alice.CloseAccountAsync(closed.Id)).EnsureSuccessStatusCode();

        var incoming = await bob.TransferAsync(bobAccount.Id, closed.AccountNumber, 5m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, incoming.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await alice.TransferAsync(closed.Id, bobAccount.AccountNumber, 5m)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.DepositAsync(closed.Id, 5m)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.CloseAccountAsync(closed.Id)).StatusCode);
        Assert.Equal(100m, (await bob.GetAccountAsync(bobAccount.Id)).Balance);
    }

    [Fact]
    public async Task Closed_accounts_dont_count_toward_the_limit()
    {
        var client = await factory.RegisterCustomerAsync();
        var accounts = new List<AccountResponse>();
        for (var i = 0; i < 5; i++) accounts.Add(await client.OpenAccountAsync());
        (await client.CloseAccountAsync(accounts[0].Id)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Created, (await client.OpenAccountRequestAsync()).StatusCode);
    }

    [Fact]
    public async Task Frozen_or_someone_elses_account_cant_be_closed()
    {
        var admin = await factory.CreateAdminAsync();
        var owner = await factory.RegisterCustomerAsync();
        var stranger = await factory.RegisterCustomerAsync();
        var account = await owner.OpenAccountAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.CloseAccountAsync(account.Id)).StatusCode);

        (await admin.PostAsync($"/api/admin/accounts/{account.Id}/freeze", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await owner.CloseAccountAsync(account.Id)).StatusCode);

        (await admin.PostAsync($"/api/admin/accounts/{account.Id}/unfreeze", null)).EnsureSuccessStatusCode();
        (await owner.CloseAccountAsync(account.Id)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/accounts/{account.Id}/freeze", null)).StatusCode);
    }

    [Fact]
    public async Task Deposit_racing_a_close_never_leaves_money_in_a_closed_account()
    {
        for (var round = 0; round < 5; round++)
        {
            var client = await factory.RegisterCustomerAsync();
            var account = await client.OpenAccountAsync();
            var results = await Task.WhenAll(client.DepositAsync(account.Id, 10m), client.CloseAccountAsync(account.Id));

            var final = await client.GetAccountAsync(account.Id);
            // Either the close won (no money) or the deposit won (still open, close refused).
            Assert.True(final.Status == AccountStatus.Closed ? final.Balance == 0 : final.Balance == 10m && results[1].StatusCode == HttpStatusCode.Conflict);
        }
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }
}
