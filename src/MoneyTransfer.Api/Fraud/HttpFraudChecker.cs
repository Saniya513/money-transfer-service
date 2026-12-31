using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Infrastructure;

namespace MoneyTransfer.Api.Fraud;

/// <summary>
/// Asks the Java Fraud Alert Service for a verdict over HTTP. If it is slow, down, or
/// answers with anything unexpected, the built-in C# rules answer instead, so customers can
/// always send money. Used only when FraudService:BaseUrl is set.
/// </summary>
public class HttpFraudChecker(
    HttpClient http,
    RuleBasedFraudChecker fallback,
    IOptions<FraudServiceOptions> options,
    ILogger<HttpFraudChecker> logger) : IFraudChecker
{
    public const string SourceName = "fraud-alert-service";
    public const string FallbackSourceName = "local-rules-fallback";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<FraudVerdict> CheckAsync(FraudCheckRequest request, CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));

            using var message = new HttpRequestMessage(HttpMethod.Post, "api/v1/fraud-checks")
            {
                Content = JsonContent.Create(request, options: Json)
            };
            AddHeaders(message, request.TransferId);

            using var response = await http.SendAsync(message, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Fraud service answered {(int)response.StatusCode}.");

            var body = await response.Content.ReadFromJsonAsync<RemoteVerdict>(Json, timeout.Token)
                ?? throw new JsonException("Empty response.");
            var reasons = body.Reasons?.Select(r => new FlagReason(r.Code, r.Message)).ToList() ?? [];
            return new FraudVerdict(body.Decision, reasons, SourceName);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or NotSupportedException)
        {
            if (ct.IsCancellationRequested) throw;
            logger.LogWarning(ex, "Fraud service unavailable for transfer {TransferId}; using built-in rules.", request.TransferId);
            return await fallback.CheckAsync(request, ct) with { Source = FallbackSourceName };
        }
    }

    public async Task ReportOutcomeAsync(Guid transferId, TransactionStatus status, DateTimeOffset decidedAt, CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
            using var message = new HttpRequestMessage(HttpMethod.Post, $"api/v1/fraud-checks/{transferId}/outcome")
            {
                Content = JsonContent.Create(new { status = status.ToString(), decidedAt }, options: Json)
            };
            AddHeaders(message, transferId);
            using var _ = await http.SendAsync(message, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogInformation(ex, "Could not report outcome of transfer {TransferId} to the fraud service.", transferId);
        }
    }

    private void AddHeaders(HttpRequestMessage message, Guid transferId)
    {
        if (!string.IsNullOrEmpty(options.Value.ApiKey))
            message.Headers.Add("X-Api-Key", options.Value.ApiKey);
        message.Headers.Add("X-Correlation-Id", transferId.ToString());
    }

    private record RemoteVerdict(Guid TransferId, FraudDecision Decision, int RiskScore, List<RemoteReason>? Reasons);
    private record RemoteReason(string Code, string Message);
}
