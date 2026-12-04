namespace PlayHub.Api.Auth;

/// <summary>
/// Cross-site request protection for cookie auth (on top of SameSite=Lax):
/// - state-changing /api calls must carry the X-PlayHub header, which browsers only allow same-origin scripts to set;
/// - /hubs requests (incl. WebSocket upgrades, which cannot carry custom headers) must come from an allowed Origin.
/// </summary>
public sealed class RequestGuardMiddleware(RequestDelegate next, IConfiguration config)
{
    public const string HeaderName = "X-PlayHub";
    private readonly string[] _allowedOrigins = config.GetSection("AllowedOrigins").Get<string[]>() ?? [];

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api") && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
            && !context.Request.Headers.ContainsKey(HeaderName))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { title = $"Missing {HeaderName} header." });
            return;
        }

        if (path.StartsWithSegments("/hubs") && context.Request.Headers.Origin is { Count: > 0 } origin && !IsAllowedOrigin(context, origin.ToString()))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(context);
    }

    private bool IsAllowedOrigin(HttpContext context, string origin)
    {
        if (_allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
               && string.Equals(uri.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
