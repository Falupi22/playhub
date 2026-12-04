using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PlayHub.Api.Data;

namespace PlayHub.Api.Auth;

public sealed record UserStatus(Guid Id, string DisplayName, UserRole Role, bool IsBanned, bool IsDeleted)
{
    public bool CanPlay => !IsBanned && !IsDeleted;
}

public static class ClaimsExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    public static string GetDisplayName(this ClaimsPrincipal principal) => principal.FindFirstValue(ClaimTypes.Name) ?? "Player";
}

public sealed class UserService(AppDbContext db, IMemoryCache cache, IOptions<AuthOptions> authOptions)
{
    private static readonly TimeSpan StatusTtl = TimeSpan.FromSeconds(30);
    public const int MinNameLength = 2;
    public const int MaxNameLength = 24;

    public static string CacheKey(Guid id) => $"user-status:{id}";

    public static string CleanDisplayName(string? name)
    {
        var cleaned = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length > MaxNameLength) cleaned = cleaned[..MaxNameLength].Trim();
        return cleaned.Length < MinNameLength ? "Player" : cleaned;
    }

    public static string NormalizeName(string name) => name.Trim().ToLowerInvariant();
    public static string? NormalizeEmail(string? email) => string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    /// <summary>Whether another account already uses this email (emails are unique among accounts).</summary>
    private Task<bool> EmailTakenAsync(string normalizedEmail, Guid self, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail && u.Id != self, ct);

    public async Task<User> FindOrCreateAsync(string provider, string providerKey, string? name, string? email, string? avatarUrl, CancellationToken ct)
    {
        var login = await db.UserLogins.Include(l => l.User)
            .FirstOrDefaultAsync(l => l.Provider == provider && l.ProviderKey == providerKey, ct);

        User user;
        if (login?.User is not null)
        {
            user = login.User;
        }
        else
        {
            // The display name comes from the provider; the unique @username is chosen by the player afterwards.
            user = new User { DisplayName = CleanDisplayName(name), AvatarUrl = avatarUrl };
            user.NormalizedName = NormalizeName(user.DisplayName);
            user.Logins.Add(new UserLogin { Provider = provider, ProviderKey = providerKey });
            db.Users.Add(user);
        }

        user.LastSeenAt = DateTimeOffset.UtcNow;
        if (user.DeletedAt is null)
        {
            // An email already used by another account is not stored on this one, so an email always finds one player.
            var normalizedEmail = NormalizeEmail(email);
            if (normalizedEmail is not null && normalizedEmail != user.NormalizedEmail && !await EmailTakenAsync(normalizedEmail, user.Id, ct))
            {
                user.Email = email!.Trim();
                user.NormalizedEmail = normalizedEmail;
            }
            if (!string.IsNullOrWhiteSpace(avatarUrl)) user.AvatarUrl = avatarUrl;
        }

        if (email is not null && user.Role != UserRole.Admin &&
            authOptions.Value.AdminEmails.Contains(email, StringComparer.OrdinalIgnoreCase))
        {
            user.Role = UserRole.Admin;
            db.AuditLogs.Add(new AuditLog { Action = "admin.bootstrap", TargetUserId = user.Id, Details = "Granted from Auth:AdminEmails" });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (login is null)
        {
            // Another sign-up took the same email a moment ago: keep the account without it.
            if (user.NormalizedEmail is not null && await EmailTakenAsync(user.NormalizedEmail, user.Id, ct))
            {
                user.Email = null;
                user.NormalizedEmail = null;
            }
            await db.SaveChangesAsync(ct);
        }
        Invalidate(user.Id);
        return user;
    }

    public async Task<UserStatus?> GetStatusAsync(Guid userId, CancellationToken ct = default)
    {
        if (userId == Guid.Empty) return null;
        if (cache.TryGetValue(CacheKey(userId), out UserStatus? cached)) return cached;

        var status = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserStatus(u.Id, u.DisplayName, u.Role, u.IsBanned, u.DeletedAt != null))
            .FirstOrDefaultAsync(ct);
        cache.Set(CacheKey(userId), status, StatusTtl);
        return status;
    }

    public void Invalidate(Guid userId) => cache.Remove(CacheKey(userId));

    public static ClaimsPrincipal CreatePrincipal(Guid id, string displayName, UserRole role)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, displayName),
            new Claim(ClaimTypes.Role, role.ToString()),
        ], AuthSetup.AppCookie);
        return new ClaimsPrincipal(identity);
    }
}
