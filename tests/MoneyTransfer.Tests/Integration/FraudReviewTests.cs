using System.Net;
using System.Net.Http.Json;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

public class FraudReviewTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<(HttpClient Alice, AccountResponse From, HttpClient Bob, AccountResponse To, TransactionResponse Held)> HoldABigFirstPaymentAsync()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 5_000);
        var to = await bob.OpenAccountAsync();
        var response = await alice.TransferAsync(from.Id, to.AccountNumber, 3_000m);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (alice, from, bob, to, await response.ReadTransactionAsync());
    }

    [Fact]
    public async Task Big_first_payment_is_held_money_leaves_sender_but_does_not_arrive()
    {
        var (alice, from, bob, to, held) = await HoldABigFirstPaymentAsync();

        Assert.Equal(TransactionStatus.OnHold, held.Status);
        Assert.Equal("BIG_FIRST_PAYMENT", Assert.Single(held.FlagReasons).Code);
        Assert.Equal(2_000m, (await alice.GetAccountAsync(from.Id)).Balance);
        Assert.Equal(0m, (await bob.GetAccountAsync(to.Id)).Balance);
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }

    [Fact]
    public async Task Customer_sees_a_plain_reason_without_the_limit_and_the_review_team_sees_the_full_one()
    {
        var (alice, _, _, _, held) = await HoldABigFirstPaymentAsync();

        var customerReason = Assert.Single(held.FlagReasons);
        Assert.Equal("We check large first payments to someone new.", customerReason.Message);
        Assert.DoesNotContain("$", customerReason.Message);
        var lookedUp = (await alice.GetFromJsonAsync<TransactionResponse>($"/api/transfers/{held.Id}", TestApi.Json))!;
        Assert.Equal(customerReason.Message, Assert.Single(lookedUp.FlagReasons).Message);

        var admin = await factory.CreateAdminAsync();
        var queue = await admin.GetFromJsonAsync<List<TransactionResponse>>("/api/admin/transfers?status=OnHold", TestApi.Json);
        var full = Assert.Single(queue!.Single(t => t.Id == held.Id).FlagReasons);
        Assert.Equal("BIG_FIRST_PAYMENT", full.Code);
        Assert.Contains("$3,000.00", full.Message);
    }

    [Fact]
    public async Task Admin_sees_one_held_transfer_with_both_customers_and_their_history()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 5_000);
        var to = await bob.OpenAccountAsync(deposit: 100);
        Assert.Equal(HttpStatusCode.Created, (await bob.TransferAsync(to.Id, from.AccountNumber, 40m, description: "Lunch")).StatusCode);
        var held = await (await alice.TransferAsync(from.Id, to.AccountNumber, 3_000m, description: "Car")).ReadTransactionAsync();
        Assert.Equal(TransactionStatus.OnHold, held.Status);

        var admin = await factory.CreateAdminAsync();
        var queue = await admin.GetFromJsonAsync<List<AdminTransferResponse>>("/api/admin/transfers?status=OnHold", TestApi.Json);
        var row = queue!.Single(t => t.Id == held.Id);
        Assert.False(string.IsNullOrEmpty(row.SenderName));
        Assert.False(string.IsNullOrEmpty(row.ReceiverName));

        var details = (await admin.GetFromJsonAsync<AdminTransferDetails>($"/api/admin/transfers/{held.Id}", TestApi.Json))!;
        Assert.Equal(from.AccountNumber, details.Sender.AccountNumber);
        Assert.Equal(to.AccountNumber, details.Receiver.AccountNumber);
        Assert.Equal(row.SenderName, details.Sender.OwnerName);
        Assert.Contains("@", details.Sender.OwnerEmail);
        Assert.Equal("local-rules", details.Transfer.CheckedBy);
        Assert.NotEmpty(details.Transfer.FlagReasons);
        Assert.Contains("$", details.Transfer.FlagReasons[0].Message); // the full wording, not the customer one
        Assert.Contains(details.EarlierBetweenThem, t => t.Description == "Lunch" && t.Amount == 40m);
        Assert.DoesNotContain(details.EarlierBetweenThem, t => t.Id == held.Id);
        Assert.Equal(1, details.SenderTransfersLast24h);
        Assert.Equal(3_000m, details.SenderSentLast24h);
        Assert.Equal(2_040m, details.Sender.Balance); // 5,000 + 40 from Bob - 3,000 held


        // Customers can't use the admin view.
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync($"/api/admin/transfers/{held.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/admin/transfers/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Admin_approves_and_money_arrives()
    {
        var (_, _, bob, to, held) = await HoldABigFirstPaymentAsync();
        var admin = await factory.CreateAdminAsync();

        var queue = await admin.GetFromJsonAsync<List<TransactionResponse>>("/api/admin/transfers?status=OnHold", TestApi.Json);
        Assert.Contains(queue!, t => t.Id == held.Id);

        var approve = await admin.PostAsync($"/api/admin/transfers/{held.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var approved = (await approve.Content.ReadFromJsonAsync<TransactionResponse>(TestApi.Json))!;
        Assert.Equal(TransactionStatus.Completed, approved.Status);
        Assert.NotNull(approved.ReviewedAt);
        Assert.Equal(3_000m, (await bob.GetAccountAsync(to.Id)).Balance);

        // Reviewing twice is refused, so money can't be released twice.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/transfers/{held.Id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/admin/transfers/{held.Id}/reject", new RejectRequest("late"))).StatusCode);
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }

    [Fact]
    public async Task Admin_rejects_and_sender_is_refunded_with_a_new_ledger_entry()
    {
        var (alice, from, bob, to, held) = await HoldABigFirstPaymentAsync();
        var admin = await factory.CreateAdminAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/admin/transfers/{held.Id}/reject", new RejectRequest(" "))).StatusCode);

        var reject = await admin.PostAsJsonAsync($"/api/admin/transfers/{held.Id}/reject", new RejectRequest("Receiver could not be verified."));
        var reversed = (await reject.Content.ReadFromJsonAsync<TransactionResponse>(TestApi.Json))!;
        Assert.Equal(TransactionStatus.Reversed, reversed.Status);
        Assert.Equal("Receiver could not be verified.", reversed.StatusReason);

        Assert.Equal(5_000m, (await alice.GetAccountAsync(from.Id)).Balance);
        Assert.Equal(0m, (await bob.GetAccountAsync(to.Id)).Balance);

        var history = await alice.GetFromJsonAsync<PagedResponse<HistoryItem>>($"/api/accounts/{from.Id}/history", TestApi.Json);
        Assert.Equal([3_000m, -3_000m], history!.Items.Take(2).Select(i => i.Amount)); // refund, then the original debit
        Assert.Empty(await factory.FindLedgerMismatchesAsync());
    }

    [Fact]
    public async Task Large_amount_is_held_even_to_a_known_receiver()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 20_000);
        var to = await bob.OpenAccountAsync();
        await alice.TransferAsync(from.Id, to.AccountNumber, 10m); // now a known receiver

        var t = await (await alice.TransferAsync(from.Id, to.AccountNumber, 10_000m)).ReadTransactionAsync();
        Assert.Equal(TransactionStatus.OnHold, t.Status);
        Assert.Equal("LARGE_AMOUNT", Assert.Single(t.FlagReasons).Code);
    }

    [Fact]
    public async Task Sixth_transfer_in_ten_minutes_is_held()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 100);
        var to = await bob.OpenAccountAsync();

        var statuses = new List<TransactionStatus>();
        for (var i = 0; i < 6; i++)
            statuses.Add((await (await alice.TransferAsync(from.Id, to.AccountNumber, 1m)).ReadTransactionAsync()).Status);

        Assert.Equal(Enumerable.Repeat(TransactionStatus.Completed, 5).Append(TransactionStatus.OnHold), statuses);
    }

    [Fact]
    public async Task Going_over_the_daily_limit_is_rejected()
    {
        var alice = await factory.RegisterCustomerAsync();
        var bob = await factory.RegisterCustomerAsync();
        var from = await alice.OpenAccountAsync(deposit: 30_000);
        var to = await bob.OpenAccountAsync();
        await alice.TransferAsync(from.Id, to.AccountNumber, 1m);
        await alice.TransferAsync(from.Id, to.AccountNumber, 9_999m);
        await alice.TransferAsync(from.Id, to.AccountNumber, 9_999m);
        await alice.TransferAsync(from.Id, to.AccountNumber, 5_001m); // 25,000 sent today: exactly the limit

        var over = await alice.TransferAsync(from.Id, to.AccountNumber, 0.01m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, over.StatusCode);
        Assert.Equal("DAILY_LIMIT", Assert.Single((await over.ReadTransactionAsync()).FlagReasons).Code);
        Assert.Equal(5_000m, (await alice.GetAccountAsync(from.Id)).Balance);
    }

    [Fact]
    public async Task Admin_can_search_the_audit_log()
    {
        var (_, _, _, _, held) = await HoldABigFirstPaymentAsync();
        var admin = await factory.CreateAdminAsync();
        (await admin.PostAsync($"/api/admin/transfers/{held.Id}/approve", null)).EnsureSuccessStatusCode();

        var page = await admin.GetFromJsonAsync<PagedResponse<AuditLogResponse>>($"/api/admin/audit-logs?action={AuditActions.TransferApproved}", TestApi.Json);
        var entry = Assert.Single(page!.Items, l => l.EntityId == held.Id.ToString());
        Assert.StartsWith("admin-", entry.ActorEmail);
        Assert.Contains("3000", entry.Details);
    }

    [Fact]
    public async Task Admin_can_find_accounts_by_owner_email()
    {
        var email = TestApi.NewEmail("findme");
        var customer = await factory.RegisterCustomerAsync(email);
        var account = await customer.OpenAccountAsync();
        var admin = await factory.CreateAdminAsync();

        var found = await admin.GetFromJsonAsync<List<AdminAccountResponse>>($"/api/admin/accounts?search={email}", TestApi.Json);
        Assert.Equal(account.Id, Assert.Single(found!).Id);
    }
}
