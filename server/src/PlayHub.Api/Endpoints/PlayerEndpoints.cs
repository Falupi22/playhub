using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PlayHub.Api.Auth;
using PlayHub.Api.Data;
using PlayHub.Api.Rooms;

namespace PlayHub.Api.Endpoints;

public sealed record UpdateProfileRequest(string DisplayName);
public sealed record SetUsernameRequest(string Username);

public sealed record GameStats(string GameType, int Played, int Wins, int Losses, int Draws, int Podiums, double WinRate, DateTimeOffset? LastPlayedAt);

public sealed record GameLogParticipant(Guid UserId, string DisplayName, int Placement, ParticipantResult Result, int Score);

public sealed record GameLogEntry(Guid Id, string GameType, string RoomCode, string? RoomName, DateTimeOffset StartedAt, DateTimeOffset EndedAt, string SettingsJson, int BotCount, IReadOnlyList<GameLogParticipant> Participants);

public sealed record LeaderboardEntry(int Rank, Guid UserId, string DisplayName, int Wins, int Played, int Podiums, double WinRate);

public static class PlayerEndpoints
{
    public const string DeletedName = "Deleted player";

    public static void MapPlayerEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/me", async (HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var id = http.User.GetUserId();
            var user = await db.Users.AsNoTracking().Where(u => u.Id == id)
                .Select(u => new { u.Id, u.DisplayName, u.Username, u.Email, u.AvatarUrl, role = u.Role.ToString(), u.CreatedAt, providers = u.Logins.Select(l => l.Provider) })
                .FirstOrDefaultAsync(ct);
            return user is null ? Results.Unauthorized() : Results.Ok(user);
        });

        api.MapPatch("/me", async (UpdateProfileRequest request, HttpContext http, AppDbContext db, UserService users, CancellationToken ct) =>
        {
            var name = RoomService.CleanText(request.DisplayName, UserService.MaxNameLength);
            if (name.Length < UserService.MinNameLength)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["displayName"] = [$"Use {UserService.MinNameLength}-{UserService.MaxNameLength} characters."] });
            var id = http.User.GetUserId();
            var user = await db.Users.FirstAsync(u => u.Id == id, ct);
            user.DisplayName = name;
            user.NormalizedName = UserService.NormalizeName(name);
            await db.SaveChangesAsync(ct);
            users.Invalidate(id);
            await http.SignInAsync(AuthSetup.AppCookie, UserService.CreatePrincipal(user.Id, user.DisplayName, user.Role));
            return Results.NoContent();
        });

        // The unique @username. Checked live while typing, then claimed; the unique index settles races.
        api.MapGet("/usernames/{name}", async (string name, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var wanted = Usernames.Normalize(name);
            if (Usernames.Problem(wanted) is { } problem) return Results.Ok(new { username = wanted, available = false, reason = problem });
            var me = http.User.GetUserId();
            var taken = await db.Users.AnyAsync(u => u.Username == wanted && u.Id != me, ct);
            return Results.Ok(new { username = wanted, available = !taken, reason = taken ? Usernames.TakenMessage(wanted) : null });
        });

        api.MapPut("/me/username", async (SetUsernameRequest request, HttpContext http, AppDbContext db, UserService users, CancellationToken ct) =>
        {
            var wanted = Usernames.Normalize(request.Username);
            if (Usernames.Problem(wanted) is { } problem)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["username"] = [problem] });
            var id = http.User.GetUserId();
            var user = await db.Users.FirstAsync(u => u.Id == id, ct);
            if (user.Username == wanted) return Results.Ok(new { username = wanted });
            if (await db.Users.AnyAsync(u => u.Username == wanted && u.Id != id, ct))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["username"] = [Usernames.TakenMessage(wanted)] });
            user.Username = wanted;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["username"] = [Usernames.TakenMessage(wanted)] });
            }
            users.Invalidate(id);
            return Results.Ok(new { username = wanted });
        });

        // Right to erasure: personal data is wiped, game history stays (anonymized) so other players' results remain correct.
        api.MapDelete("/me", async (HttpContext http, AppDbContext db, UserService users, RoomService rooms, ConnectionRegistry connections, CancellationToken ct) =>
        {
            var id = http.User.GetUserId();
            var user = await db.Users.Include(u => u.Logins).FirstAsync(u => u.Id == id, ct);
            user.DisplayName = DeletedName;
            user.NormalizedName = null;
            user.Username = null;
            user.Email = null;
            user.NormalizedEmail = null;
            user.AvatarUrl = null;
            user.DeletedAt = DateTimeOffset.UtcNow;
            db.UserLogins.RemoveRange(user.Logins);
            db.AuditLogs.Add(new AuditLog { ActorUserId = id, TargetUserId = id, Action = "account.delete" });
            await db.SaveChangesAsync(ct);
            // AI log entries caused by this player can contain their chat text; remove them with their ratings.
            await db.AiFeedback.Where(f => f.UserId == id).ExecuteDeleteAsync(ct);
            await db.AiInteractions.Where(a => a.UserId == id).ExecuteDeleteAsync(ct);
            // Social data: leave every party (passing leadership on), drop friendships and the player's messages.
            var social = http.RequestServices.GetRequiredService<PlayHub.Api.Social.SocialService>();
            foreach (var partyId in await db.PartyMembers.Where(m => m.UserId == id).Select(m => m.PartyId).ToListAsync(ct))
                await social.RemovePartyMemberAsync(id, partyId, id, ct);
            await db.PartyMessages.Where(m => m.UserId == id).ExecuteDeleteAsync(ct);
            await db.DirectMessages.Where(m => m.FromId == id || m.ToId == id).ExecuteDeleteAsync(ct);
            var friendIds = await db.Friendships.Where(f => f.RequesterId == id || f.AddresseeId == id)
                .Select(f => f.RequesterId == id ? f.AddresseeId : f.RequesterId).ToListAsync(ct);
            await db.Friendships.Where(f => f.RequesterId == id || f.AddresseeId == id).ExecuteDeleteAsync(ct);
            await db.ContactMessages.Where(m => m.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, (Guid?)null), ct);
            users.Invalidate(id);

            await rooms.RemoveUserEverywhereAsync(id, "Your account was deleted.");
            await http.RequestServices.GetRequiredService<Microsoft.AspNetCore.SignalR.IHubContext<GameHub>>()
                .Clients.Users(friendIds.Select(f => f.ToString()).ToList()).SendAsync("FriendsChanged", ct);
            connections.AbortUser(id);
            await http.SignOutAsync(AuthSetup.AppCookie);
            return Results.NoContent();
        });

        // Data portability: everything we store about the user, as JSON.
        api.MapGet("/me/export", async (HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var id = http.User.GetUserId();
            var user = await db.Users.AsNoTracking().Include(u => u.Logins).FirstAsync(u => u.Id == id, ct);
            var games = await db.GameParticipants.AsNoTracking().Where(p => p.UserId == id)
                .Select(p => new { p.GameRecord!.GameType, p.GameRecord.RoomCode, p.GameRecord.StartedAt, p.GameRecord.EndedAt, p.Placement, Result = p.Result.ToString(), p.Score })
                .ToListAsync(ct);
            var aiRequests = await db.AiInteractions.AsNoTracking().Where(a => a.UserId == id).OrderByDescending(a => a.CreatedAt)
                .Select(a => new { Feature = a.Feature.ToString(), a.CreatedAt, a.RoomCode, Prompt = a.UserPrompt, a.Response })
                .ToListAsync(ct);
            var aiRatings = await db.AiFeedback.AsNoTracking().Where(f => f.UserId == id).OrderByDescending(f => f.CreatedAt)
                .Select(f => new { f.InteractionId, f.Positive, f.FlaggedWordsJson, f.CreatedAt })
                .ToListAsync(ct);
            var friends = await db.Friendships.AsNoTracking().Where(f => f.RequesterId == id || f.AddresseeId == id)
                .Select(f => new
                {
                    Player = db.Users.Where(u => u.Id == (f.RequesterId == id ? f.AddresseeId : f.RequesterId)).Select(u => u.DisplayName).FirstOrDefault(),
                    Status = f.Status.ToString(), SentByYou = f.RequesterId == id, f.CreatedAt, f.AcceptedAt,
                })
                .ToListAsync(ct);
            var directMessages = await db.DirectMessages.AsNoTracking().Where(m => m.FromId == id || m.ToId == id).OrderBy(m => m.Id)
                .Select(m => new
                {
                    With = db.Users.Where(u => u.Id == (m.FromId == id ? m.ToId : m.FromId)).Select(u => u.DisplayName).FirstOrDefault(),
                    SentByYou = m.FromId == id, m.Text, m.SentAt,
                })
                .ToListAsync(ct);
            var parties = await db.PartyMembers.AsNoTracking().Where(m => m.UserId == id)
                .Select(m => new { m.Party!.Name, m.JoinedAt, Leader = m.Party.OwnerId == id }).ToListAsync(ct);
            var partyMessages = await db.PartyMessages.AsNoTracking().Where(m => m.UserId == id).OrderBy(m => m.Id)
                .Select(m => new { Party = db.Parties.Where(p => p.Id == m.PartyId).Select(p => p.Name).FirstOrDefault(), m.Text, m.SentAt })
                .ToListAsync(ct);
            var export = new
            {
                exportedAt = DateTimeOffset.UtcNow,
                profile = new { user.Id, user.DisplayName, user.Username, user.Email, user.AvatarUrl, Role = user.Role.ToString(), user.CreatedAt, user.LastSeenAt },
                logins = user.Logins.Select(l => new { l.Provider, l.CreatedAt }),
                games = games.OrderByDescending(g => g.EndedAt),
                aiRequests,
                aiRatings,
                friends,
                directMessages,
                parties,
                partyMessages,
                note = "Chat messages are not stored by PlayHub; they live only in memory while a room is open.",
            };
            http.Response.Headers.ContentDisposition = "attachment; filename=playhub-data.json";
            return Results.Json(export);
        });

        api.MapGet("/me/stats", async (HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var id = http.User.GetUserId();
            var rows = await db.GameParticipants.AsNoTracking()
                .Where(p => p.UserId == id && p.GameRecord!.BotCount == 0)
                .GroupBy(p => p.GameRecord!.GameType)
                .Select(g => new
                {
                    GameType = g.Key,
                    Played = g.Count(),
                    Wins = g.Count(p => p.Result == ParticipantResult.Win),
                    Losses = g.Count(p => p.Result == ParticipantResult.Loss || p.Result == ParticipantResult.Forfeit),
                    Draws = g.Count(p => p.Result == ParticipantResult.Draw),
                    Podiums = g.Count(p => p.Placement <= 3 && p.Result != ParticipantResult.Forfeit),
                    Last = g.Max(p => p.GameRecord!.EndedAt),
                })
                .ToListAsync(ct);

            return GameTypes.All.Select(type =>
            {
                var r = rows.FirstOrDefault(x => x.GameType == type);
                return r is null
                    ? new GameStats(type, 0, 0, 0, 0, 0, 0, null)
                    : new GameStats(type, r.Played, r.Wins, r.Losses, r.Draws, r.Podiums, Math.Round((double)r.Wins / r.Played, 3), r.Last);
            });
        });

        api.MapGet("/games", async (HttpContext http, AppDbContext db, string? gameType, bool? mine, int? page, CancellationToken ct) =>
        {
            var id = http.User.GetUserId();
            var size = 20;
            var p = Math.Max(1, page ?? 1);
            var query = db.GameRecords.AsNoTracking();
            if (GameTypes.IsValid(gameType)) query = query.Where(g => g.GameType == gameType);
            if (mine == true) query = query.Where(g => g.Participants.Any(x => x.UserId == id));

            var total = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(g => g.EndedAt)
                .Skip((p - 1) * size).Take(size)
                .Select(g => new GameLogEntry(g.Id, g.GameType, g.RoomCode, g.RoomName, g.StartedAt, g.EndedAt, g.SettingsJson, g.BotCount,
                    g.Participants.OrderBy(x => x.Placement)
                        .Select(x => new GameLogParticipant(x.UserId, x.User!.DisplayName, x.Placement, x.Result, x.Score)).ToList()))
                .ToListAsync(ct);
            return new { total, page = p, pageSize = size, items };
        });

        api.MapGet("/leaderboard", async (AppDbContext db, string? gameType, int? days, CancellationToken ct) =>
        {
            var type = GameTypes.IsValid(gameType) ? gameType! : GameTypes.Bingo;
            var query = db.GameParticipants.AsNoTracking().Where(p => p.GameRecord!.GameType == type && p.GameRecord.BotCount == 0 && p.User!.DeletedAt == null && !p.User.IsBanned);
            if (days is > 0)
            {
                var since = DateTimeOffset.UtcNow.AddDays(-days.Value);
                query = query.Where(p => p.GameRecord!.EndedAt >= since);
            }

            var rows = await query
                .GroupBy(p => new { p.UserId, p.User!.DisplayName })
                .Select(g => new
                {
                    g.Key.UserId,
                    g.Key.DisplayName,
                    Wins = g.Count(p => p.Result == ParticipantResult.Win),
                    Played = g.Count(),
                    Podiums = g.Count(p => p.Placement <= 3 && p.Result != ParticipantResult.Forfeit),
                    AvgPlacement = g.Average(p => (double)p.Placement),
                })
                .OrderByDescending(r => r.Wins).ThenByDescending(r => r.Podiums).ThenBy(r => r.AvgPlacement).ThenBy(r => r.Played)
                .Take(50)
                .ToListAsync(ct);

            return rows.Select((r, i) => new LeaderboardEntry(i + 1, r.UserId, r.DisplayName, r.Wins, r.Played, r.Podiums, Math.Round((double)r.Wins / r.Played, 3)));
        });

        api.MapGet("/rooms", (RoomService rooms, string? gameType) =>
            rooms.ListRooms(GameTypes.IsValid(gameType) ? gameType : null));

        api.MapGet("/bingo/themes", async (AppDbContext db, CancellationToken ct) =>
            await db.BingoThemes.AsNoTracking()
                .Where(t => t.Source == ThemeSource.Library)
                .OrderBy(t => t.Name)
                .Select(t => t.Name)
                .ToListAsync(ct));
    }
}
