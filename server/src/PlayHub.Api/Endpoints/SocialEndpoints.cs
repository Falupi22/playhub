using System.Threading.RateLimiting;
using PlayHub.Api.Auth;
using PlayHub.Api.Social;

namespace PlayHub.Api.Endpoints;

public sealed record FriendRequestBody(Guid UserId);
public sealed record MessageBody(string Text);
public sealed record CreatePartyBody(string Name, Guid[]? MemberIds);
public sealed record RenamePartyBody(string Name);
public sealed record AddMemberBody(Guid UserId);
public sealed record InviteBody(Guid[]? UserIds, Guid? PartyId);

/// <summary>Friends, private messages, parties and game invites (all for signed-in, non-banned players).</summary>
public static class SocialEndpoints
{
    // Messages: 15 per 20 s per player. Requests, searches and invites: 30 per minute.
    private static readonly PartitionedRateLimiter<Guid> Messages = PartitionedRateLimiter.Create<Guid, Guid>(id =>
        RateLimitPartition.GetSlidingWindowLimiter(id, _ => new SlidingWindowRateLimiterOptions
        { PermitLimit = 15, Window = TimeSpan.FromSeconds(20), SegmentsPerWindow = 4, QueueLimit = 0 }));

    private static readonly PartitionedRateLimiter<Guid> Actions = PartitionedRateLimiter.Create<Guid, Guid>(id =>
        RateLimitPartition.GetSlidingWindowLimiter(id, _ => new SlidingWindowRateLimiterOptions
        { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6, QueueLimit = 0 }));

    public static void MapSocialEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/users/search", (string? q, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me => Results.Ok(await social.SearchAsync(me, q ?? "", ct))));

        api.MapGet("/friends", async (HttpContext http, SocialService social, CancellationToken ct) =>
            Results.Ok(await social.GetFriendsAsync(http.User.GetUserId(), ct)));

        api.MapPost("/friends/requests", (FriendRequestBody body, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me => Results.Ok(new { relation = await social.RequestAsync(me, body.UserId, ct) })));

        api.MapPost("/friends/requests/{userId:guid}/accept", (Guid userId, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me => Results.Ok(new { relation = await social.AcceptAsync(me, userId, ct) })));

        // Decline a received request, cancel a sent one, or unfriend: the same "remove the link" operation.
        api.MapDelete("/friends/{userId:guid}", (Guid userId, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me =>
            {
                await social.RemoveAsync(me, userId, ct);
                return Results.NoContent();
            }));

        api.MapGet("/friends/{userId:guid}/messages", (Guid userId, long? before, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, null, async me => Results.Ok(await social.ConversationAsync(me, userId, before, ct))));

        api.MapPost("/friends/{userId:guid}/messages", (Guid userId, MessageBody body, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Messages, async me => Results.Ok(await social.SendDirectAsync(me, userId, body.Text, ct))));

        api.MapPost("/friends/{userId:guid}/read", (Guid userId, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, null, async me =>
            {
                await social.MarkReadAsync(me, userId, ct);
                return Results.NoContent();
            }));

        api.MapGet("/parties", async (HttpContext http, SocialService social, CancellationToken ct) =>
            Results.Ok(await social.PartiesAsync(http.User.GetUserId(), ct)));

        api.MapPost("/parties", (CreatePartyBody body, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me =>
            {
                var id = await social.CreatePartyAsync(me, body.Name, body.MemberIds ?? [], ct);
                return Results.Created($"/api/parties/{id}", new { id });
            }));

        api.MapPatch("/parties/{id:guid}", (Guid id, RenamePartyBody body, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me =>
            {
                await social.RenamePartyAsync(me, id, body.Name, ct);
                return Results.NoContent();
            }));

        api.MapPost("/parties/{id:guid}/members", (Guid id, AddMemberBody body, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me =>
            {
                await social.AddPartyMemberAsync(me, id, body.UserId, ct);
                return Results.NoContent();
            }));

        api.MapDelete("/parties/{id:guid}/members/{userId:guid}", (Guid id, Guid userId, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me =>
            {
                await social.RemovePartyMemberAsync(me, id, userId, ct);
                return Results.NoContent();
            }));

        api.MapGet("/parties/{id:guid}/messages", (Guid id, long? before, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, null, async me => Results.Ok(await social.PartyMessagesAsync(me, id, before, ct))));

        api.MapPost("/parties/{id:guid}/messages", (Guid id, MessageBody body, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Messages, async me => Results.Ok(await social.SendPartyMessageAsync(me, id, body.Text, ct))));

        api.MapPost("/parties/{id:guid}/read", (Guid id, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, null, async me =>
            {
                await social.MarkPartyReadAsync(me, id, ct);
                return Results.NoContent();
            }));

        api.MapPost("/invites", (InviteBody body, HttpContext http, SocialService social, CancellationToken ct) =>
            Run(http, Actions, async me => Results.Ok(new { delivered = await social.InviteAsync(me, body.UserIds, body.PartyId, ct) })));
    }

    /// <summary>Applies the per-player limit and turns rule violations into problem responses.</summary>
    private static async Task<IResult> Run(HttpContext http, PartitionedRateLimiter<Guid>? limiter, Func<Guid, Task<IResult>> action)
    {
        var me = http.User.GetUserId();
        RateLimitLease? lease = null;
        try
        {
            if (limiter is not null)
            {
                lease = limiter.AttemptAcquire(me);
                if (!lease.IsAcquired) return Results.Problem("Slow down a little and try again in a moment.", statusCode: StatusCodes.Status429TooManyRequests);
            }
            return await action(me);
        }
        catch (SocialException ex)
        {
            return Results.Problem(ex.Message, statusCode: ex.Status);
        }
        finally
        {
            lease?.Dispose();
        }
    }
}
