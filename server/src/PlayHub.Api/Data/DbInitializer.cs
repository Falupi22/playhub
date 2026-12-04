using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlayHub.Api.Auth;
using PlayHub.Api.Games.Bingo;

namespace PlayHub.Api.Data;

public static class DbInitializer
{
    /// <summary>Applies migrations (Postgres) or creates the schema (SQLite), then seeds the Bingo theme library.</summary>
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        if (db.Database.IsSqlite()) await db.Database.EnsureCreatedAsync(ct);
        else if (options.MigrateOnStartup) await db.Database.MigrateAsync(ct);

        await SeedThemesAsync(db, ct);
        await BackfillUniqueNamesAsync(db, ct);
    }

    /// <summary>
    /// Accounts created before search fields existed: fill in the search name and keep the email only on the oldest
    /// account that uses it (emails are unique). Runs at start-up and does nothing once every account is done.
    /// </summary>
    public static async Task BackfillUniqueNamesAsync(AppDbContext db, CancellationToken ct)
    {
        var pending = await db.Users.Where(u => u.DeletedAt == null && u.NormalizedName == null).OrderBy(u => u.CreatedAt).ToListAsync(ct);
        foreach (var user in pending)
        {
            user.NormalizedName = UserService.NormalizeName(user.DisplayName);
            var email = UserService.NormalizeEmail(user.Email);
            if (email is not null && !await db.Users.AnyAsync(u => u.NormalizedEmail == email && u.Id != user.Id, ct))
                user.NormalizedEmail = email;
            else
                user.Email = null;
            await db.SaveChangesAsync(ct); // one by one, so the next lookup sees the emails already taken
        }
    }

    public static async Task SeedThemesAsync(AppDbContext db, CancellationToken ct)
    {
        await using var stream = typeof(DbInitializer).Assembly.GetManifestResourceStream("PlayHub.Api.bingo-themes.json")
                                 ?? throw new InvalidOperationException("Embedded bingo-themes.json is missing.");
        var library = await JsonSerializer.DeserializeAsync<Dictionary<string, string[]>>(stream, cancellationToken: ct) ?? [];

        var existing = await db.BingoThemes.Select(t => t.NormalizedName).ToListAsync(ct);
        foreach (var (name, words) in library)
        {
            var normalized = BingoWordService.Normalize(name);
            if (existing.Contains(normalized)) continue;
            db.BingoThemes.Add(new BingoTheme
            {
                Name = name,
                NormalizedName = normalized,
                Source = ThemeSource.Library,
                Words = words.Select(w => new BingoWord { Text = w }).ToList(),
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
