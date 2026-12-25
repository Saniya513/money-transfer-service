using System.Net;
using System.Net.Http.Json;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

public class AccountTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Open_account_and_deposit_shows_in_balance_and_history()
    {
        var client = await factory.RegisterCustomerAsync();
        var account = await client.OpenAccountAsync(type: AccountType.Savings);
        Assert.Equal(0m, account.Balance);
        Assert.Matches("^4[0-9]{9}$", account.AccountNumber);

        var deposit = await client.DepositAsync(account.Id, 250.75m);
        Assert.Equal(HttpStatusCode.Created, deposit.StatusCode);

        Assert.Equal(250.75m, (await client.GetAccountAsync(account.Id)).Balance);
        var history = await client.GetFromJsonAsync<PagedResponse<HistoryItem>>($"/api/accounts/{account.Id}/history", TestApi.Json);
        var entry = Assert.Single(history!.Items);
        Assert.Equal((250.75m, 250.75m, TransactionKind.Deposit), (entry.Amount, entry.BalanceAfter, entry.Kind));
    }

    [Fact]
    public async Task Deposit_retried_with_same_key_adds_money_once()
    {
        var client = await factory.RegisterCustomerAsync();
        var account = await client.OpenAccountAsync();
        var first = await client.DepositAsync(account.Id, 100m, key: "deposit-key-1");
        var retry = await client.DepositAsync(account.Id, 100m, key: "deposit-key-1");

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal("true", retry.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal((await first.ReadTransactionAsync()).Id, (await retry.ReadTransactionAsync()).Id);
        Assert.Equal(100m, (await client.GetAccountAsync(account.Id)).Balance);
    }

    [Fact]
    public async Task Deposit_without_key_is_refused()
    {
        var client = await factory.RegisterCustomerAsync();
        var account = await client.OpenAccountAsync();
        var response = await client.SendJsonAsync(HttpMethod.Post, $"/api/accounts/{account.Id}/deposits", new DepositRequest(10, null), idempotencyKey: null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Deposit_over_limit_is_refused()
    {
        var client = await factory.RegisterCustomerAsync();
        var account = await client.OpenAccountAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DepositAsync(account.Id, 10_000.01m)).StatusCode);
    }

    [Fact]
    public async Task Other_peoples_accounts_look_like_they_dont_exist()
    {
        var owner = await factory.RegisterCustomerAsync();
        var account = await owner.OpenAccountAsync(deposit: 50);
        var stranger = await factory.RegisterCustomerAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/accounts/{account.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/accounts/{account.Id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DepositAsync(account.Id, 5)).StatusCode);
        Assert.Empty((await stranger.GetFromJsonAsync<List<AccountResponse>>("/api/accounts", TestApi.Json))!);
    }

    [Fact]
    public async Task A_customer_can_have_at_most_five_accounts()
    {
        var client = await factory.RegisterCustomerAsync();
        for (var i = 0; i < 5; i++) await client.OpenAccountAsync();
        var sixth = await client.PostAsJsonAsync("/api/accounts", new OpenAccountRequest(AccountType.Chequing), TestApi.Json);
        Assert.Equal(HttpStatusCode.Conflict, sixth.StatusCode);
    }

    [Fact]
    public async Task History_pages_newest_first()
    {
        var client = await factory.RegisterCustomerAsync();
        var account = await client.OpenAccountAsync();
        for (var i = 1; i <= 5; i++) await client.DepositAsync(account.Id, i);

        var page = await client.GetFromJsonAsync<PagedResponse<HistoryItem>>($"/api/accounts/{account.Id}/history?page=1&pageSize=2", TestApi.Json);
        Assert.Equal(5, page!.TotalCount);
        Assert.Equal([5m, 4m], page.Items.Select(i => i.Amount));
    }
}
