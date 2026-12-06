using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlayHub.Api.Data;

namespace PlayHub.Api.Auth;

public sealed record RegisterRequest(string? Username, string? Password, string? DisplayName);
public sealed record PasswordLoginRequest(string? Username, string? Password);

/// <summary>
/// Sign-up and sign-in with a @username and a password, for players without (or not wanting to use) Google, Microsoft or
/// GitHub. Passwords are stored only as salted PBKDF2 hashes (ASP.NET Core Identity's hasher). There is no email, so no
/// password reset: the sign-up form says so.
/// </summary>
public static class PasswordAuth
{
    public const string Provider = "password";
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    private static readonly PasswordHasher<User> Hasher = new();
    // Verified when the username doesn't exist, so a wrong username takes as long as a wrong password.
    private static readonly string DummyHash = Hasher.HashPassword(new User { DisplayName = "x" }, Guid.NewGuid().ToString());

    // New accounts per address, and sign-in attempts per address and per username, against sign-up floods and guessing.
    private static readonly PartitionedRateLimiter<string> SignUps = Fixed(10, TimeSpan.FromHours(1));
    private static readonly PartitionedRateLimiter<string> AttemptsPerAddress = Fixed(30, TimeSpan.FromMinutes(10));
    private static readonly PartitionedRateLimiter<string> AttemptsPerUsername = Fixed(10, TimeSpan.FromMinutes(10));

    private static PartitionedRateLimiter<string> Fixed(int permits, TimeSpan window) => PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 }));

    public static string? PasswordProblem(string? password, string username)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength) return $"Use at least {MinPasswordLength} characters.";
        if (password.Length > MaxPasswordLength) return $"Use at most {MaxPasswordLength} characters.";
        if (password.Trim().Equals(username, StringComparison.OrdinalIgnoreCase)) return "Don't use your username as the password.";
        return null;
    }

    public static void MapPasswordAuth(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        // Public, so the sign-up form can say "already taken" while typing (usernames are public anyway).
        group.MapGet("/username-available/{name}", async (string name, IOptions<AuthOptions> auth, AppDbContext db, CancellationToken ct) =>
        {
            if (!auth.Value.PasswordLogin) return Results.NotFound();
            var wanted = Usernames.Normalize(name);
            if (Usernames.Problem(wanted) is { } problem) return Results.Ok(new { username = wanted, available = false, reason = problem });
            var taken = await db.Users.AnyAsync(u => u.Username == wanted, ct);
            return Results.Ok(new { username = wanted, available = !taken, reason = taken ? Usernames.TakenMessage(wanted) : null });
        });

        group.MapPost("/register", async (RegisterRequest request, HttpContext http, AppDbContext db, UserService users, IOptions<AuthOptions> auth, CancellationToken ct) =>
        {
            if (!auth.Value.PasswordLogin) return Results.NotFound();
            var username = Usernames.Normalize(request.Username);
            var errors = new Dictionary<string, string[]>();
            if (Usernames.Problem(username) is { } badName) errors["username"] = [badName];
            if (PasswordProblem(request.Password, username) is { } badPassword) errors["password"] = [badPassword];
            if (errors.Count > 0) return Results.ValidationProblem(errors);
            if (await db.Users.AnyAsync(u => u.Username == username, ct))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["username"] = [Usernames.TakenMessage(username)] });

            using var lease = SignUps.AttemptAcquire(Address(http));
            if (!lease.IsAcquired) return Results.Problem("Too many new accounts from your network. Try again in an hour.", statusCode: StatusCodes.Status429TooManyRequests);

            var display = UserService.CleanDisplayName(string.IsNullOrWhiteSpace(request.DisplayName) ? username : request.DisplayName);
            var user = new User { DisplayName = display, NormalizedName = UserService.NormalizeName(display), Username = username };
            user.Logins.Add(new UserLogin { Provider = Provider, ProviderKey = user.Id.ToString(), PasswordHash = Hasher.HashPassword(user, request.Password!) });
            db.Users.Add(user);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Someone took the username a moment ago.
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["username"] = [Usernames.TakenMessage(username)] });
            }
            users.Invalidate(user.Id);
            await http.SignInAsync(AuthSetup.AppCookie, UserService.CreatePrincipal(user.Id, user.DisplayName, user.Role));
            return Results.Created("/api/me", new { user.Id, username });
        });

        group.MapPost("/password-login", async (PasswordLoginRequest request, HttpContext http, AppDbContext db, IOptions<AuthOptions> auth, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (!auth.Value.PasswordLogin) return Results.NotFound();
            var username = Usernames.Normalize(request.Username);
            using var byAddress = AttemptsPerAddress.AttemptAcquire(Address(http));
            using var byName = AttemptsPerUsername.AttemptAcquire(username);
            if (!byAddress.IsAcquired || !byName.IsAcquired)
                return Results.Problem("Too many sign-in attempts. Wait a few minutes and try again.", statusCode: StatusCodes.Status429TooManyRequests);

            var found = await db.Users.Where(u => u.Username == username && username != "")
                .Select(u => new { User = u, Login = u.Logins.FirstOrDefault(l => l.Provider == Provider) })
                .FirstOrDefaultAsync(ct);
            var hash = found?.Login?.PasswordHash;
            var result = Hasher.VerifyHashedPassword(found?.User ?? new User { DisplayName = "x" }, hash ?? DummyHash, request.Password ?? "");
            if (found is null || hash is null || result == PasswordVerificationResult.Failed)
            {
                logs.CreateLogger("Auth").LogInformation("Password sign-in failed for @{Username}", username);
                return Results.Problem("Wrong username or password.", statusCode: StatusCodes.Status401Unauthorized);
            }
            var user = found.User;
            if (user.DeletedAt is not null) return Results.Problem("This account was deleted.", statusCode: StatusCodes.Status403Forbidden);
            if (user.IsBanned) return Results.Problem("This account is banned.", statusCode: StatusCodes.Status403Forbidden);

            if (result == PasswordVerificationResult.SuccessRehashNeeded) found.Login!.PasswordHash = Hasher.HashPassword(user, request.Password!);
            user.LastSeenAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await http.SignInAsync(AuthSetup.AppCookie, UserService.CreatePrincipal(user.Id, user.DisplayName, user.Role));
            return Results.NoContent();
        });
    }

    private static string Address(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
