using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Moba.Api;
using Moba.Api.Admin;
using Moba.Api.Auth;
using Moba.Api.Data;
using Moba.Api.Matches;

var builder = WebApplication.CreateBuilder(args);

string connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Missing connection string 'ConnectionStrings:Default'.");
builder.Services.AddDbContext<MobaDbContext>(options =>
    options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());

// Passwords: ASP.NET Core Identity's hasher (PBKDF2 with a per-password salt), without the rest of Identity.
builder.Services.AddSingleton<IPasswordHasher<Account>, PasswordHasher<Account>>();

builder.Services.AddAuthentication(SessionAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthHandler>(SessionAuthHandler.SchemeName, null);
builder.Services.AddAuthorization(options =>
    options.AddPolicy(SessionAuthHandler.AdminPolicy, policy => policy.RequireRole(SessionAuthHandler.AdminRole)));
builder.Services.AddApiDocs();

// The backoffice runs in the browser on another address, so the API has to allow it (CORS).
// Allowed addresses come from config "Backoffice:Origins" (env Backoffice__Origins__0, ...); none = no browser access.
string[] backofficeOrigins = builder.Configuration.GetSection("Backoffice:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(backofficeOrigins).AllowAnyHeader().AllowAnyMethod()));

// Login and registration: at most 10 attempts per minute per IP address (slows down password guessing).
// Behind a reverse proxy (phase 4) the client IP must come from forwarded headers, or everyone shares one limit.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AccountEndpoints.AuthRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.OnRejected = async (context, token) =>
        await context.HttpContext.Response.WriteAsJsonAsync(
            new ApiError("rate_limited", "Too many attempts. Wait a minute and try again."), token);
});

var app = builder.Build();

// Bring the database schema up to date on startup (creates the tables on first run).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MobaDbContext>();
    db.Database.Migrate();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapApiDocs();

app.MapGet("/", () => Results.Ok(new { service = "moba-api", status = "running" })).WithTags("Status");

// Liveness + database check, for us and later for the server's monitoring.
app.MapGet("/health", async (MobaDbContext db) =>
{
    bool database = await db.Database.CanConnectAsync();
    return database
        ? Results.Ok(new { status = "ok", database = "ok" })
        : Results.Json(new { status = "degraded", database = "unreachable" }, statusCode: 503);
}).WithTags("Status");

app.MapAccountEndpoints();
app.MapMatchEndpoints();
app.MapGameServerEndpoints();
app.MapAdminEndpoints();

app.Run();
