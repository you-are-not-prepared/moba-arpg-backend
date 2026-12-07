using Moba.Api.Matches;

namespace Moba.Api.Admin;

// JSON bodies of the admin endpoints (camelCase on the wire). Only the backoffice reads these, so unlike the
// game's contracts they don't have to stay flat for Unity's JsonUtility.

// One page of a list. `Page` starts at 1.
public record PageResponse<T>(List<T> Items, int Total, int Page, int PageSize);

// ---------- Overview ----------

// `Days` is the range the "in range" numbers and the chart cover, ending today (UTC).
public record AdminOverviewResponse(
    int Days,
    int Players, int NewPlayers, int ActivePlayers,
    int Matches, int MatchesInRange, int CheatMatchesInRange, int AverageDurationSeconds,
    List<MatchesPerDay> MatchesPerDay);

// Finished matches started on that day (UTC), by mode.
public record MatchesPerDay(DateOnly Day, int PvE, int PvP);

// ---------- Players ----------

public record AdminPlayerRow(
    Guid AccountId, string Username, string Email, int Level, int Mmr, bool IsAdmin,
    DateTime CreatedAt, DateTime? LastLoginAt, int Matches);

public record AdminPlayerDetail(
    Guid AccountId, string Username, string Email, bool IsAdmin, DateTime CreatedAt, DateTime? LastLoginAt,
    int Level, int Xp, int Mmr,
    AdminPlayerStats Stats, List<HeroStats> Heroes, List<AdminSession> Sessions, List<AdminPlayerMatch> RecentMatches);

// Totals over finished matches without cheats; `CheatMatches` counts the ones left out.
public record AdminPlayerStats(
    int Matches, int Wins, int Losses, int Kills, int Deaths, int Assists, int CreepScore, int CheatMatches);

// A logged-in device (never the token itself).
public record AdminSession(Guid SessionId, DateTime CreatedAt, DateTime ExpiresAt);

// One finished match from this player's point of view.
public record AdminPlayerMatch(
    Guid MatchId, string Mode, string MapLayout, string Source, DateTime StartedAt, int DurationSeconds,
    bool Won, bool CheatsUsed, string HeroId, int Level, int Kills, int Deaths, int Assists, int CreepScore);

// ---------- Matches ----------

// `Source`: "server" (recorded by a game server) or "client" (reported by the game client, offline PvE).
// Unfinished matches (started, never reported) have `DurationSeconds` 0 and an empty `WinnerTeam`.
public record AdminMatchRow(
    Guid MatchId, string Mode, string MapLayout, string Source, DateTime StartedAt, bool Finished,
    int DurationSeconds, string WinnerTeam, bool CheatsUsed, int Bots, List<AdminMatchRowPlayer> Players);

public record AdminMatchRowPlayer(int Slot, string Team, string HeroId, bool IsBot, Guid? AccountId, string? Username);

public record AdminMatchDetail(
    Guid MatchId, string Mode, string MapLayout, string Source, DateTime StartedAt, DateTime? EndedAt,
    int DurationSeconds, string WinnerTeam, bool CheatsUsed, Guid? CreatedById, string? CreatedBy,
    List<AdminMatchPlayer> Players);

// `HasDetails` is false for matches recorded before damage and builds were tracked.
public record AdminMatchPlayer(
    int Slot, string Team, string HeroId, bool IsBot, Guid? AccountId, string? Username,
    int Level, int Kills, int Deaths, int Assists, int CreepScore,
    bool HasDetails, int HeroDamage, int TotalDamage, int DamageTaken, PlayerBuild Build);

// ---------- Heroes ----------

// `Matches` is how many finished matches the numbers cover (for pick rates). `Days` is null for all time.
public record AdminHeroesResponse(int? Days, int Matches, List<AdminHeroStats> Heroes);

// Per hero, over the players that played it: wins, win rate (0-1) and averages per match.
public record AdminHeroStats(
    string HeroId, int Picks, int Wins, double WinRate,
    double AvgKills, double AvgDeaths, double AvgAssists, double AvgCreepScore, double AvgHeroDamage);
