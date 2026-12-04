using Microsoft.EntityFrameworkCore;
using PlayHub.Api.Auth;
using PlayHub.Api.Data;
using PlayHub.Api.Rooms;

namespace PlayHub.Api.Endpoints;

public sealed record BanRequest(string? Reason);

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization(AuthSetup.AdminPolicy);

        admin.MapGet("/overview", async (AppDbContext db, RoomService rooms, ConnectionRegistry connections, CancellationToken ct) => new
        {
            users = await db.Users.CountAsync(u => u.DeletedAt == null, ct),
            bannedUsers = await db.Users.CountAsync(u => u.IsBanned, ct),
            gamesPlayed = await db.GameRecords.CountAsync(ct),
            openRooms = rooms.RoomCount,
            liveConnections = connections.Count,
        });

        admin.MapGet("/users", async (AppDbContext db, string? search, bool? bannedOnly, int? page, CancellationToken ct) =>
        {
            var size = 25;
            var p = Math.Max(1, page ?? 1);
            var query = db.Users.AsNoTracking().Where(u => u.DeletedAt == null);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                query = query.Where(u => u.DisplayName.ToLower().Contains(s) || (u.Email != null && u.Email.ToLower().Contains(s)));
            }
            if (bannedOnly == true) query = query.Where(u => u.IsBanned);

            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(u => u.LastSeenAt)
                .Skip((p - 1) * size).Take(size)
                .Select(u => new
                {
                    u.Id, u.DisplayName, u.Email, role = u.Role.ToString(), u.CreatedAt, u.LastSeenAt, u.IsBanned, u.BanReason, u.BannedAt,
                    gamesPlayed = db.GameParticipants.Count(x => x.UserId == u.Id),
                })
                .ToListAsync(ct);
            return new { total, page = p, pageSize = size, items };
        });

        admin.MapPost("/users/{id:guid}/ban", async (Guid id, BanRequest request, HttpContext http, AppDbContext db, UserService users, RoomService rooms, ConnectionRegistry connections, CancellationToken ct) =>
        {
            var actor = http.User.GetUserId();
            if (actor == id) return Results.Problem("You cannot ban yourself.", statusCode: 400);
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.DeletedAt == null, ct);
            if (user is null) return Results.NotFound();
            if (user.Role == UserRole.Admin) return Results.Problem("Admins cannot be banned.", statusCode: 400);

            var reason = RoomService.CleanText(request.Reason, 500);
            user.IsBanned = true;
            user.BanReason = string.IsNullOrEmpty(reason) ? null : reason;
            user.BannedAt = DateTimeOffset.UtcNow;
            user.BannedById = actor;
            db.AuditLogs.Add(new AuditLog { ActorUserId = actor, TargetUserId = id, Action = "user.ban", Details = user.BanReason });
            await db.SaveChangesAsync(ct);
            users.Invalidate(id);

            // Take effect right away: out of any room, live connections closed; the cookie is rejected on the next request.
            await rooms.RemoveUserEverywhereAsync(id, "Your account has been banned.");
            connections.AbortUser(id);
            return Results.NoContent();
        });

        admin.MapPost("/users/{id:guid}/unban", async (Guid id, HttpContext http, AppDbContext db, UserService users, CancellationToken ct) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
            if (user is null) return Results.NotFound();
            user.IsBanned = false;
            user.BanReason = null;
            user.BannedAt = null;
            user.BannedById = null;
            db.AuditLogs.Add(new AuditLog { ActorUserId = http.User.GetUserId(), TargetUserId = id, Action = "user.unban" });
            await db.SaveChangesAsync(ct);
            users.Invalidate(id);
            return Results.NoContent();
        });

        admin.MapGet("/audit", async (AppDbContext db, int? page, CancellationToken ct) =>
        {
            var size = 50;
            var p = Math.Max(1, page ?? 1);
            return await db.AuditLogs.AsNoTracking()
                .OrderByDescending(a => a.CreatedAt)
                .Skip((p - 1) * size).Take(size)
                .Select(a => new
                {
                    a.Id, a.Action, a.Details, a.CreatedAt,
                    actor = db.Users.Where(u => u.Id == a.ActorUserId).Select(u => u.DisplayName).FirstOrDefault(),
                    target = db.Users.Where(u => u.Id == a.TargetUserId).Select(u => u.DisplayName).FirstOrDefault(),
                })
                .ToListAsync(ct);
        });
    }
}
