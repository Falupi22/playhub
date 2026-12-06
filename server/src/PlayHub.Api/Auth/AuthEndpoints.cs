using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using PlayHub.Api.Data;

namespace PlayHub.Api.Auth;

public sealed record DevLoginRequest(string DisplayName, bool AsAdmin = false);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapGet("/providers", (IOptions<AuthOptions> auth, IWebHostEnvironment env) => new
        {
            providers = AuthSetup.KnownProviders
                .Where(p => AuthSetup.IsProviderEnabled(auth.Value, p.Scheme))
                .Select(p => new { id = p.Scheme, name = p.Name }),
            devLogin = IsDevLoginAllowed(auth.Value, env),
            password = auth.Value.PasswordLogin,
        });

        app.MapPasswordAuth();

        group.MapGet("/login/{provider}", (string provider, string? returnUrl, IOptions<AuthOptions> auth) =>
        {
            if (!AuthSetup.IsProviderEnabled(auth.Value, provider)) return Results.NotFound();
            var props = new AuthenticationProperties
            {
                RedirectUri = $"/api/auth/callback?returnUrl={Uri.EscapeDataString(SafeReturnUrl(returnUrl))}",
            };
            props.Items["provider"] = provider;
            return Results.Challenge(props, [provider]);
        });

        group.MapGet("/callback", async (HttpContext http, string? returnUrl, UserService users, CancellationToken ct) =>
        {
            var external = await http.AuthenticateAsync(AuthSetup.ExternalCookie);
            if (!external.Succeeded || external.Principal is null) return Results.Redirect("/login?error=failed");

            var provider = external.Properties?.Items.TryGetValue("provider", out var p) == true ? p! : "unknown";
            var principal = external.Principal;
            var key = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(key)) return Results.Redirect("/login?error=failed");

            var user = await users.FindOrCreateAsync(
                provider,
                key,
                principal.FindFirstValue(ClaimTypes.Name) ?? principal.FindFirstValue(ClaimTypes.GivenName),
                principal.FindFirstValue(ClaimTypes.Email),
                principal.FindFirstValue("urn:playhub:avatar"),
                ct);
            await http.SignOutAsync(AuthSetup.ExternalCookie);

            if (user.IsBanned) return Results.Redirect("/login?error=banned");
            if (user.DeletedAt is not null) return Results.Redirect("/login?error=deleted");

            await http.SignInAsync(AuthSetup.AppCookie, UserService.CreatePrincipal(user.Id, user.DisplayName, user.Role));
            return Results.Redirect(SafeReturnUrl(returnUrl));
        });

        group.MapPost("/dev-login", async (DevLoginRequest request, HttpContext http, UserService users, IOptions<AuthOptions> auth, IWebHostEnvironment env, AppDbContext db, CancellationToken ct) =>
        {
            if (!IsDevLoginAllowed(auth.Value, env)) return Results.NotFound();
            var name = UserService.CleanDisplayName(request.DisplayName);
            var user = await users.FindOrCreateAsync("dev", name.ToLowerInvariant(), name, null, null, ct);
            if (request.AsAdmin && user.Role != UserRole.Admin)
            {
                user.Role = UserRole.Admin;
                await db.SaveChangesAsync(ct);
                users.Invalidate(user.Id);
            }
            if (user.IsBanned) return Results.Problem("This account is banned.", statusCode: StatusCodes.Status403Forbidden);
            if (user.DeletedAt is not null) return Results.Problem("This account was deleted.", statusCode: StatusCodes.Status403Forbidden);

            await http.SignInAsync(AuthSetup.AppCookie, UserService.CreatePrincipal(user.Id, user.DisplayName, user.Role));
            return Results.NoContent();
        });

        group.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(AuthSetup.AppCookie);
            return Results.NoContent();
        });
    }

    /// <summary>Only allows local paths, preventing open redirects.</summary>
    public static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\")
            ? returnUrl
            : "/";

    private static bool IsDevLoginAllowed(AuthOptions auth, IWebHostEnvironment env) => auth.DevLogin && env.IsDevelopment();
}
