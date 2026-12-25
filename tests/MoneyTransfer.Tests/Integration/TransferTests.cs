using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

public class TransferTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Transfer_moves_money_and_writes_both_ledger_entries()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 500);
        var to = await bob.OpenAccountAsync();

        var response = await alice.TransferAsync(from.Id, to.AccountNumber, 120.25m, description: "Rent share");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var t = await response.ReadTransactionAsync();
        Assert.Equal(TransactionStatus.Completed, t.Status);
        Assert.Equal((from.AccountNumber, to.AccountNumber), (t.FromAccountNumber, t.ToAccountNumber));

        Assert.Equal(379.75m, (await alice.GetAccountAsync(from.Id)).Balance);
        Assert.Equal(120.25m, (await bob.GetAccountAsync(to.Id)).Balance);

        var bobHistory = await bob.GetFromJsonAsync<PagedResponse<HistoryItem>>($"/api/accounts/{to.Id}/history", TestApi.Json);
        Assert.Contains("Rent share", Assert.Single(bobHistory!.Items).Description);
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }

    [Fact]
    public async Task Not_enough_money_is_rejected_recorded_and_moves_nothing()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 50);
        var to = await bob.OpenAccountAsync();

        var response = await alice.TransferAsync(from.Id, to.AccountNumber, 50.01m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var t = await response.ReadTransactionAsync();
        Assert.Equal(TransactionStatus.Rejected, t.Status);
        Assert.Equal("Not enough money in the account.", t.StatusReason);

        Assert.Equal(50m, (await alice.GetAccountAsync(from.Id)).Balance);
        Assert.Equal(0m, (await bob.GetAccountAsync(to.Id)).Balance);
        // The rejection is saved, so the customer can look it up later.
        Assert.Equal(TransactionStatus.Rejected, (await alice.GetFromJsonAsync<TransactionResponse>($"/api/transfers/{t.Id}", TestApi.Json))!.Status);
    }

    [Fact]
    public async Task Retry_with_same_key_returns_same_result_and_charges_once()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var to = await bob.OpenAccountAsync();

        var first = await alice.TransferAsync(from.Id, to.AccountNumber, 30m, key: "pay-bob-1");
        var retry = await alice.TransferAsync(from.Id, to.AccountNumber, 30m, key: "pay-bob-1");

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("true", retry.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal((await first.ReadTransactionAsync()).Id, (await retry.ReadTransactionAsync()).Id);
        Assert.Equal(70m, (await alice.GetAccountAsync(from.Id)).Balance);
        Assert.Equal(30m, (await bob.GetAccountAsync(to.Id)).Balance);
    }

    [Fact]
    public async Task Retry_of_a_rejection_gets_the_same_rejection()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 10);
        var to = await bob.OpenAccountAsync();

        var first = await alice.TransferAsync(from.Id, to.AccountNumber, 20m, key: "too-much");
        await alice.DepositAsync(from.Id, 100m); // money arrives, but a retry must still answer the same way
        var retry = await alice.TransferAsync(from.Id, to.AccountNumber, 20m, key: "too-much");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, retry.StatusCode);
        Assert.Equal((await first.ReadTransactionAsync()).Id, (await retry.ReadTransactionAsync()).Id);
        Assert.Equal(110m, (await alice.GetAccountAsync(from.Id)).Balance);
    }

    [Fact]
    public async Task Same_key_with_different_details_is_refused()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var to = await bob.OpenAccountAsync();

        await alice.TransferAsync(from.Id, to.AccountNumber, 10m, key: "reused");
        var changed = await alice.TransferAsync(from.Id, to.AccountNumber, 99m, key: "reused");
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(90m, (await alice.GetAccountAsync(from.Id)).Balance);
    }

    [Fact]
    public async Task Different_users_can_use_the_same_key()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var a = await alice.OpenAccountAsync(deposit: 100);
        var b = await bob.OpenAccountAsync(deposit: 100);

        Assert.Equal(HttpStatusCode.Created, (await alice.TransferAsync(a.Id, b.AccountNumber, 5m, key: "same")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await bob.TransferAsync(b.Id, a.AccountNumber, 5m, key: "same")).StatusCode);
    }

    [Fact]
    public async Task Missing_idempotency_key_is_refused()
    {
        var alice = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var response = await alice.SendJsonAsync(HttpMethod.Post, "/api/transfers", new TransferRequest(from.Id, "4000000000", 5m, null), idempotencyKey: null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Bad_requests_are_refused_before_anything_is_saved()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var bobAccount = await bob.OpenAccountAsync(deposit: 100);

        Assert.Equal(HttpStatusCode.BadRequest, (await alice.TransferAsync(from.Id, from.AccountNumber, 5m)).StatusCode);       // to yourself
        Assert.Equal(HttpStatusCode.NotFound, (await alice.TransferAsync(from.Id, "0000000000", 5m)).StatusCode);              // unknown receiver
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.TransferAsync(from.Id, bobAccount.AccountNumber, 0.001m)).StatusCode); // fractions of a cent
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.TransferAsync(from.Id, bobAccount.AccountNumber, 50_000.01m)).StatusCode); // over the hard limit
        Assert.Equal(HttpStatusCode.NotFound, (await alice.TransferAsync(bobAccount.Id, from.AccountNumber, 5m)).StatusCode);  // from someone else's account

        Assert.Equal(100m, (await bob.GetAccountAsync(bobAccount.Id)).Balance);
        var saved = await factory.WithDbAsync(db => db.Transactions.CountAsync(t => t.FromAccountId == from.Id || t.FromAccountId == bobAccount.Id));
        Assert.Equal(0, saved);
    }

    [Fact]
    public async Task Frozen_accounts_cant_send_or_receive()
    {
        var admin = await factory.CreateAdminAsync();
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var a = await alice.OpenAccountAsync(deposit: 100);
        var b = await bob.OpenAccountAsync(deposit: 100);

        (await admin.PostAsync($"/api/admin/accounts/{a.Id}/freeze", null)).EnsureSuccessStatusCode();
        Assert.Equal(AccountStatus.Frozen, (await alice.GetAccountAsync(a.Id)).Status);

        var send = await alice.TransferAsync(a.Id, b.AccountNumber, 5m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, send.StatusCode);
        Assert.Contains("frozen", (await send.ReadTransactionAsync()).StatusReason);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await bob.TransferAsync(b.Id, a.AccountNumber, 5m)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.DepositAsync(a.Id, 5m)).StatusCode);

        (await admin.PostAsync($"/api/admin/accounts/{a.Id}/unfreeze", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Created, (await alice.TransferAsync(a.Id, b.AccountNumber, 5m)).StatusCode);
    }

    [Fact]
    public async Task Sender_and_receiver_can_see_a_transfer_but_others_cant()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var carol = await factory.RegisterCustomerAsync();
        var a = await alice.OpenAccountAsync(deposit: 100);
        var b = await bob.OpenAccountAsync();
        var t = await (await alice.TransferAsync(a.Id, b.AccountNumber, 5m)).ReadTransactionAsync();

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/transfers/{t.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync($"/api/transfers/{t.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await carol.GetAsync($"/api/transfers/{t.Id}")).StatusCode);
    }

    [Fact]
    public async Task Every_money_movement_is_audited_in_the_same_transaction()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var a = await alice.OpenAccountAsync(deposit: 100);
        var b = await bob.OpenAccountAsync();
        var ok = await (await alice.TransferAsync(a.Id, b.AccountNumber, 5m)).ReadTransactionAsync();
        var rejected = await (await alice.TransferAsync(a.Id, b.AccountNumber, 500m)).ReadTransactionAsync();

        var actions = await factory.WithDbAsync(db => db.AuditLogs
            .Where(l => l.EntityId == ok.Id.ToString() || l.EntityId == rejected.Id.ToString())
            .Select(l => l.Action).ToListAsync());
        Assert.Equivalent(new[] { AuditActions.TransferCompleted, AuditActions.TransferRejected }, actions);
    }
}
