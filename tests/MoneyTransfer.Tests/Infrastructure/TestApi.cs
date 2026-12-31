using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Services;

namespace MoneyTransfer.Tests.Infrastructure;

/// <summary>Small helpers so tests read like the steps a user would take.</summary>
public static class TestApi
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public const string Password = "Passw0rd!42";

    public static string NewEmail(string name = "user") => $"{name}-{Guid.NewGuid():N}@example.com";

    public static async Task<HttpClient> RegisterCustomerAsync(this ApiFactory factory, string? email = null)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email ?? NewEmail(), Password, "Test Customer"));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>(Json))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    public static async Task<HttpClient> CreateAdminAsync(this ApiFactory factory)
    {
        var email = NewEmail("admin");
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AuthService>().CreateUserAsync(email, Password, "Test Admin", UserRole.Admin, default);

        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>(Json))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    public static async Task<AccountResponse> OpenAccountAsync(this HttpClient client, decimal deposit = 0, AccountType type = AccountType.Chequing)
    {
        var response = await client.OpenAccountRequestAsync(type);
        response.EnsureSuccessStatusCode();
        var account = (await response.Content.ReadFromJsonAsync<AccountResponse>(Json))!;
        if (deposit > 0)
        {
            // Deposits are capped per request, so large balances are built from several deposits.
            for (var left = deposit; left > 0; left -= 10_000m)
                (await client.DepositAsync(account.Id, Math.Min(left, 10_000m))).EnsureSuccessStatusCode();
            account = await client.GetAccountAsync(account.Id);
        }
        return account;
    }

    public static Task<HttpResponseMessage> OpenAccountRequestAsync(this HttpClient client, AccountType type = AccountType.Chequing, string? key = null) =>
        client.SendJsonAsync(HttpMethod.Post, "/api/accounts", new OpenAccountRequest(type), key ?? Guid.NewGuid().ToString());

    public static Task<HttpResponseMessage> CloseAccountAsync(this HttpClient client, Guid id) =>
        client.PostAsync($"/api/accounts/{id}/close", null);

    public static async Task<AccountResponse> GetAccountAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<AccountResponse>($"/api/accounts/{id}", Json))!;

    public static Task<HttpResponseMessage> DepositAsync(this HttpClient client, Guid accountId, decimal amount, string? key = null) =>
        client.SendJsonAsync(HttpMethod.Post, $"/api/accounts/{accountId}/deposits", new DepositRequest(amount, null), key ?? Guid.NewGuid().ToString());

    public static Task<HttpResponseMessage> TransferAsync(this HttpClient client, Guid from, string toNumber, decimal amount, string? key = null, string? description = null) =>
        client.SendJsonAsync(HttpMethod.Post, "/api/transfers", new TransferRequest(from, toNumber, amount, description), key ?? Guid.NewGuid().ToString());

    public static async Task<HttpResponseMessage> SendJsonAsync(this HttpClient client, HttpMethod method, string url, object body, string? idempotencyKey)
    {
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: Json) };
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return await client.SendAsync(request);
    }

    public static async Task<TransactionResponse> ReadTransactionAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        // A rejection comes back as Problem Details with the saved transaction inside it.
        var element = doc.RootElement.TryGetProperty("transaction", out var inner) ? inner : doc.RootElement;
        return element.Deserialize<TransactionResponse>(Json)!;
    }

    public static async Task<string?> ReadDetailAsync(this HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.TryGetProperty("detail", out var d) ? d.GetString() : null;
    }
}
