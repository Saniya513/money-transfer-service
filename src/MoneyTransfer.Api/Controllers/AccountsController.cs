using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Infrastructure;
using MoneyTransfer.Api.Services;

namespace MoneyTransfer.Api.Controllers;

[ApiController]
[Route("api/accounts")]
[Authorize(Roles = "Customer")]
public class AccountsController(AccountService accounts) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AccountResponse>>> List(CancellationToken ct) =>
        Ok(await accounts.ListAsync(User.GetUserId(), ct));

    /// <summary>Open an account. Needs an Idempotency-Key header, so a double click opens only one.</summary>
    [HttpPost]
    public async Task<ActionResult<AccountResponse>> Open(
        OpenAccountRequest request, [FromHeader(Name = MoneyResults.IdempotencyHeader)] string? idempotencyKey, CancellationToken ct)
    {
        var result = await accounts.OpenAsync(User.GetUserId(), request, idempotencyKey, ct);
        if (result.Replayed) Response.Headers["Idempotent-Replayed"] = "true";
        return CreatedAtAction(nameof(Get), new { id = result.Account.Id }, result.Account);
    }

    /// <summary>Close an empty account. It must have a $0 balance and no transfers on hold. History is kept.</summary>
    [HttpPost("{id:guid}/close")]
    public async Task<ActionResult<AccountResponse>> Close(Guid id, CancellationToken ct) =>
        Ok(await accounts.CloseAsync(User.GetUserId(), id, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AccountResponse>> Get(Guid id, CancellationToken ct) =>
        Ok(await accounts.GetAsync(User.GetUserId(), id, ct));

    /// <summary>The account's ledger entries, newest first.</summary>
    [HttpGet("{id:guid}/history")]
    public async Task<ActionResult<PagedResponse<HistoryItem>>> History(Guid id, CancellationToken ct, int page = 1, int pageSize = 20) =>
        Ok(await accounts.HistoryAsync(User.GetUserId(), id, page, pageSize, ct));

    /// <summary>One transaction on this account: what happened, when, and the balance after each step.</summary>
    [HttpGet("{id:guid}/transactions/{transactionId:guid}")]
    public async Task<ActionResult<AccountTransactionDetails>> Transaction(Guid id, Guid transactionId, CancellationToken ct) =>
        Ok(await accounts.TransactionAsync(User.GetUserId(), id, transactionId, ct));

    /// <summary>A pretend deposit. Needs an Idempotency-Key header.</summary>
    [HttpPost("{id:guid}/deposits")]
    public async Task<IActionResult> Deposit(
        Guid id, DepositRequest request, [FromHeader(Name = MoneyResults.IdempotencyHeader)] string? idempotencyKey, CancellationToken ct)
    {
        var result = await accounts.DepositAsync(User.GetUserId(), id, request, idempotencyKey, ct);
        return this.ToActionResult(result, $"/api/transfers/{result.Transaction.Id}");
    }
}
