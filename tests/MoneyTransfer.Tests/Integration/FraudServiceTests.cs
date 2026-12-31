using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Fraud;
using MoneyTransfer.Api.Infrastructure;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

/// <summary>
/// Checks the connection to the Java Fraud Alert Service (project 2) using a fake HTTP server,
/// including the backup path when that service is broken or slow.
/// </summary>
public class FraudServiceTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private sealed class FakeFraudService(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            return await respond(request).WaitAsync(ct);
        }
    }

    private HttpClient CustomerClientWith(FakeFraudService fake, out ApiFactory app)
    {
        var configured = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddScoped<IFraudChecker>(sp => new HttpFraudChecker(
                new HttpClient(fake) { BaseAddress = new Uri("http://fraud.test/") },
                sp.GetRequiredService<RuleBasedFraudChecker>(),
                Options.Create(new FraudServiceOptions { ApiKey = "test-key", TimeoutSeconds = 1 }),
                NullLogger<HttpFraudChecker>.Instance))));
        app = factory;
        return configured.CreateClient();
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private async Task<(HttpClient Alice, Guid From, string ToNumber)> SetUpAsync(HttpClient alice)
    {
        var auth = await factory.RegisterCustomerAsync();
        alice.DefaultRequestHeaders.Authorization = auth.DefaultRequestHeaders.Authorization;
        var from = await alice.OpenAccountAsync(deposit: 1_000);
        var to = await (await factory.RegisterCustomerAsync()).OpenAccountAsync();
        return (alice, from.Id, to.AccountNumber);
    }

    [Fact]
    public async Task Remote_hold_is_used_and_request_matches_the_agreed_format()
    {
        var fake = new FakeFraudService(_ => Task.FromResult(Json("""
            {"transferId":"00000000-0000-0000-0000-000000000000","decision":"Hold","riskScore":80,
             "reasons":[{"code":"JUST_UNDER_LIMIT","message":"Amount sits just under a review threshold."}],
             "ruleSetVersion":"1","checkedAt":"2026-01-01T00:00:00Z"}
            """)));
        var (alice, from, to) = await SetUpAsync(CustomerClientWith(fake, out _));

        var t = await (await alice.TransferAsync(from, to, 99m)).ReadTransactionAsync();

        Assert.Equal(TransactionStatus.OnHold, t.Status);
        Assert.Equal("JUST_UNDER_LIMIT", Assert.Single(t.FlagReasons).Code);
        Assert.Equal(HttpFraudChecker.SourceName, await CheckedByAsync(t.Id));

        var request = Assert.Single(fake.Requests);
        Assert.Equal("http://fraud.test/api/v1/fraud-checks", request.RequestUri!.ToString());
        Assert.Equal("test-key", request.Headers.GetValues("X-Api-Key").Single());
        Assert.Equal(t.Id.ToString(), request.Headers.GetValues("X-Correlation-Id").Single());

        using var body = JsonDocument.Parse(fake.Bodies.Single());
        var root = body.RootElement;
        Assert.Equal(t.Id, root.GetProperty("transferId").GetGuid());
        Assert.Equal(from, root.GetProperty("fromAccountId").GetGuid());
        Assert.Equal(99m, root.GetProperty("amount").GetDecimal());
        Assert.Equal("CAD", root.GetProperty("currency").GetString());
        foreach (var field in new[] { "toAccountId", "senderUserId", "requestedAt", "fromAccountOpenedAt" })
            Assert.True(root.TryGetProperty(field, out _), $"missing {field}");
    }

    [Fact]
    public async Task Remote_reject_rejects_the_transfer()
    {
        var fake = new FakeFraudService(_ => Task.FromResult(Json("""{"decision":"Reject","riskScore":99,"reasons":[{"code":"NEW_ACCOUNT_BIG_SEND","message":"Too much from a new account."}]}""")));
        var (alice, from, to) = await SetUpAsync(CustomerClientWith(fake, out _));

        var response = await alice.TransferAsync(from, to, 50m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(1_000m, (await alice.GetAccountAsync(from)).Balance);
    }

    [Fact]
    public async Task Server_error_falls_back_to_built_in_rules()
    {
        var fake = new FakeFraudService(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var (alice, from, to) = await SetUpAsync(CustomerClientWith(fake, out _));

        var t = await (await alice.TransferAsync(from, to, 25m)).ReadTransactionAsync();
        Assert.Equal(TransactionStatus.Completed, t.Status);
        Assert.Single(fake.Requests);
        Assert.Equal(HttpFraudChecker.FallbackSourceName, await CheckedByAsync(t.Id));
    }

    private Task<string?> CheckedByAsync(Guid transferId) =>
        factory.WithDbAsync(db => db.Transactions.Where(x => x.Id == transferId).Select(x => x.CheckedBy).SingleAsync());

    [Fact]
    public async Task Slow_service_times_out_and_falls_back_to_built_in_rules()
    {
        var fake = new FakeFraudService(async _ => { await Task.Delay(TimeSpan.FromSeconds(5)); return Json("""{"decision":"Hold"}"""); });
        var (alice, from, to) = await SetUpAsync(CustomerClientWith(fake, out _));

        var started = DateTime.UtcNow;
        var t = await (await alice.TransferAsync(from, to, 25m)).ReadTransactionAsync();
        Assert.Equal(TransactionStatus.Completed, t.Status);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(4), "should give up after the 1 second timeout");
    }

    [Fact]
    public async Task Garbage_response_falls_back_to_built_in_rules()
    {
        var fake = new FakeFraudService(_ => Task.FromResult(Json("not json")));
        var (alice, from, to) = await SetUpAsync(CustomerClientWith(fake, out _));
        Assert.Equal(TransactionStatus.Completed, (await (await alice.TransferAsync(from, to, 25m)).ReadTransactionAsync()).Status);
    }
}
