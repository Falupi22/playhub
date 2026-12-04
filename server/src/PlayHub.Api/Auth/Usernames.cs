using System.Text.RegularExpressions;

namespace PlayHub.Api.Auth;

/// <summary>
/// Rules for the unique @username: one word of 3-20 lower-case letters, digits and underscores, so it can be typed,
/// searched and mentioned without quoting. Stored lower-case and without the @.
/// </summary>
public static partial class Usernames
{
    public const int MinLength = 3;
    public const int MaxLength = 20;

    // Names that would confuse players (look official) or clash with the site's own words.
    private static readonly HashSet<string> Reserved =
    [
        "admin", "administrator", "mod", "moderator", "playhub", "system", "support", "staff", "official",
        "bot", "bots", "ai", "playhub_ai", "deleted", "anonymous", "null", "undefined", "me", "everyone",
    ];

    [GeneratedRegex("^[a-z0-9_]+$")]
    private static partial Regex Allowed();

    /// <summary>Trims, drops a leading @ and lower-cases. Does not validate.</summary>
    public static string Normalize(string? raw) => (raw ?? "").Trim().TrimStart('@').Trim().ToLowerInvariant();

    /// <summary>Why the (normalized) username can't be used, or null when it is fine.</summary>
    public static string? Problem(string username)
    {
        if (username.Any(char.IsWhiteSpace)) return "No spaces: use one word, for example tal_f.";
        if (username.Length > 0 && !Allowed().IsMatch(username)) return "Use only English letters, numbers and _.";
        if (username.Length < MinLength || username.Length > MaxLength) return $"Use {MinLength}-{MaxLength} characters.";
        if (username.All(c => c == '_' || char.IsDigit(c))) return "Include at least one letter.";
        if (Reserved.Contains(username)) return "That username is reserved. Try another one.";
        return null;
    }

    public static string TakenMessage(string username) => $"@{username} is already taken. Try another one.";
}
