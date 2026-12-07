using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moba.Api.Auth;
using Moba.Api.Data;
using Moba.Api.Matches;
using Match = Moba.Api.Data.Match;

namespace Moba.Api.Admin;

// Read-only endpoints for the backoffice (you-are-not-prepared/moba-arpg-backoffice). Admins only:
//   GET /admin/overview?days=7                       totals, matches per day
//   GET /admin/players?search=&sort=&page=&pageSize= accounts
//   GET /admin/players/{id}                          one account: profile, stats, heroes, sessions, recent matches
//   GET /admin/matches?mode=&map=&hero=&source=&cheats=&accountId=&status=&page=&pageSize=
//   GET /admin/matches/{id}                          one match: every player's numbers and build
//   GET /admin/heroes?days=&mode=&includeBots=       per-hero picks, wins and averages
public static class AdminEndpoints
{
    const int DefaultPageSize = 25;
    const int MaxPageSize = 100;
    const int RecentMatches = 20;
    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    static readonly PlayerBuild EmptyBuild = new([], []);

    public static void MapAdminEndpoints(this WebApplication app)
    {
        RouteGroupBuilder admin = app.MapGroup("/admin")
            .RequireAuthorization(SessionAuthHandler.AdminPolicy)
            .WithTags("Admin");
        admin.MapGet("/overview", Overview).Produces<AdminOverviewResponse>();
        admin.MapGet("/players", Players).Produces<PageResponse<AdminPlayerRow>>();
        admin.MapGet("/players/{id:guid}", Player).Produces<AdminPlayerDetail>();
        admin.MapGet("/matches", Matches).Produces<PageResponse<AdminMatchRow>>();
        admin.MapGet("/matches/{id:guid}", MatchDetail).Produces<AdminMatchDetail>();
        admin.MapGet("/heroes", Heroes).Produces<AdminHeroesResponse>();
    }

    // ---------- Overview ----------

    static async Task<IResult> Overview(MobaDbContext db, int? days)
    {
        int range = Math.Clamp(days ?? 7, 1, 90);
        DateTime today = DateTime.UtcNow.Date;
        DateTime from = today.AddDays(-(range - 1));

        int players = await db.Accounts.CountAsync();
        int newPlayers = await db.Accounts.CountAsync(a => a.CreatedAt >= from);
        int activePlayers = await db.Accounts.CountAsync(a => a.LastLoginAt >= from);
        int matches = await db.Matches.CountAsync(m => m.EndedAt != null);
        var inRange = await db.Matches.AsNoTracking()
            .Where(m => m.EndedAt != null && m.StartedAt >= from)
            .Select(m => new { m.StartedAt, EndedAt = m.EndedAt!.Value, m.Mode, m.CheatsUsed })
            .ToListAsync();

        List<MatchesPerDay> perDay = Enumerable.Range(0, range).Select(i =>
        {
            DateTime day = from.AddDays(i);
            var onDay = inRange.Where(m => m.StartedAt.Date == day).ToList();
            return new MatchesPerDay(DateOnly.FromDateTime(day),
                onDay.Count(m => m.Mode == MatchMode.PvE), onDay.Count(m => m.Mode == MatchMode.PvP));
        }).ToList();
        int averageDuration = inRange.Count == 0 ? 0
            : (int)Math.Round(inRange.Average(m => (m.EndedAt - m.StartedAt).TotalSeconds));

        return Results.Ok(new AdminOverviewResponse(range, players, newPlayers, activePlayers,
            matches, inRange.Count, inRange.Count(m => m.CheatsUsed), averageDuration, perDay));
    }

    // ---------- Players ----------

    // sort: "newest" (default, by sign-up), "lastLogin" or "username".
    static async Task<IResult> Players(MobaDbContext db, string? search, string? sort, int? page, int? pageSize)
    {
        IQueryable<Account> query = db.Accounts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string s = search.Trim().ToLowerInvariant();
            query = query.Where(a => a.NormalizedUsername.Contains(s) || a.NormalizedEmail.Contains(s));
        }
        IOrderedQueryable<Account>? ordered = (sort ?? "newest") switch
        {
            "newest" => query.OrderByDescending(a => a.CreatedAt),
            // Accounts that never logged in last (PostgreSQL would put NULLs first when sorting descending).
            "lastLogin" => query.OrderByDescending(a => a.LastLoginAt != null).ThenByDescending(a => a.LastLoginAt),
            "username" => query.OrderBy(a => a.NormalizedUsername),
            _ => null,
        };
        if (ordered == null) return Invalid("Sort by newest, lastLogin or username.");

