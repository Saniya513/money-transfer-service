using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Fraud;
using MoneyTransfer.Api.Infrastructure;
using MoneyTransfer.Api.Services;

namespace MoneyTransfer.Api.Controllers;

[ApiController]
[Route("api/transfers")]
[Authorize(Roles = "Customer")]
public class TransfersController(TransferService transfers) : ControllerBase
{
    /// <summary>
    /// Send money. Needs an Idempotency-Key header: a new random value per payment, and the same
    /// value if you retry. Returns 201 when completed or on hold, 422 when rejected.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Send(
        TransferRequest request, [FromHeader(Name = MoneyResults.IdempotencyHeader)] string? idempotencyKey, CancellationToken ct)
    {
        var result = await transfers.TransferAsync(User.GetUserId(), request, idempotencyKey, ct);
        result = result with { Transaction = result.Transaction.ForCustomer() };
        return this.ToActionResult(result, $"/api/transfers/{result.Transaction.Id}");
    }

    /// <summary>
    /// The transfer you sent to the same account for the same amount in the last 10 minutes,
    /// so the app can ask before you send it again. 204 when there is none.
    /// </summary>
    [HttpGet("recent-repeat")]
    public async Task<IActionResult> RecentRepeat([FromQuery] string toAccountNumber, [FromQuery] decimal amount, CancellationToken ct)
    {
        var match = await transfers.FindRecentRepeatAsync(User.GetUserId(), toAccountNumber, amount, ct);
        return match is null ? NoContent() : Ok(match.ForCustomer());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TransactionResponse>> Get(Guid id, CancellationToken ct) =>
        Ok((await transfers.GetAsync(User.GetUserId(), id, ct)).ForCustomer());
}
