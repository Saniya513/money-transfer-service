using Microsoft.AspNetCore.Mvc;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;

namespace MoneyTransfer.Api.Controllers;

public static class MoneyResults
{
    public const string IdempotencyHeader = "Idempotency-Key";

    /// <summary>
    /// Completed or held: 201 Created. Rejected: 422 with the reason and the saved transaction,
    /// so the app can show why. A replay gets the same answer plus an "Idempotent-Replayed: true" header.
    /// </summary>
    public static IActionResult ToActionResult(this ControllerBase c, MoneyResult result, string location)
    {
        if (result.Replayed) c.Response.Headers["Idempotent-Replayed"] = "true";
        var t = result.Transaction;
        if (t.Status == TransactionStatus.Rejected)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = "Transfer rejected",
                Detail = t.StatusReason,
            };
            problem.Extensions["transaction"] = t;
            return new ObjectResult(problem) { StatusCode = problem.Status, ContentTypes = { "application/problem+json" } };
        }
        return c.Created(location, t);
    }
}
