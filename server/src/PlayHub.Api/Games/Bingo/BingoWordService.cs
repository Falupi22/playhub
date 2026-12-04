using PlayHub.Api.Ai;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlayHub.Api.Data;

namespace PlayHub.Api.Games.Bingo;

public enum WordSource
{
    Library,
    Ai,
    Fallback,
}

/// <param name="AiInteractionId">For AI themes: the AI call that produced the words, so players can rate them.</param>
public sealed record WordResolution(string Theme, IReadOnlyList<string> Words, WordSource Source, string? Notice, Guid? AiInteractionId = null);

/// <summary>
/// Resolves the words for a Bingo theme: saved theme in the DB, then the AI model, then the built-in library.
/// AI results are saved, so a theme is generated once and reused.
/// </summary>
public sealed partial class BingoWordService(
    IServiceScopeFactory scopes,
    IWordGenerator generator,
    IOptions<AiOptions> aiOptions,
    ILogger<BingoWordService> logger)
{
    public const int WordsToRequest = 40;
    public const int MaxWordLength = 24;

    private readonly PartitionedRateLimiter<Guid> _aiLimiter = PartitionedRateLimiter.Create<Guid, Guid>(userId =>
        RateLimitPartition.GetFixedWindowLimiter(userId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = aiOptions.Value.MaxRequestsPerUserPerHour,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0,
        }));

    public static string Normalize(string theme) => WhitespaceRegex().Replace(theme.Trim().ToLowerInvariant(), " ");

    public static string CleanTheme(string theme)
    {
        var cleaned = new string(theme.Where(c => !char.IsControl(c)).ToArray());
        cleaned = WhitespaceRegex().Replace(cleaned.Trim(), " ");
        return cleaned.Length > BingoSettings.MaxThemeLength ? cleaned[..BingoSettings.MaxThemeLength] : cleaned;
    }

    /// <summary>Cleans AI output: trims, drops control chars and over-long entries, removes duplicates.</summary>
    public static List<string> SanitizeWords(IEnumerable<string> words)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var raw in words)
        {
            var w = WhitespaceRegex().Replace(new string(raw.Where(c => !char.IsControl(c)).ToArray()).Trim(), " ");
            w = w.Normalize(NormalizationForm.FormC);
            if (w.Length is 0 or > MaxWordLength) continue;
            if (seen.Add(w)) result.Add(w);
        }
        return result;
    }

    public async Task<WordResolution> ResolveAsync(string rawTheme, int needed, Guid requestedBy, CancellationToken ct, string? roomCode = null)
    {
        var theme = CleanTheme(rawTheme);
        if (theme.Length == 0) theme = "Animals";
        var normalized = Normalize(theme);

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var saved = await db.BingoThemes.AsNoTracking()
            .Where(t => t.NormalizedName == normalized)
            .Select(t => new { t.Name, t.Source, t.AiInteractionId, Words = t.Words.Select(w => w.Text).ToList() })
            .FirstOrDefaultAsync(ct);
        if (saved is not null && saved.Words.Count >= needed)
        {
            return saved.Source == ThemeSource.Ai
                ? new WordResolution(saved.Name, saved.Words, WordSource.Ai, null, saved.AiInteractionId)
                : new WordResolution(saved.Name, saved.Words, WordSource.Library, null);
        }

        string? notice = null;
        if (generator.IsEnabled)
        {
            using var lease = _aiLimiter.AttemptAcquire(requestedBy);
            if (lease.IsAcquired)
            {
                var context = new AiContext(requestedBy, roomCode);
                var first = await generator.GenerateAsync(theme, WordsToRequest, ct, context: context);
                var generated = first.Words;
                var words = generated is null ? [] : SanitizeWords(generated);
                GeneratedWords? more = null;
                if (generated is not null && words.Count < needed)
                {
                    // Small local models often repeat themselves: ask once more for the missing words, listing the ones we have.
                    logger.LogInformation("AI gave {Returned} words ({Usable} usable) for theme {Theme}; asking for more", generated.Count, words.Count, theme);
                    more = await generator.GenerateAsync(theme, Math.Max(needed - words.Count + 5, 10), ct, words, context);
                    if (more.Words is not null) words = SanitizeWords(words.Concat(more.Words));
                }
                if (generated is not null && words.Count < needed)
                {
                    logger.LogWarning("AI produced only {Usable} usable words for theme {Theme} (needed {Needed})", words.Count, theme, needed);
                    var reason = $"only {words.Count} usable words, {needed} needed";
                    await generator.RejectAsync(first.InteractionId, reason);
                    if (more is not null) await generator.RejectAsync(more.InteractionId, reason);
                }
                if (words.Count >= needed)
                {
                    await SaveAiThemeAsync(db, theme, normalized, words, first.InteractionId, ct);
                    return new WordResolution(theme, words, WordSource.Ai, null, first.InteractionId);
                }
                notice = "The AI could not produce enough words for that theme.";
            }
            else
            {
                notice = "You reached the hourly limit for new AI themes.";
            }
        }
        else
        {
            notice = "AI themes are unavailable right now.";
        }

        // Fallback: closest library theme, otherwise a random one.
        var library = await db.BingoThemes.AsNoTracking()
            .Where(t => t.Source == ThemeSource.Library)
            .Select(t => new { t.Name, t.NormalizedName, Words = t.Words.Select(w => w.Text).ToList() })
            .ToListAsync(ct);
        var candidates = library.Where(t => t.Words.Count >= needed).ToList();
        if (candidates.Count == 0) throw new InvalidOperationException("The theme library is empty.");

        var match = candidates.FirstOrDefault(t => t.NormalizedName.Contains(normalized) || normalized.Contains(t.NormalizedName))
                    ?? candidates[Random.Shared.Next(candidates.Count)];
        return new WordResolution(match.Name, match.Words, WordSource.Fallback, $"{notice} Using the \"{match.Name}\" theme from the library instead.");
    }

    private async Task SaveAiThemeAsync(AppDbContext db, string theme, string normalized, List<string> words, Guid? interactionId, CancellationToken ct)
    {
        try
        {
            var existing = await db.BingoThemes.Include(t => t.Words).FirstOrDefaultAsync(t => t.NormalizedName == normalized, ct);
            if (existing is not null)
            {
                if (existing.Source != ThemeSource.Ai) return; // never overwrite curated library themes
                db.BingoWords.RemoveRange(existing.Words);
                existing.Words = words.Select(w => new BingoWord { Text = w }).ToList();
                existing.AiInteractionId = interactionId;
            }
            else
            {
                db.BingoThemes.Add(new BingoTheme
                {
                    Name = theme,
                    NormalizedName = normalized,
                    Source = ThemeSource.Ai,
                    AiInteractionId = interactionId,
                    Words = words.Select(w => new BingoWord { Text = w }).ToList(),
                });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Two rooms generated the same theme at once; the other save won. Not an error for the game.
            logger.LogInformation(ex, "AI theme {Theme} was saved concurrently", theme);
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
