using System.ComponentModel.DataAnnotations;

namespace PlayHub.Api;

public sealed class DatabaseOptions
{
    public const string Section = "Database";
    /// <summary>"Postgres" (default, production) or "Sqlite" (tests / zero-dependency local runs).</summary>
    [RegularExpression("^(Postgres|Sqlite)$")]
    public string Provider { get; set; } = "Postgres";
    public bool MigrateOnStartup { get; set; } = true;
}

public sealed class AuthOptions
{
    public const string Section = "Auth";
    /// <summary>Enables the password-less "dev login" form. Refused outside the Development environment.</summary>
    public bool DevLogin { get; set; }
    /// <summary>Lets players sign up and sign in with a @username and a password, besides Google and the others.</summary>
    public bool PasswordLogin { get; set; } = true;
    public ProviderOptions Google { get; set; } = new();
    public ProviderOptions Microsoft { get; set; } = new();
    public ProviderOptions GitHub { get; set; } = new();
    /// <summary>Emails that become admins on sign-in.</summary>
    public string[] AdminEmails { get; set; } = [];
}

public sealed class ProviderOptions
{
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

public static class AiProviders
{
    public const string None = "None";
    public const string Anthropic = "Anthropic";
    public const string Ollama = "Ollama";
}

public sealed class AiOptions
{
    public const string Section = "Ai";
    /// <summary>"Ollama" (local model), "Anthropic" (Claude API) or "None". Without a working model the app uses
    /// the built-in theme library and canned bot lines.</summary>
    [RegularExpression("^(None|Anthropic|Ollama)$")]
    public string Provider { get; set; } = AiProviders.Anthropic;

    /// <summary>Anthropic API key. Empty = the Anthropic provider is disabled.</summary>
    public string? AnthropicApiKey { get; set; }
    /// <summary>Claude model id (Anthropic provider). Haiku is the cheapest and plenty for short word lists and chat lines.</summary>
    [RegularExpression("^[A-Za-z0-9._:/-]{1,64}$")]
    public string Model { get; set; } = "claude-haiku-5-5";
    /// <summary>Price override in US dollars per million input tokens; needed for a Claude model the app has no price for.</summary>
    [Range(0, 1000)]
    public double? InputUsdPerMTok { get; set; }
    /// <summary>Price override in US dollars per million output tokens.</summary>
    [Range(0, 1000)]
    public double? OutputUsdPerMTok { get; set; }

    /// <summary>
    /// Spending caps (US dollars, UTC day / calendar month). Every call is checked against its worst-case cost
    /// before it is sent; over the cap, AI features use their non-AI fallbacks. Local models cost nothing.
    /// </summary>
    [Range(0, 10000)]
    public double DailyBudgetUsd { get; set; } = 0.5;
    [Range(0, 100000)]
    public double MonthlyBudgetUsd { get; set; } = 5;
    /// <summary>Hard limit on model calls per minute across the whole app (stops runaway loops).</summary>
    [Range(1, 10000)]
    public int MaxCallsPerMinute { get; set; } = 60;

    [Url]
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public string OllamaModel { get; set; } = "gemma4:e2b";
    /// <summary>How long Ollama keeps the model in memory after a request (Ollama duration, e.g. "10m").</summary>
    public string OllamaKeepAlive { get; set; } = "10m";

    /// <summary>Timeout for Bingo word generation (long lists; local models are slower).</summary>
    [Range(1, 300)]
    public int TimeoutSeconds { get; set; } = 45;
    /// <summary>Timeout for short texts: bot chat lines and Backgammon hints.</summary>
    [Range(1, 120)]
    public int ChatTimeoutSeconds { get; set; } = 20;
    /// <summary>How many AI theme generations one user may trigger per hour (cost control).</summary>
    [Range(1, 1000)]
    public int MaxRequestsPerUserPerHour { get; set; } = 10;
    /// <summary>Lets bots write chat lines with the AI model (canned lines otherwise).</summary>
    public bool BotChat { get; set; } = true;
}

public sealed class GameOptions
{
    public const string Section = "Games";
    [Range(1, 10000)]
    public int MaxRooms { get; set; } = 500;
    [Range(2, 100)]
    public int MaxBingoPlayers { get; set; } = 30;
    /// <summary>How long a disconnected player keeps their seat.</summary>
    [Range(5, 600)]
    public int ReconnectGraceSeconds { get; set; } = 60;
    /// <summary>Rooms with no activity for this long are closed.</summary>
    [Range(1, 1440)]
    public int IdleRoomMinutes { get; set; } = 120;
    /// <summary>Delay between "Start" and the first Bingo draw.</summary>
    [Range(0, 30)]
    public int BingoCountdownSeconds { get; set; } = 3;
    /// <summary>Tests only: a value below the normal 2-second minimum replaces every room's draw interval, so games finish fast.</summary>
    [Range(0, 60)]
    public double MinDrawIntervalSeconds { get; set; } = 2;
    /// <summary>How often bots get a chance to act.</summary>
    [Range(10, 5000)]
    public int BotTickMilliseconds { get; set; } = 200;
    /// <summary>Most bots one Bingo room may hold.</summary>
    [Range(0, 29)]
    public int MaxBingoBots { get; set; } = 8;
    /// <summary>Multiplies bot "thinking" delays (tests set it to 0 to run fast).</summary>
    [Range(0, 10)]
    public double BotSpeedFactor { get; set; } = 1;

    /// <summary>Seconds for each Backgammon decision (roll or double, the moves, answering a double). 0 = no limit.</summary>
    [Range(0, 3600)]
    public int BackgammonTurnSeconds { get; set; } = 60;

    /// <summary>How long Story Duel shows a round's results before the next round.</summary>
    [Range(0, 60)]
    public double StoryResultsSeconds { get; set; } = 9;
}

public sealed class RetentionOptions
{
    public const string Section = "Retention";
    /// <summary>Game history older than this is deleted. 0 = keep forever.</summary>
    [Range(0, 36500)]
    public int GameHistoryDays { get; set; } = 730;
    [Range(0, 36500)]
    public int AuditLogDays { get; set; } = 365;
    /// <summary>AI-generated themes not reused for this long are deleted. 0 = keep forever.</summary>
    [Range(0, 36500)]
    public int AiThemeDays { get; set; } = 180;
    /// <summary>The AI call log (prompts, answers, feedback, test-bench runs) is deleted after this many days. 0 = keep forever.</summary>
    [Range(0, 36500)]
    public int AiLogDays { get; set; } = 90;
    /// <summary>Private and party chat messages older than this are deleted. 0 = keep forever.</summary>
    [Range(0, 36500)]
    public int ChatMessageDays { get; set; } = 365;
    /// <summary>Contact-form messages older than this are deleted. 0 = keep forever.</summary>
    [Range(0, 36500)]
    public int ContactMessageDays { get; set; } = 365;
}

public sealed class ContactOptions
{
    public const string Section = "Contact";
    /// <summary>Optional: a Resend API key to also email each contact message. Without it messages only go to Admin → Inbox.</summary>
    public string? ResendApiKey { get; set; }
    /// <summary>Where contact messages are emailed (with a Resend key).</summary>
    [EmailAddress]
    public string? NotifyEmail { get; set; }
    /// <summary>The sender, on a domain verified in Resend (the default only reaches the Resend account's own address).</summary>
    public string FromEmail { get; set; } = "PlayHub <onboarding@resend.dev>";
}
