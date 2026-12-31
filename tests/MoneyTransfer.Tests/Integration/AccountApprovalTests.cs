using System.Net;
using System.Net.Http.Json;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

public class AccountApprovalTests(ApprovalApiFactory factory) : IClassFixture<ApprovalApiFactory>
{
    private static async Task<AccountResponse> OpenPendingAsync(HttpClient customer)
    {
        var response = await customer.OpenAccountRequestAsync();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var account = (await response.Content.ReadFromJsonAsync<AccountResponse>(TestApi.Json))!;
        Assert.Equal(AccountStatus.Pending, account.Status);
        return account;
    }

    [Fact]
    public async Task New_account_waits_for_approval_and_cannot_move_money()
    {
        var alice = await factory.RegisterCustomerAsync();
        var pending = await OpenPendingAsync(alice);

        var deposit = await alice.DepositAsync(pending.Id, 50m);
        Assert.Equal(HttpStatusCode.Conflict, deposit.StatusCode);
        Assert.Contains("waiting for approval", await deposit.Content.ReadAsStringAsync());

        // Nobody can send money to it yet either.
        var admin = await factory.CreateAdminAsync();
        var bob = await factory.RegisterCustomerAsync();
        var bobAccount = await OpenPendingAsync(bob);
        (await admin.PostAsync($"/api/admin/accounts/{bobAccount.Id}/approve", null)).EnsureSuccessStatusCode();
        (await bob.DepositAsync(bobAccount.Id, 100m)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await bob.TransferAsync(bobAccount.Id, pending.AccountNumber, 10m)).StatusCode);
        Assert.Equal(100m, (await bob.GetAccountAsync(bobAccount.Id)).Balance);
    }

    [Fact]
    public async Task Admin_sees_it_approves_it_and_it_works_with_an_audit_entry()
    {
        var alice = await factory.RegisterCustomerAsync();
        var pending = await OpenPendingAsync(alice);
        var admin = await factory.CreateAdminAsync();

        var waiting = await admin.GetFromJsonAsync<List<AdminAccountResponse>>("/api/admin/accounts?status=Pending", TestApi.Json);
        Assert.Contains(waiting!, a => a.Id == pending.Id);

        var approve = await admin.PostAsync($"/api/admin/accounts/{pending.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.Equal(AccountStatus.Active, (await alice.GetAccountAsync(pending.Id)).Status);
        Assert.Equal(HttpStatusCode.Created, (await alice.DepositAsync(pending.Id, 25m)).StatusCode);

        // Deciding twice is refused.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/accounts/{pending.Id}/approve", null)).StatusCode);

        var audit = await admin.GetFromJsonAsync<PagedResponse<AuditLogResponse>>("/api/admin/audit-logs?action=AccountApproved", TestApi.Json);
        Assert.Contains(audit!.Items, e => e.EntityId == pending.Id.ToString());
    }

    [Fact]
    public async Task Declined_account_needs_a_reason_is_never_usable_and_frees_a_slot()
    {
        var alice = await factory.RegisterCustomerAsync();
        var admin = await factory.CreateAdminAsync();
        var accounts = new List<AccountResponse>();
        for (var i = 0; i < 5; i++) accounts.Add(await OpenPendingAsync(alice));
        // Waiting accounts count toward the limit of 5.
        Assert.Equal(HttpStatusCode.Conflict, (await alice.OpenAccountRequestAsync()).StatusCode);

        var target = accounts[0];
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/admin/accounts/{target.Id}/decline", new RejectRequest(" "))).StatusCode);
        var decline = await admin.PostAsJsonAsync($"/api/admin/accounts/{target.Id}/decline", new RejectRequest("Could not verify identity"));
        Assert.Equal(HttpStatusCode.OK, decline.StatusCode);

        var after = await alice.GetAccountAsync(target.Id);
        Assert.Equal(AccountStatus.Declined, after.Status);
        Assert.NotNull(after.ClosedAt);
        Assert.Equal("Could not verify identity", after.ReviewNote); // the customer sees the admin's remark
        Assert.NotNull(after.ReviewedAt);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/accounts/{target.Id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/accounts/{target.Id}/freeze", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.DepositAsync(target.Id, 5m)).StatusCode);

        // A declined account doesn't count, so there is room for one more.
        Assert.Equal(HttpStatusCode.Created, (await alice.OpenAccountRequestAsync()).StatusCode);

        var audit = await admin.GetFromJsonAsync<PagedResponse<AuditLogResponse>>("/api/admin/audit-logs?action=AccountDeclined", TestApi.Json);
        Assert.Contains(audit!.Items, e => e.EntityId == target.Id.ToString() && e.Details!.Contains("Could not verify identity"));
    }

    [Fact]
    public async Task Customer_can_cancel_a_waiting_account_and_admins_cant_freeze_one()
    {
        var alice = await factory.RegisterCustomerAsync();
        var admin = await factory.CreateAdminAsync();
        var pending = await OpenPendingAsync(alice);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/accounts/{pending.Id}/freeze", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.CloseAccountAsync(pending.Id)).StatusCode);
        Assert.Equal(AccountStatus.Closed, (await alice.GetAccountAsync(pending.Id)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PostAsync($"/api/admin/accounts/{pending.Id}/approve", null)).StatusCode);
    }

    private async Task<(HttpClient Alice, HttpClient Admin, AccountResponse Account)> ActiveAccountAsync(decimal deposit = 0)
    {
        var alice = await factory.RegisterCustomerAsync();
        var admin = await factory.CreateAdminAsync();
        var account = await OpenPendingAsync(alice);
        (await admin.PostAsync($"/api/admin/accounts/{account.Id}/approve", null)).EnsureSuccessStatusCode();
        if (deposit > 0) (await alice.DepositAsync(account.Id, deposit)).EnsureSuccessStatusCode();
        return (alice, admin, account);
    }

    [Fact]
    public async Task Closing_waits_for_an_admin_and_blocks_money_meanwhile()
    {
        var (alice, admin, account) = await ActiveAccountAsync();

        var close = await alice.CloseAccountAsync(account.Id);
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        Assert.Equal(AccountStatus.Closing, (await alice.GetAccountAsync(account.Id)).Status);
        Assert.Null((await alice.GetAccountAsync(account.Id)).ClosedAt);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.CloseAccountAsync(account.Id)).StatusCode);

        // No money in or out while it waits.
        Assert.Equal(HttpStatusCode.Conflict, (await alice.DepositAsync(account.Id, 5m)).StatusCode);
        var (bob, _, bobAccount) = await ActiveAccountAsync(deposit: 50);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await bob.TransferAsync(bobAccount.Id, account.AccountNumber, 5m)).StatusCode);

        var waiting = await admin.GetFromJsonAsync<List<AdminAccountResponse>>("/api/admin/accounts?status=Closing", TestApi.Json);
        Assert.Contains(waiting!, a => a.Id == account.Id);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/admin/accounts/{account.Id}/approve", null)).StatusCode);

        var closed = await alice.GetAccountAsync(account.Id);
        Assert.Equal(AccountStatus.Closed, closed.Status);
        Assert.NotNull(closed.ClosedAt);
        var audit = await admin.GetFromJsonAsync<PagedResponse<AuditLogResponse>>("/api/admin/audit-logs?action=AccountCloseRequested", TestApi.Json);
        Assert.Contains(audit!.Items, e => e.EntityId == account.Id.ToString());
    }

    [Fact]
    public async Task Rejected_close_request_makes_the_account_usable_again()
    {
        var (alice, admin, account) = await ActiveAccountAsync();
        (await alice.CloseAccountAsync(account.Id)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/admin/accounts/{account.Id}/decline", new RejectRequest(""))).StatusCode);
        var reject = await admin.PostAsJsonAsync($"/api/admin/accounts/{account.Id}/decline", new RejectRequest("Customer called to keep it"));
        Assert.Equal(HttpStatusCode.OK, reject.StatusCode);

        var reopened = await alice.GetAccountAsync(account.Id);
        Assert.Equal(AccountStatus.Active, reopened.Status);
        Assert.Equal("Customer called to keep it", reopened.ReviewNote);
        Assert.Equal(HttpStatusCode.Created, (await alice.DepositAsync(account.Id, 5m)).StatusCode);
        var audit = await admin.GetFromJsonAsync<PagedResponse<AuditLogResponse>>("/api/admin/audit-logs?action=AccountCloseRejected", TestApi.Json);
        Assert.Contains(audit!.Items, e => e.EntityId == account.Id.ToString() && e.Details!.Contains("keep it"));
    }

    [Fact]
    public async Task An_account_with_money_still_cannot_ask_to_close()
    {
        var (alice, _, account) = await ActiveAccountAsync(deposit: 10);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.CloseAccountAsync(account.Id)).StatusCode);
        Assert.Equal(AccountStatus.Active, (await alice.GetAccountAsync(account.Id)).Status);
    }

    [Fact]
    public async Task Admin_account_list_is_newest_first()
    {
        var zed = await factory.RegisterCustomerAsync();
        var amy = await factory.RegisterCustomerAsync();
        var first = await OpenPendingAsync(zed);
        var second = await OpenPendingAsync(amy);
        var third = await OpenPendingAsync(zed);
        var admin = await factory.CreateAdminAsync();

        var list = (await admin.GetFromJsonAsync<List<AdminAccountResponse>>("/api/admin/accounts", TestApi.Json))!;
        var order = list.Select(a => a.Id).Where(id => id == first.Id || id == second.Id || id == third.Id).ToList();
        Assert.Equal([third.Id, second.Id, first.Id], order);
    }
}
