using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moba.Api.Data;

namespace Moba.Api.Auth;

// "Authorization: Bearer <token>" -> the account of a live session, with the admin role if the account has it.
public class SessionAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    MobaDbContext db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Session";
    public const string SessionIdClaim = "sid";
    public const string AdminRole = "admin";
    // Endpoints that require this policy answer 403 to logged-in accounts that aren't admins.
    public const string AdminPolicy = "Admin";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers.Authorization;
        if (string.IsNullOrEmpty(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        string token = header["Bearer ".Length..].Trim();
        if (token.Length == 0) return AuthenticateResult.Fail("Empty token.");

        string hash = Tokens.Hash(token);
        var session = await db.Sessions.AsNoTracking()
            .Where(s => s.TokenHash == hash && s.ExpiresAt > DateTime.UtcNow)
            .Select(s => new { s.Id, s.AccountId, s.Account.IsAdmin })
            .FirstOrDefaultAsync(Context.RequestAborted);
        if (session == null) return AuthenticateResult.Fail("Unknown or expired session.");

        // Read on every request, so granting or removing admin applies right away, without logging in again.
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, session.AccountId.ToString()),
            new(SessionIdClaim, session.Id.ToString()),
        };
        if (session.IsAdmin) claims.Add(new Claim(ClaimTypes.Role, AdminRole));
        var identity = new ClaimsIdentity(claims, SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    // Logged in, but not allowed (an admin endpoint called by a player): 403 in the usual error shape.
    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        await Response.WriteAsJsonAsync(new ApiError("forbidden", "Only admins can do that."));
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid AccountId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static Guid SessionId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(SessionAuthHandler.SessionIdClaim)!);
}
