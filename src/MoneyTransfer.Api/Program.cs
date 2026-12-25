using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using MoneyTransfer.Api.Data;
using MoneyTransfer.Api.Domain;
using MoneyTransfer.Api.Fraud;
using MoneyTransfer.Api.Infrastructure;
using MoneyTransfer.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------- Settings ----------
builder.Services.Configure<LimitsOptions>(config.GetSection(LimitsOptions.Section));
builder.Services.Configure<FraudOptions>(config.GetSection(FraudOptions.Section));
builder.Services.Configure<FraudServiceOptions>(config.GetSection(FraudServiceOptions.Section));

var jwt = config.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.SigningKey))
{
    // The signing key must come from configuration (an environment variable or user secrets), never the code.
    // For local development only, make a random one; logins then reset when the app restarts.
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Set Jwt__SigningKey (at least 32 characters) before starting the app.");
    jwt.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
}
if (jwt.SigningKey.Length < 32)
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters.");
builder.Services.Configure<JwtOptions>(o =>
{
    o.Issuer = jwt.Issuer; o.Audience = jwt.Audience; o.SigningKey = jwt.SigningKey; o.LifetimeMinutes = jwt.LifetimeMinutes;
});

// ---------- Database ----------
// Hosts such as Render give a DATABASE_URL like postgres://user:pass@host:5432/db; Npgsql needs key=value form.
var connectionString = DatabaseUrl.ToConnectionString(config["DATABASE_URL"]) ?? config.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Set ConnectionStrings__Default (or DATABASE_URL) to a PostgreSQL connection string.");
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());

// ---------- App services ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<AuditLogger>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<TransferService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<DemoSeeder>();

// Fraud checks: the built-in C# rules, or the Java Fraud Alert Service with the C# rules as backup.
builder.Services.AddScoped<RuleBasedFraudChecker>();
var fraudServiceUrl = config[$"{FraudServiceOptions.Section}:BaseUrl"];
if (string.IsNullOrWhiteSpace(fraudServiceUrl))
{
    builder.Services.AddScoped<IFraudChecker>(sp => sp.GetRequiredService<RuleBasedFraudChecker>());
}
else
{
    builder.Services.AddHttpClient<HttpFraudChecker>(c => c.BaseAddress = new Uri(fraudServiceUrl.TrimEnd('/') + "/"));
    builder.Services.AddScoped<IFraudChecker>(sp => sp.GetRequiredService<HttpFraudChecker>());
}

// ---------- Login (JWT) ----------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false; // keep claim names as written: "sub", "role", "email"
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            NameClaimType = "name",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization();

// ---------- Rate limit for login and register ----------
var authPermits = config.GetValue("RateLimiting:AuthPermitsPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(RateLimits.Auth, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermits, Window = TimeSpan.FromMinutes(1) }));
});

// ---------- Web API ----------
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Money Transfer Service", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the token from /api/auth/login.",
    });
    c.AddSecurityRequirement(doc => new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] });
    var xml = Path.Combine(AppContext.BaseDirectory, "MoneyTransfer.Api.xml");
    if (File.Exists(xml)) c.IncludeXmlComments(xml);
});

var app = builder.Build();

// ---------- Startup: database migrations and demo data ----------
if (config.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    if (config.GetValue("Demo:Seed", false))
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
}

// ---------- Request pipeline ----------
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSwagger();
app.UseSwaggerUI(c => c.DocumentTitle = "Money Transfer Service API");
app.UseDefaultFiles();
app.UseStaticFiles(); // the built React app, when it is copied into wwwroot (see Dockerfile)
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapHealthChecks("/health");
app.MapFallbackToFile("index.html"); // React routes such as /accounts/123

app.Run();

public partial class Program; // lets the integration tests start the app
