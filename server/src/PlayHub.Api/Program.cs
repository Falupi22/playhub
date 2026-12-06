using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using PlayHub.Api;
using PlayHub.Api.Ai;
using PlayHub.Api.Auth;
using PlayHub.Api.Data;
using PlayHub.Api.Endpoints;
using PlayHub.Api.Games.Backgammon;
using PlayHub.Api.Games.Bingo;
using PlayHub.Api.Games.Bots;
using PlayHub.Api.Ops;
using PlayHub.Api.Rooms;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------------------------------------------------------------- configuration (validated at start-up)
builder.Services.AddOptions<DatabaseOptions>().Bind(config.GetSection(DatabaseOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<AuthOptions>().Bind(config.GetSection(AuthOptions.Section));
builder.Services.AddOptions<AiOptions>().Bind(config.GetSection(AiOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<GameOptions>().Bind(config.GetSection(GameOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<RetentionOptions>().Bind(config.GetSection(RetentionOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<ContactOptions>().Bind(config.GetSection(ContactOptions.Section))
    // Also accept the names the portfolio site uses, so one set of Resend variables works for both.
    .PostConfigure(o =>
    {
        if (string.IsNullOrWhiteSpace(o.ResendApiKey)) o.ResendApiKey = config["RESEND_API_KEY"];
        if (string.IsNullOrWhiteSpace(o.NotifyEmail)) o.NotifyEmail = config["CONTACT_TO"];
        if (config["CONTACT_FROM"] is { Length: > 0 } from && config["Contact:FromEmail"] is null) o.FromEmail = from;
    })
    .ValidateDataAnnotations().ValidateOnStart();

var dbOptions = config.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
var authOptions = config.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
// ConnectionStrings:Default, or what PaaS hosts such as Railway provide: DATABASE_URL / DATABASE_PRIVATE_URL
// (postgresql://user:pass@host:port/db) or the PGHOST/PGUSER/PGPASSWORD/PGDATABASE/PGPORT variables.
var connectionString = DatabaseUrl.Resolve(config)
    ?? throw new InvalidOperationException(DatabaseUrl.MissingMessage(config));

// PaaS hosts tell the app which port to listen on.
if (config["PORT"] is { Length: > 0 } port && int.TryParse(port, out var portNumber))
    builder.WebHost.UseUrls($"http://+:{portNumber}");
if (authOptions.DevLogin && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Auth:DevLogin must not be enabled outside Development.");

// ---------------------------------------------------------------- data
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (dbOptions.Provider == "Sqlite") o.UseSqlite(connectionString);
    else o.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(3));
});

// Cookie encryption keys must survive restarts, otherwise everyone is signed out on each deploy.
// A folder (a docker volume) when one is configured, otherwise the database, which works on hosts without volumes.
var keysPath = config["DataProtection:KeysPath"];
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PlayHub");
if (!string.IsNullOrWhiteSpace(keysPath)) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
else dataProtection.PersistKeysToDbContext<AppDbContext>();

// ---------------------------------------------------------------- auth
builder.Services.AddMemoryCache();
builder.Services.AddScoped<UserService>();
builder.Services.AddPlayHubAuth(authOptions);

// ---------------------------------------------------------------- games & real time
// AI: a local Ollama model or Claude; every feature falls back to non-AI behaviour when the model is off or slow.
var aiOptions = config.GetSection(AiOptions.Section).Get<AiOptions>() ?? new AiOptions();
switch (aiOptions.Provider)
{
    case AiProviders.Ollama:
        builder.Services.AddHttpClient<ILlm, OllamaLlm>(c =>
        {
            c.BaseAddress = new Uri(aiOptions.OllamaUrl.TrimEnd('/') + "/");
            c.Timeout = TimeSpan.FromMinutes(3);
        });
        builder.Services.AddHostedService<LlmWarmup>();
        break;
    case AiProviders.Anthropic:
        builder.Services.AddSingleton<ILlm, AnthropicLlm>();
        break;
    default:
        builder.Services.AddSingleton<ILlm, DisabledLlm>();
        break;
}
if (aiOptions.Provider == AiProviders.Anthropic && !string.IsNullOrWhiteSpace(aiOptions.AnthropicApiKey)
    && AiPricing.For(AiProviders.Anthropic, aiOptions.Model, aiOptions) is null)
{
    // Fail fast: without a price the spending cap cannot protect the bill.
    throw new InvalidOperationException(
        $"No price is known for Ai:Model '{aiOptions.Model}'. Use a listed Claude model or set Ai:InputUsdPerMTok and Ai:OutputUsdPerMTok.");
}
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AiBudget>();
builder.Services.AddSingleton<AiGateway>();
builder.Services.AddSingleton<BotChatWriter>();
builder.Services.AddSingleton<AiEvalService>();
builder.Services.AddSingleton<IWordGenerator, AiWordGenerator>();
builder.Services.AddSingleton<BackgammonCoach>();
builder.Services.AddSingleton<PlayHub.Api.Games.AiGames.AiGameHost>();
builder.Services.AddSingleton<BotChatQueue>();
builder.Services.AddSingleton<BingoWordService>();
builder.Services.AddSingleton<GameResultQueue>();
builder.Services.AddSingleton<RoomService>();
builder.Services.AddScoped<PlayHub.Api.Social.SocialService>();
builder.Services.AddHttpClient("resend", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<ContactMailer>();
builder.Services.AddSingleton<ConnectionRegistry>();
builder.Services.AddHostedService<GameResultWriter>();
builder.Services.AddHostedService<RoomSweeper>();
builder.Services.AddHostedService<BotDriver>();
builder.Services.AddHostedService<BotChatWorker>();
builder.Services.AddHostedService<RetentionService>();

var signalR = builder.Services.AddSignalR(o =>
{
    o.MaximumReceiveMessageSize = 16 * 1024;
    o.EnableDetailedErrors = builder.Environment.IsDevelopment();
    Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter<HubErrorLogFilter>(o);
}).AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Only needed when running more than one server instance (see docs/ARCHITECTURE.md → Scaling).
var redis = config.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redis)) signalR.AddStackExchangeRedis(redis, o => o.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("playhub"));

// ---------------------------------------------------------------- HTTP pipeline services
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    // Behind a reverse proxy in a private network (docker compose / PaaS). Narrow this if the app is reachable directly.
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
    {
        var who = http.User.GetUserId() is var id && id != Guid.Empty ? id.ToString() : http.Connection.RemoteIpAddress?.ToString() ?? "anon";
        // The real-time connection gets its own, much higher ceiling: with the long-polling fallback every server push is
        // a new HTTP request, and fast games (e.g. against bots) would otherwise be cut off. Hub actions have their own limits.
        return http.Request.Path.StartsWithSegments("/hubs")
            ? RateLimitPartition.GetFixedWindowLimiter("hub:" + who, _ => new FixedWindowRateLimiterOptions { PermitLimit = 6000, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
            : RateLimitPartition.GetFixedWindowLimiter(who, _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    });
});

var app = builder.Build();

await DbInitializer.InitializeAsync(app.Services);

// Say once at start-up whether contact messages are emailed, so a missing setting isn't a silent mystery.
var mailer = app.Services.GetRequiredService<ContactMailer>();
if (mailer.IsConfigured) app.Logger.LogInformation("Contact form emails go to {To} from {From}", mailer.NotifyEmail, mailer.FromEmail);
else app.Logger.LogWarning("Contact form emails are off (missing {Missing}); messages only appear in Admin → Inbox", string.Join(", ", mailer.Missing));

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
}
app.UseStatusCodePages();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h.ContentSecurityPolicy =
        "default-src 'self'; img-src 'self' data: https:; style-src 'self' 'unsafe-inline'; script-src 'self'; " +
        "connect-src 'self' ws: wss:; font-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseMiddleware<RequestGuardMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });

app.MapAuthEndpoints();
app.MapPlayerEndpoints();
app.MapAdminEndpoints();
app.MapAiEndpoints();
app.MapSocialEndpoints();
app.MapContactEndpoints();
// Public "is anyone around?" numbers for the home page. No names, just counts.
app.MapGet("/api/live", (ConnectionRegistry connections, RoomService rooms) =>
    Results.Ok(new { online = connections.OnlineUsers, rooms = rooms.RoomCount, playing = rooms.PlayingByGame() }));
app.MapHub<GameHub>("/hubs/game");

// Unknown /api routes are real 404s; everything else is the single-page app.
app.MapFallback("/api/{**rest}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