        (int p, int size) = Paging(page, pageSize);
        int total = await query.CountAsync();
        List<AdminPlayerRow> items = await ordered.ThenBy(a => a.Id)
            .Skip((p - 1) * size).Take(size)
            .Select(a => new AdminPlayerRow(
                a.Id, a.Username, a.Email,
                a.Profile != null ? a.Profile.Level : 1,
                a.Profile != null ? a.Profile.Mmr : 1000,
                a.IsAdmin, a.CreatedAt, a.LastLoginAt,
                db.MatchPlayers.Count(mp => mp.AccountId == a.Id && mp.Match.EndedAt != null)))
            .ToListAsync();
        return Results.Ok(new PageResponse<AdminPlayerRow>(items, total, p, size));
    }

    static async Task<IResult> Player(Guid id, MobaDbContext db)
    {
        Account? account = await db.Accounts.AsNoTracking().Include(a => a.Profile).FirstOrDefaultAsync(a => a.Id == id);
        if (account == null) return NotFound("Player not found.");

        var rows = await db.MatchPlayers.AsNoTracking()
            .Where(p => p.AccountId == id && p.Match.EndedAt != null)
            .Select(p => new
            {
                p.HeroId, Won = p.Team == p.Match.WinnerTeam, p.Match.CheatsUsed,
                p.Kills, p.Deaths, p.Assists, p.CreepScore,
            })
            .ToListAsync();
        var counted = rows.Where(r => !r.CheatsUsed).ToList();
        int wins = counted.Count(r => r.Won);
        var stats = new AdminPlayerStats(counted.Count, wins, counted.Count - wins,
            counted.Sum(r => r.Kills), counted.Sum(r => r.Deaths), counted.Sum(r => r.Assists),
            counted.Sum(r => r.CreepScore), rows.Count - counted.Count);
        List<HeroStats> heroes = counted.GroupBy(r => r.HeroId)
            .Select(g => new HeroStats(g.Key, g.Count(), g.Count(r => r.Won)))
            .OrderByDescending(h => h.Matches).ThenBy(h => h.HeroId)
            .ToList();

        List<AdminSession> sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.AccountId == id && s.ExpiresAt > DateTime.UtcNow)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new AdminSession(s.Id, s.CreatedAt, s.ExpiresAt))
            .ToListAsync();

        var recent = await db.MatchPlayers.AsNoTracking()
            .Where(p => p.AccountId == id && p.Match.EndedAt != null)
            .OrderByDescending(p => p.Match.StartedAt)
            .Take(RecentMatches)
            .Select(p => new
            {
                p.MatchId, p.Match.Mode, p.Match.MapLayout, Server = p.Match.CreatedById == null,
                p.Match.StartedAt, EndedAt = p.Match.EndedAt!.Value, Won = p.Team == p.Match.WinnerTeam,
                p.Match.CheatsUsed, p.HeroId, p.Level, p.Kills, p.Deaths, p.Assists, p.CreepScore,
            })
            .ToListAsync();
        List<AdminPlayerMatch> recentMatches = recent.Select(m => new AdminPlayerMatch(
            m.MatchId, m.Mode.ToString(), m.MapLayout, m.Server ? "server" : "client", m.StartedAt,
            (int)(m.EndedAt - m.StartedAt).TotalSeconds, m.Won, m.CheatsUsed, m.HeroId,
            m.Level, m.Kills, m.Deaths, m.Assists, m.CreepScore)).ToList();

        PlayerProfile? profile = account.Profile;
        return Results.Ok(new AdminPlayerDetail(
            account.Id, account.Username, account.Email, account.IsAdmin, account.CreatedAt, account.LastLoginAt,
            profile?.Level ?? 1, profile?.Xp ?? 0, profile?.Mmr ?? 1000,
            stats, heroes, sessions, recentMatches));
    }

    // ---------- Matches ----------

    // source: "server" or "client". status: "finished" (default), "unfinished" or "all".
    static async Task<IResult> Matches(MobaDbContext db, string? mode, string? map, string? hero, string? source,
        bool? cheats, Guid? accountId, string? status, int? page, int? pageSize)
    {
        IQueryable<Match> query = db.Matches.AsNoTracking();
        switch (status ?? "finished")
        {
            case "finished": query = query.Where(m => m.EndedAt != null); break;
            case "unfinished": query = query.Where(m => m.EndedAt == null); break;
            case "all": break;
            default: return Invalid("Status is finished, unfinished or all.");
        }
        if (mode != null)
        {
            if (!Enum.TryParse(mode, ignoreCase: true, out MatchMode m) || !Enum.IsDefined(m)) return Invalid("Unknown match mode.");
            query = query.Where(x => x.Mode == m);
        }
        if (source != null)
        {
            if (source == "server") query = query.Where(m => m.CreatedById == null);
            else if (source == "client") query = query.Where(m => m.CreatedById != null);
            else return Invalid("Source is server or client.");
        }
        if (!string.IsNullOrWhiteSpace(map)) query = query.Where(m => m.MapLayout == map);
        if (!string.IsNullOrWhiteSpace(hero)) query = query.Where(m => m.Players.Any(p => p.HeroId == hero));
        if (cheats != null) query = query.Where(m => m.CheatsUsed == cheats);
        if (accountId != null) query = query.Where(m => m.Players.Any(p => p.AccountId == accountId));

        (int p, int size) = Paging(page, pageSize);
        int total = await query.CountAsync();
        List<Match> matches = await query
            .OrderByDescending(m => m.StartedAt).ThenBy(m => m.Id)
            .Skip((p - 1) * size).Take(size)
            .Include(m => m.Players).ThenInclude(pl => pl.Account)
            .AsSplitQuery()
            .ToListAsync();

        List<AdminMatchRow> items = matches.Select(m => new AdminMatchRow(
            m.Id, m.Mode.ToString(), m.MapLayout, SourceOf(m), m.StartedAt, m.EndedAt != null,
            DurationOf(m), m.WinnerTeam?.ToString() ?? "", m.CheatsUsed, m.Players.Count(pl => pl.IsBot),
            m.Players.OrderBy(pl => pl.Slot).Select(pl => new AdminMatchRowPlayer(
                pl.Slot, pl.Team.ToString(), pl.HeroId, pl.IsBot, pl.AccountId, pl.Account?.Username)).ToList()
        )).ToList();
        return Results.Ok(new PageResponse<AdminMatchRow>(items, total, p, size));
    }

    static async Task<IResult> MatchDetail(Guid id, MobaDbContext db)
    {
        Match? m = await db.Matches.AsNoTracking()
            .Include(x => x.CreatedBy)
            .Include(x => x.Players).ThenInclude(pl => pl.Account)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id);
        if (m == null) return NotFound("Match not found.");

        List<AdminMatchPlayer> players = m.Players.OrderBy(pl => pl.Slot).Select(pl => new AdminMatchPlayer(
            pl.Slot, pl.Team.ToString(), pl.HeroId, pl.IsBot, pl.AccountId, pl.Account?.Username,
            pl.Level, pl.Kills, pl.Deaths, pl.Assists, pl.CreepScore,
            pl.Build != null, pl.HeroDamage, pl.TotalDamage, pl.DamageTaken,
            pl.Build != null ? JsonSerializer.Deserialize<PlayerBuild>(pl.Build, JsonOptions)! : EmptyBuild)).ToList();

        return Results.Ok(new AdminMatchDetail(
            m.Id, m.Mode.ToString(), m.MapLayout, SourceOf(m), m.StartedAt, m.EndedAt, DurationOf(m),
            m.WinnerTeam?.ToString() ?? "", m.CheatsUsed, m.CreatedById, m.CreatedBy?.Username, players));
    }

    // ---------- Heroes ----------

    // Finished matches without cheats. days: leave out for all time (else 1-365). Bots are left out unless includeBots.
    static async Task<IResult> Heroes(MobaDbContext db, int? days, string? mode, bool? includeBots)
    {
        IQueryable<Match> matches = db.Matches.AsNoTracking().Where(m => m.EndedAt != null && !m.CheatsUsed);
        int? range = days == null ? null : Math.Clamp(days.Value, 1, 365);
        if (range != null)
        {
            DateTime from = DateTime.UtcNow.Date.AddDays(-(range.Value - 1));
            matches = matches.Where(m => m.StartedAt >= from);
        }
        if (mode != null)
        {
            if (!Enum.TryParse(mode, ignoreCase: true, out MatchMode md) || !Enum.IsDefined(md)) return Invalid("Unknown match mode.");
            matches = matches.Where(m => m.Mode == md);
        }

        bool bots = includeBots ?? false;
        var rows = await matches.SelectMany(m => m.Players)
            .Where(p => bots || !p.IsBot)
            .Select(p => new
            {
                p.HeroId, Won = p.Team == p.Match.WinnerTeam,
                p.Kills, p.Deaths, p.Assists, p.CreepScore, p.HeroDamage,
            })
            .ToListAsync();

        List<AdminHeroStats> heroes = rows.GroupBy(r => r.HeroId).Select(g =>
        {
            int picks = g.Count(), wins = g.Count(r => r.Won);
            return new AdminHeroStats(g.Key, picks, wins, Round((double)wins / picks),
                Round(g.Average(r => r.Kills)), Round(g.Average(r => r.Deaths)), Round(g.Average(r => r.Assists)),
                Round(g.Average(r => r.CreepScore)), Math.Round(g.Average(r => r.HeroDamage)));
        }).OrderByDescending(h => h.Picks).ThenBy(h => h.HeroId).ToList();

        return Results.Ok(new AdminHeroesResponse(range, await matches.CountAsync(), heroes));
    }

    // ---------- Helpers ----------

    static (int Page, int Size) Paging(int? page, int? pageSize) =>
        (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize));

    // A client match whose account was deleted loses its creator too, so it shows as "server"; rare enough to accept.
    static string SourceOf(Match m) => m.CreatedById == null ? "server" : "client";

    static int DurationOf(Match m) => m.EndedAt == null ? 0 : (int)(m.EndedAt.Value - m.StartedAt).TotalSeconds;

    static double Round(double value) => Math.Round(value, 2);

    static IResult Invalid(string message) => Results.BadRequest(new ApiError("invalid_input", message));

    static IResult NotFound(string message) => Results.NotFound(new ApiError("not_found", message));
}
