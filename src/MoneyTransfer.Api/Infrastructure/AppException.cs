namespace MoneyTransfer.Api.Infrastructure;

/// <summary>
/// An expected failure, such as "not enough money" or "account not found".
/// The exception handler turns it into a standard Problem Details response.
/// </summary>
public class AppException(int statusCode, string title, string? detail = null) : Exception(detail ?? title)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public Dictionary<string, object?> Extensions { get; } = [];

    public static AppException BadRequest(string detail) => new(StatusCodes.Status400BadRequest, "Invalid request", detail);
    public static AppException NotFound(string detail) => new(StatusCodes.Status404NotFound, "Not found", detail);
    public static AppException Conflict(string detail) => new(StatusCodes.Status409Conflict, "Conflict", detail);
    public static AppException Unauthorized(string detail) => new(StatusCodes.Status401Unauthorized, "Unauthorized", detail);
}
