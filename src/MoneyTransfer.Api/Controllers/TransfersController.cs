using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyTransfer.Api.Contracts;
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
        return this.ToActionResult(result, $"/api/transfers/{result.Transaction.Id}");
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TransactionResponse>> Get(Guid id, CancellationToken ct) =>
        Ok(await transfers.GetAsync(User.GetUserId(), id, ct));
}
