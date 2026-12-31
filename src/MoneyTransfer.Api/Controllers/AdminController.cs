using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;
using MoneyTransfer.Api.Services;

namespace MoneyTransfer.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public class AdminController(AdminService admin) : ControllerBase
{
    /// <summary>Transfers, newest first. Use status=OnHold for the review queue.</summary>
    [HttpGet("transfers")]
    public async Task<ActionResult<IReadOnlyList<AdminTransferResponse>>> Transfers(TransactionStatus? status, CancellationToken ct) =>
        Ok(await admin.ListTransfersAsync(status, ct));

    /// <summary>One transfer with both customers, account ages and balances, and earlier transfers between them.</summary>
    [HttpGet("transfers/{id:guid}")]
    public async Task<ActionResult<AdminTransferDetails>> Transfer(Guid id, CancellationToken ct) =>
        Ok(await admin.GetTransferAsync(id, ct));

    [HttpPost("transfers/{id:guid}/approve")]
    public async Task<ActionResult<TransactionResponse>> Approve(Guid id, CancellationToken ct) =>
        Ok(await admin.ApproveAsync(User.GetUserId(), id, ct));

    [HttpPost("transfers/{id:guid}/reject")]
    public async Task<ActionResult<TransactionResponse>> Reject(Guid id, RejectRequest request, CancellationToken ct) =>
        Ok(await admin.RejectAsync(User.GetUserId(), id, request, ct));

    /// <summary>Accounts, searched by number, email or name. Use status=Pending for new accounts waiting for approval.</summary>
    [HttpGet("accounts")]
    public async Task<ActionResult<IReadOnlyList<AdminAccountResponse>>> Accounts(string? search, AccountStatus? status, CancellationToken ct) =>
        Ok(await admin.ListAccountsAsync(search, status, ct));

    [HttpPost("accounts/{id:guid}/approve")]
    public async Task<ActionResult<AccountResponse>> ApproveAccount(Guid id, CancellationToken ct) =>
        Ok(await admin.ApproveAccountAsync(id, ct));

    [HttpPost("accounts/{id:guid}/decline")]
    public async Task<ActionResult<AccountResponse>> DeclineAccount(Guid id, RejectRequest request, CancellationToken ct) =>
        Ok(await admin.DeclineAccountAsync(id, request, ct));

    [HttpPost("accounts/{id:guid}/freeze")]
    public async Task<ActionResult<AccountResponse>> Freeze(Guid id, CancellationToken ct) =>
        Ok(await admin.SetFrozenAsync(id, frozen: true, ct));

    [HttpPost("accounts/{id:guid}/unfreeze")]
    public async Task<ActionResult<AccountResponse>> Unfreeze(Guid id, CancellationToken ct) =>
        Ok(await admin.SetFrozenAsync(id, frozen: false, ct));

    [HttpGet("audit-logs")]
    public async Task<ActionResult<PagedResponse<AuditLogResponse>>> AuditLogs(
        string? actorEmail, string? action, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct, int page = 1, int pageSize = 50) =>
        Ok(await admin.SearchAuditAsync(actorEmail, action, from, to, page, pageSize, ct));
}
