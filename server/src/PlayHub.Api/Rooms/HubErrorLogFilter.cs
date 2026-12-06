using Microsoft.AspNetCore.SignalR;

namespace PlayHub.Api.Rooms;

/// <summary>
/// SignalR logs every failed hub call as an error, including the expected refusals players see as messages ("Wrong password.",
/// "Only the room leader can start the game."). That noise hides real failures, so the dispatcher's own log is turned off
/// (appsettings.json) and this filter logs only unexpected exceptions, with the method name.
/// </summary>
public sealed class HubErrorLogFilter(ILogger<HubErrorLogFilter> logger) : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try
        {
            return await next(context);
        }
        catch (HubException)
        {
            throw; // a game rule: the player sees the message, nothing went wrong on the server
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Hub method {Method} failed", context.HubMethodName);
            throw;
        }
    }
}
