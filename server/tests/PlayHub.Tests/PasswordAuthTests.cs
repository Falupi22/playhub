using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PlayHub.Tests;

public class PasswordAuthTests(PlayHubFactory factory) : IClassFixture<PlayHubFactory>
{
    private HttpClient Client()
    {
        var http = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        http.DefaultRequestHeaders.Add("X-PlayHub", "1");
        return http;
    }

    private static string NewName() => $"pw_{Guid.NewGuid():N}"[..14];

    [Fact]
    public async Task Sign_up_then_sign_in_with_the_username_and_password()
    {
        var name = NewName();
        var signUp = Client();
        var created = await signUp.PostAsJsonAsync("/api/auth/register", new { username = "@" + name.ToUpperInvariant(), password = "correct horse 1", displayName = "Pat" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Signed in straight away, with the @username already set (no "pick a username" step).
        var me = await signUp.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(name, me.GetProperty("username").GetString());
        Assert.Equal("Pat", me.GetProperty("displayName").GetString());

        var other = Client();
        Assert.Equal(HttpStatusCode.NoContent, (await other.PostAsJsonAsync("/api/auth/password-login", new { username = name, password = "correct horse 1" })).StatusCode);
        Assert.Equal(name, (await other.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("username").GetString());

        // The hash never leaves the server, not even in the player's own data export.
        Assert.DoesNotContain("PasswordHash", await other.GetStringAsync("/api/me/export"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_username_get_the_same_answer()
    {
        var name = NewName();
        await Client().PostAsJsonAsync("/api/auth/register", new { username = name, password = "a good password" });

        var wrong = await Client().PostAsJsonAsync("/api/auth/password-login", new { username = name, password = "not it at all" });
        var unknown = await Client().PostAsJsonAsync("/api/auth/password-login", new { username = NewName(), password = "a good password" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Contains("Wrong username or password", await wrong.Content.ReadAsStringAsync());
        Assert.Contains("Wrong username or password", await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Taken_usernames_spaces_and_short_passwords_are_refused_with_a_reason()
    {
        var name = NewName();
        Assert.Equal(HttpStatusCode.Created, (await Client().PostAsJsonAsync("/api/auth/register", new { username = name, password = "first account" })).StatusCode);

        var taken = await Client().PostAsJsonAsync("/api/auth/register", new { username = name, password = "second account" });
        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
        Assert.Contains("already taken", await taken.Content.ReadAsStringAsync());

        var spaces = await Client().PostAsJsonAsync("/api/auth/register", new { username = "two words", password = "long enough" });
        Assert.Contains("No spaces", await spaces.Content.ReadAsStringAsync());

        var shortPassword = await Client().PostAsJsonAsync("/api/auth/register", new { username = NewName(), password = "short" });
        Assert.Contains("at least 8", await shortPassword.Content.ReadAsStringAsync());

        var available = await Client().GetFromJsonAsync<JsonElement>($"/api/auth/username-available/{name}");
        Assert.False(available.GetProperty("available").GetBoolean());
        Assert.True((await Client().GetFromJsonAsync<JsonElement>($"/api/auth/username-available/{NewName()}")).GetProperty("available").GetBoolean());
        Assert.True((await Client().GetFromJsonAsync<JsonElement>("/api/auth/providers")).GetProperty("password").GetBoolean());
    }

    [Fact]
    public async Task Guessing_a_password_is_slowed_down()
    {
        var name = NewName();
        await Client().PostAsJsonAsync("/api/auth/register", new { username = name, password = "the real one" });
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 12; i++)
            statuses.Add((await Client().PostAsJsonAsync("/api/auth/password-login", new { username = name, password = $"guess {i} wrong" })).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
        // Even the right password waits until the window passes.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Client().PostAsJsonAsync("/api/auth/password-login", new { username = name, password = "the real one" })).StatusCode);
    }
}
