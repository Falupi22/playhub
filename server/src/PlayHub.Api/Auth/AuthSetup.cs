using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using PlayHub.Api.Data;

namespace PlayHub.Api.Auth;

public static class AuthSetup
{
    public const string AppCookie = "PlayHub";
    public const string ExternalCookie = "PlayHub.External";
    public const string AdminPolicy = "Admin";

    public static readonly (string Scheme, string Name)[] KnownProviders =
    [
        ("google", "Google"),
        ("microsoft", "Microsoft"),
        ("github", "GitHub"),
    ];

    /// <summary>
    /// A sign-in that comes back from Google / Microsoft / GitHub but can't be completed: the player pressed Cancel,
    /// the link was opened inside another app (so the browser that returns lacks our sign-in cookie), or the callback
    /// page was refreshed. Send them back to the login page with an explanation instead of an error page.
    /// </summary>
    private static Task SignInFailedAsync(Microsoft.AspNetCore.Authentication.RemoteFailureContext ctx)
    {
        var cancelled = ctx.Request.Query["error"] == "access_denied";
        ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Auth")
            .LogInformation("External sign-in not completed ({Scheme}): {Reason}", ctx.Scheme.Name, cancelled ? "cancelled by the user" : ctx.Failure?.Message);
        ctx.Response.Redirect(cancelled ? "/login?error=cancelled" : "/login?error=failed");
        ctx.HandleResponse();
        return Task.CompletedTask;
    }

    public static IServiceCollection AddPlayHubAuth(this IServiceCollection services, AuthOptions auth)
    {
        var builder = services
            .AddAuthentication(o =>
            {
                o.DefaultScheme = AppCookie;
                o.DefaultChallengeScheme = AppCookie;
            })
            .AddCookie(AppCookie, o =>
            {
                o.Cookie.Name = "playhub.auth";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromDays(30);
                o.SlidingExpiration = true;
                // An SPA wants status codes, not redirects to a login page.
                o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
                o.Events.OnValidatePrincipal = ValidatePrincipalAsync;
            })
            .AddCookie(ExternalCookie, o =>
            {
                o.Cookie.Name = "playhub.external";
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            });

        if (auth.Google.IsConfigured)
        {
            builder.AddGoogle("google", o =>
            {
                o.SignInScheme = ExternalCookie;
                o.ClientId = auth.Google.ClientId!;
                o.ClientSecret = auth.Google.ClientSecret!;
                o.ClaimActions.MapJsonKey("urn:playhub:avatar", "picture");
                o.Events.OnRemoteFailure = SignInFailedAsync;
            });
        }
        if (auth.Microsoft.IsConfigured)
        {
            builder.AddMicrosoftAccount("microsoft", o =>
            {
                o.SignInScheme = ExternalCookie;
                o.ClientId = auth.Microsoft.ClientId!;
                o.ClientSecret = auth.Microsoft.ClientSecret!;
                o.Events.OnRemoteFailure = SignInFailedAsync;
            });
        }
        if (auth.GitHub.IsConfigured)
        {
            builder.AddGitHub("github", o =>
            {
                o.SignInScheme = ExternalCookie;
                o.ClientId = auth.GitHub.ClientId!;
                o.ClientSecret = auth.GitHub.ClientSecret!;
                o.Scope.Add("user:email");
                o.ClaimActions.MapJsonKey("urn:playhub:avatar", "avatar_url");
                o.Events.OnRemoteFailure = SignInFailedAsync;
            });
        }

        services.AddAuthorizationBuilder()
            .AddPolicy(AdminPolicy, p => p.RequireAuthenticatedUser().RequireRole(nameof(UserRole.Admin)));
        return services;
    }

    public static bool IsProviderEnabled(AuthOptions auth, string scheme) => scheme switch
    {
        "google" => auth.Google.IsConfigured,
        "microsoft" => auth.Microsoft.IsConfigured,
        "github" => auth.GitHub.IsConfigured,
        _ => false,
    };

    /// <summary>Re-checks the user against the DB (cached ~30s): banned or deleted users are signed out, role changes apply.</summary>
    private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext ctx)
    {
        var users = ctx.HttpContext.RequestServices.GetRequiredService<UserService>();
        var status = await users.GetStatusAsync(ctx.Principal?.GetUserId() ?? Guid.Empty, ctx.HttpContext.RequestAborted);
        if (status is null || !status.CanPlay)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(AppCookie);
            return;
        }

        var principal = ctx.Principal!;
        if (principal.FindFirstValue(ClaimTypes.Role) != status.Role.ToString() || principal.GetDisplayName() != status.DisplayName)
        {
            ctx.ReplacePrincipal(UserService.CreatePrincipal(status.Id, status.DisplayName, status.Role));
            ctx.ShouldRenew = true;
        }
    }
}
