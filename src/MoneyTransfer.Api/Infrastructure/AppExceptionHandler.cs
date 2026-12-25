using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace MoneyTransfer.Api.Infrastructure;

/// <summary>Turns every error into the same JSON shape (RFC 9457 Problem Details), so the React app can show them one way.</summary>
public class AppExceptionHandler(IProblemDetailsService problemDetails, ILogger<AppExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        ProblemDetails problem;
        if (exception is AppException app)
        {
            problem = new ProblemDetails { Status = app.StatusCode, Title = app.Title, Detail = app.Detail };
            foreach (var (key, value) in app.Extensions) problem.Extensions[key] = value;
        }
        else
        {
            // Unexpected errors are logged in full, but the client only sees a generic message,
            // so internal details (table names, stack traces) never leak out.
            logger.LogError(exception, "Unhandled error");
            problem = new ProblemDetails { Status = 500, Title = "Something went wrong", Detail = "Please try again later." };
        }

        context.Response.StatusCode = problem.Status ?? 500;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem, Exception = exception });
    }
}
