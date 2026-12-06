using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace PlayHub.PlayTest;

/// <summary>One simulated player: a cookie-holding HTTP client plus a SignalR connection that records everything pushed to it.</summary>
public sealed class Player : IAsyncDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly Uri _baseUrl;
    private readonly CookieContainer _cookies = new();
    private readonly HttpClient _http;
    private readonly object _gate = new();
    private readonly List<JsonElement> _chat = [];
    private readonly List<JsonElement> _dms = [];
    private readonly List<JsonElement> _partyMessages = [];
    private readonly List<JsonElement> _invites = [];
    private readonly List<JsonElement> _typing = [];
    private JsonElement? _snapshot;
    private long _snapshotVersion = -1;
    private HubConnection? _hub;

    public string Username { get; }
    public string DisplayName { get; }
    public string Persona { get; }
    public Guid Id { get; private set; }
    public int FriendsChanged;
    public int PartiesChanged;
    public int Reconnects;

    public Player(Uri baseUrl, string username, string displayName, string persona)
    {
        _baseUrl = baseUrl;
        Username = username;
        DisplayName = displayName;
        Persona = persona;
        _http = new HttpClient(new HttpClientHandler { CookieContainer = _cookies, UseCookies = true }) { BaseAddress = baseUrl, Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.Add("X-PlayHub", "1"); // the server's CSRF guard
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PlayHub-PlayTest/1.0");
    }

    public HubConnection Hub => _hub ?? throw new InvalidOperationException("Not connected.");

    private readonly HashSet<Guid> _botIds = [];
    /// <summary>Every bot seen in this player's rooms, to tell bot chat lines apart.</summary>
    public HashSet<Guid> SeenBotIds { get { lock (_gate) return [.. _botIds]; } }

    private void NoteBots(JsonElement room)
    {
        foreach (var m in room.GetProperty("members").EnumerateArray())
            if (m.GetProperty("isBot").GetBoolean()) _botIds.Add(m.GetProperty("userId").GetGuid());
    }

    /// <summary>Creating or joining a room returns its state directly; later changes arrive as RoomUpdated.</summary>
    public void Accept(JsonElement room)
    {
        var v = room.GetProperty("version").GetInt64();
        lock (_gate)
        {
            NoteBots(room);
            if (_snapshot is not { } current || current.GetProperty("code").GetString() != room.GetProperty("code").GetString() || v >= _snapshotVersion)
            {
                _snapshot = room.Clone();
                _snapshotVersion = v;
            }
        }
    }
    public JsonElement? Snapshot { get { lock (_gate) return _snapshot; } }

    // ------------------------------------------------------------------ account
    /// <summary>Signs in; creates the account first if it doesn't exist. Returns true when it was created now.</summary>
    public async Task<bool> SignInOrRegisterAsync(string password)
    {
        var login = await _http.PostAsJsonAsync("/api/auth/password-login", new { username = Username, password });
        var created = false;
        if (login.StatusCode == HttpStatusCode.Unauthorized)
        {
            var register = await _http.PostAsJsonAsync("/api/auth/register", new { username = Username, password, displayName = DisplayName });
            if (!register.IsSuccessStatusCode) throw new PlayTestException($"sign-up of @{Username} failed: {(int)register.StatusCode} {await register.Content.ReadAsStringAsync()}");
            created = true;
        }
        else if (!login.IsSuccessStatusCode)
        {
            throw new PlayTestException($"sign-in of @{Username} failed: {(int)login.StatusCode} {await login.Content.ReadAsStringAsync()}");
        }
        var me = await GetAsync("/api/me");
        Id = me.GetProperty("id").GetGuid();
        return created;
    }

    public async Task ConnectAsync()
    {
        _hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_baseUrl, "/hubs/game"), o =>
            {
                o.Cookies = _cookies;
                o.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling;
            })
            .WithAutomaticReconnect()
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        _hub.On<JsonElement>("RoomUpdated", s =>
        {
            var v = s.GetProperty("version").GetInt64();
            lock (_gate)
            {
                NoteBots(s);
                if (v >= _snapshotVersion || s.GetProperty("code").GetString() != _snapshot?.GetProperty("code").GetString()) { _snapshot = s.Clone(); _snapshotVersion = v; }
            }
        });
        _hub.On<JsonElement>("ChatMessage", m => { lock (_gate) _chat.Add(Stamp(m)); });
        _hub.On<JsonElement>("DirectMessage", m => { lock (_gate) _dms.Add(Stamp(m)); });
        _hub.On<JsonElement>("PartyMessage", m => { lock (_gate) _partyMessages.Add(Stamp(m)); });
        _hub.On<JsonElement>("GameInvite", m => { lock (_gate) _invites.Add(Stamp(m)); });
        _hub.On<JsonElement>("Typing", m => { lock (_gate) _typing.Add(Stamp(m)); });
        _hub.On<JsonElement>("LeftRoom", _ => { lock (_gate) { _snapshot = null; _snapshotVersion = -1; } });
        _hub.On("FriendsChanged", () => Interlocked.Increment(ref FriendsChanged));
        _hub.On("PartiesChanged", () => Interlocked.Increment(ref PartiesChanged));
        _hub.Reconnected += _ => { Interlocked.Increment(ref Reconnects); return Task.CompletedTask; };
        await _hub.StartAsync();
    }

    /// <summary>Drops the connection and connects again, like closing and reopening the tab.</summary>
    public async Task ReconnectAsync()
    {
        if (_hub is not null) await _hub.DisposeAsync();
        lock (_gate) { _snapshot = null; _snapshotVersion = -1; }
        await ConnectAsync();
    }

    // Adds the time we received the push, to measure delivery delay.
    private static JsonElement Stamp(JsonElement m)
    {
        var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(m.GetRawText())!;
        dict["_receivedAt"] = JsonSerializer.SerializeToElement(DateTimeOffset.UtcNow);
        return JsonSerializer.SerializeToElement(dict);
    }

    // ------------------------------------------------------------------ http
    public async Task<JsonElement> GetAsync(string path)
    {
        using var r = await _http.GetAsync(path);
        await Ensure(r, "GET " + path);
        return await r.Content.ReadFromJsonAsync<JsonElement>(Json);
    }

    public async Task<JsonElement?> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var req = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body, options: Json) };
        using var r = await _http.SendAsync(req);
        await Ensure(r, $"{method} {path}");
        return r.StatusCode == HttpStatusCode.NoContent || r.Content.Headers.ContentLength == 0 ? null : await r.Content.ReadFromJsonAsync<JsonElement>(Json);
    }

    public Task<JsonElement?> PostAsync(string path, object? body = null) => SendAsync(HttpMethod.Post, path, body ?? new { });
    public Task<JsonElement?> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path);

    private static async Task Ensure(HttpResponseMessage r, string what)
    {
        if (r.IsSuccessStatusCode) return;
        var body = await r.Content.ReadAsStringAsync();
        throw new PlayTestException($"{what} → {(int)r.StatusCode} {Trim(body)}", (int)r.StatusCode);
    }

    public static string Trim(string s) => s.Length > 300 ? s[..300] + "…" : s;

    // ------------------------------------------------------------------ waiting
    public async Task<JsonElement> WaitForSnapshotAsync(Func<JsonElement, bool> until, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var s = Snapshot;
            if (s is { } snap && until(snap)) return snap;
            await Task.Delay(100);
        }
        throw new PlayTestException($"@{Username}: timed out waiting for {what}");
    }

    private async Task<JsonElement> WaitInAsync(List<JsonElement> list, Func<JsonElement, bool> match, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            lock (_gate)
            {
                var found = list.FirstOrDefault(match);
                if (found.ValueKind != JsonValueKind.Undefined) return found;
            }
            await Task.Delay(80);
        }
        throw new PlayTestException($"@{Username}: no {what} within {timeout.TotalSeconds:0}s");
    }

    public Task<JsonElement> WaitForChatAsync(Func<JsonElement, bool> m, TimeSpan t, string what) => WaitInAsync(_chat, m, t, what);
    public Task<JsonElement> WaitForDmAsync(Func<JsonElement, bool> m, TimeSpan t, string what) => WaitInAsync(_dms, m, t, what);
    public Task<JsonElement> WaitForPartyMessageAsync(Func<JsonElement, bool> m, TimeSpan t, string what) => WaitInAsync(_partyMessages, m, t, what);
    public Task<JsonElement> WaitForInviteAsync(Func<JsonElement, bool> m, TimeSpan t, string what) => WaitInAsync(_invites, m, t, what);
    public Task<JsonElement> WaitForTypingAsync(Func<JsonElement, bool> m, TimeSpan t, string what) => WaitInAsync(_typing, m, t, what);

    public IReadOnlyList<JsonElement> ChatSince(DateTimeOffset since)
    {
        lock (_gate) return _chat.Where(c => c.GetProperty("_receivedAt").GetDateTimeOffset() >= since).ToList();
    }

    public void ClearInbox()
    {
        lock (_gate) { _chat.Clear(); _dms.Clear(); _partyMessages.Clear(); _invites.Clear(); _typing.Clear(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_hub is not null) await _hub.DisposeAsync();
        _http.Dispose();
    }
}

public sealed class PlayTestException(string message, int status = 0) : Exception(message)
{
    public int Status { get; } = status;
}
