using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoneyTransfer.Api.Services;
using MoneyTransfer.Api.Contracts;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Tests.Infrastructure;

namespace MoneyTransfer.Tests.Integration;

public class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Register_then_login_then_me()
    {
        var email = TestApi.NewEmail();
        var client = factory.CreateClient();
        var register = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email.ToUpperInvariant(), TestApi.Password, "Pat Lee"));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestApi.Password));
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>(TestApi.Json))!;
        Assert.Equal(email, auth.User.Email); // stored in lower case
        Assert.Equal(UserRole.Customer, auth.User.Role);

        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.Token);
        var me = await client.GetFromJsonAsync<UserResponse>("/api/auth/me", TestApi.Json);
        Assert.Equal("Pat Lee", me!.FullName);
    }

    [Fact]
    public async Task Duplicate_email_is_refused()
    {
        var email = TestApi.NewEmail();
        await factory.RegisterCustomerAsync(email);
        var again = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, TestApi.Password, "Someone"));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Theory]
    [InlineData("Sh0rt!1", "at least 8 characters")]
    [InlineData("password12!", "a capital letter")]
    [InlineData("PASSWORD12!", "a lowercase letter")]
    [InlineData("Password1!", "at least 2 numbers")]
    [InlineData("Password12", "a special character")]
    [InlineData("12345678", "a capital letter")]
    public async Task Weak_passwords_are_refused_with_what_is_missing(string password, string missing)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest(TestApi.NewEmail(), password, "Someone"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(missing, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Demo1234!")]
    [InlineData("Maple#Tree42")]
    public async Task Strong_passwords_are_accepted(string password)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest(TestApi.NewEmail(), password, "Someone"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_user_made_before_the_new_rules_can_still_sign_in()
    {
        var email = TestApi.NewEmail();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AuthService>().CreateUserAsync(email, "oldpass1", "Old User", UserRole.Customer, default);
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "oldpass1"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_gets_401_and_is_audited()
    {
        var email = TestApi.NewEmail();
        await factory.RegisterCustomerAsync(email);
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "WrongPass1"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Email or password is incorrect.", await response.ReadDetailAsync());

        var failed = await factory.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.ActorEmail == email && a.Action == AuditActions.LoginFailed));
        Assert.Equal(1, failed);
    }

    [Fact]
    public async Task Unknown_email_gets_the_same_message_as_wrong_password()
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(TestApi.NewEmail(), "WhateverPass1"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Email or password is incorrect.", await response.ReadDetailAsync());
    }

    [Fact]
    public async Task Roles_are_enforced()
    {
        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/accounts")).StatusCode);

        var customer = await factory.RegisterCustomerAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/admin/transfers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/admin/audit-logs")).StatusCode);

        // Separation of duties: admins can't use customer money endpoints.
        var admin = await factory.CreateAdminAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/admin/transfers")).StatusCode);
    }

    [Fact]
    public async Task Tampered_token_is_refused()
    {
        var customer = await factory.RegisterCustomerAsync();
        var token = customer.DefaultRequestHeaders.Authorization!.Parameter!;
        customer.DefaultRequestHeaders.Authorization = new("Bearer", token[..^4] + "AAAA");
        Assert.Equal(HttpStatusCode.Unauthorized, (await customer.GetAsync("/api/accounts")).StatusCode);
    }
}
