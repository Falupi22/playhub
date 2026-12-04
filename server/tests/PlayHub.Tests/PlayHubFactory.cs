using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace PlayHub.Tests;

/// <summary>Runs the real app in-process on an in-memory SQLite database.</summary>
public class PlayHubFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString = $"Data Source=playhub-test-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private readonly SqliteConnection _keepAlive;

    public PlayHubFactory()
    {
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", _connectionString);
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Auth:DevLogin", "true");
        builder.UseSetting("Ai:AnthropicApiKey", "");
        builder.UseSetting("Ai:Provider", "None");
        builder.UseSetting("Games:BingoCountdownSeconds", "0");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _keepAlive.Dispose();
    }

    public async Task<TestPlayer> LoginAsync(string name, bool admin = false)
    {
        var http = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        http.DefaultRequestHeaders.Add("X-PlayHub", "1");
        var response = await http.PostAsJsonAsync("/api/auth/dev-login", new { displayName = name, asAdmin = admin });
        response.EnsureSuccessStatusCode();
        var cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(v => v.Split(';')[0]));
        http.DefaultRequestHeaders.Add("Cookie", cookie);
        var me = await http.GetFromJsonAsync<JsonElement>("/api/me");
        return new TestPlayer(this, http, cookie, me.GetProperty("id").GetGuid(), name);
    }

    public HubConnection CreateHub(string cookie) => new HubConnectionBuilder()
        .WithUrl(new Uri(Server.BaseAddress, "/hubs/game"), o =>
        {
            o.HttpMessageHandlerFactory = _ => Server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
            o.Headers["Cookie"] = cookie;
        })
        .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
        .Build();
}

/// <summary>Same app with instant bots and fast Bingo draws, for games against bots.</summary>
public sealed class FastBotsFactory : PlayHubFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Games:BotSpeedFactor", "0");
        builder.UseSetting("Games:BotTickMilliseconds", "20");
        builder.UseSetting("Games:MinDrawIntervalSeconds", "0.1");
    }
}

public sealed class TestPlayer(PlayHubFactory factory, HttpClient http, string cookie, Guid id, string name) : IAsyncDisposable
{
    private readonly List<JsonElement> _snapshots = [];
    private readonly List<JsonElement> _chat = [];
    private HubConnection? _hub;

    public HttpClient Http { get; } = http;
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public HubConnection Hub => _hub ?? throw new InvalidOperationException("Call ConnectAsync first.");

    public async Task ConnectAsync()
    {
        _hub = factory.CreateHub(cookie);
        _hub.On<JsonElement>("RoomUpdated", s => { lock (_snapshots) _snapshots.Add(s.Clone()); });
        _hub.On<JsonElement>("ChatMessage", m => { lock (_chat) _chat.Add(m.Clone()); });
        await _hub.StartAsync();
    }

    public JsonElement? LatestSnapshot()
    {
        lock (_snapshots)
            return _snapshots.Count == 0 ? null : _snapshots.MaxBy(s => s.GetProperty("version").GetInt64());
    }

    public async Task<JsonElement> WaitForSnapshotAsync(Func<JsonElement, bool> predicate, int timeoutMs = 8000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            lock (_snapshots)
            {
                var match = _snapshots.LastOrDefault(predicate);
                if (match.ValueKind != JsonValueKind.Undefined) return match;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException($"{Name}: no matching snapshot. Latest: {LatestSnapshot()}");
    }

    public async Task<JsonElement> WaitForChatAsync(Func<JsonElement, bool> predicate, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            lock (_chat)
            {
                var match = _chat.FirstOrDefault(predicate);
                if (match.ValueKind != JsonValueKind.Undefined) return match;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException($"{Name}: no matching chat message.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_hub is not null) await _hub.DisposeAsync();
        Http.Dispose();
    }
}

public static class Eventually
{
    public static async Task<T> GetAsync<T>(Func<Task<T>> get, Func<T, bool> until, int timeoutMs = 8000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        T value;
        do
        {
            value = await get();
            if (until(value)) return value;
            await Task.Delay(100);
        } while (DateTime.UtcNow < deadline);
        return value;
    }
}
