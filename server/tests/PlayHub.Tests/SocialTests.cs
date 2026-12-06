using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlayHub.Api.Auth;
using PlayHub.Api.Data;

namespace PlayHub.Tests;

public class SocialTests(PlayHubFactory factory) : IClassFixture<PlayHubFactory>
{
    private static string Name(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..12];

    private async Task<(TestPlayer A, TestPlayer B)> FriendsAsync()
    {
        var a = await factory.LoginAsync(Name("Ana"));
        var b = await factory.LoginAsync(Name("Ben"));
        (await a.Http.PostAsJsonAsync("/api/friends/requests", new { userId = b.Id })).EnsureSuccessStatusCode();
        (await b.Http.PostAsync($"/api/friends/requests/{a.Id}/accept", null)).EnsureSuccessStatusCode();
        return (a, b);
    }

    [Fact]
    public async Task Live_counts_are_public_and_show_no_names()
    {
        var anonymous = factory.CreateClient();
        await using var a = await factory.LoginAsync(Name("Liv"));
        await a.ConnectAsync();
        // Other tests' players may still be connecting or leaving, so only check that this one is counted.
        // The server registers a connection just after the handshake, so give it a moment.
        var after = await anonymous.GetFromJsonAsync<JsonElement>("/api/live");
        for (var i = 0; i < 40 && after.GetProperty("online").GetInt32() < 1; i++)
        {
            await Task.Delay(50);
            after = await anonymous.GetFromJsonAsync<JsonElement>("/api/live");
        }
        Assert.True(after.GetProperty("online").GetInt32() >= 1);
        Assert.True(after.GetProperty("rooms").GetInt32() >= 0);
        Assert.True(after.TryGetProperty("playing", out _));
        Assert.DoesNotContain("Liv", after.GetRawText()); // counts only, never names
    }

    [Fact]
    public async Task Usernames_are_unique_one_word_and_searchable_with_or_without_the_at()
    {
        var name = Name("Tal");
        var handle = name.ToLowerInvariant();
        await using var tal = await factory.LoginAsync(name);
        await using var other = await factory.LoginAsync(Name("Oz"));

        // New accounts start without a username and are asked to pick one.
        var me = await tal.Http.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(JsonValueKind.Null, me.GetProperty("username").ValueKind);

        // Spaces and symbols are refused with a reason; a free one-word name is available, with or without the @.
        var spaced = await tal.Http.GetFromJsonAsync<JsonElement>("/api/usernames/tal%20f");
        Assert.False(spaced.GetProperty("available").GetBoolean());
        Assert.Contains("No spaces", spaced.GetProperty("reason").GetString());
        Assert.True((await tal.Http.GetFromJsonAsync<JsonElement>($"/api/usernames/@{name.ToUpperInvariant()}")).GetProperty("available").GetBoolean());

        var claim = await tal.Http.PutAsJsonAsync("/api/me/username", new { username = "@" + name.ToUpperInvariant() });
        claim.EnsureSuccessStatusCode();
        Assert.Equal(handle, (await tal.Http.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("username").GetString());

        // Someone else sees it as taken (any case) and can't claim it.
        var check = await other.Http.GetFromJsonAsync<JsonElement>($"/api/usernames/{name.ToUpperInvariant()}");
        Assert.False(check.GetProperty("available").GetBoolean());
        Assert.Contains("already taken", check.GetProperty("reason").GetString());
        var steal = await other.Http.PutAsJsonAsync("/api/me/username", new { username = handle });
        Assert.Equal(HttpStatusCode.BadRequest, steal.StatusCode);
        Assert.Contains("already taken", await steal.Content.ReadAsStringAsync());

        // Display names may now repeat.
        var rename = await other.Http.PatchAsJsonAsync("/api/me", new { displayName = name });
        Assert.Equal(HttpStatusCode.NoContent, rename.StatusCode);

        // Search: @handle, the plain handle, or an exact email (which is never shown back).
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.FirstAsync(u => u.Id == tal.Id);
            user.Email = $"{name}@Example.com";
            user.NormalizedEmail = UserService.NormalizeEmail(user.Email);
            await db.SaveChangesAsync();

            // An email already used by another account is not stored on a second one.
            var users = scope.ServiceProvider.GetRequiredService<UserService>();
            var twin = await users.FindOrCreateAsync("github", Guid.NewGuid().ToString(), name, $"{name}@example.com", null, CancellationToken.None);
            Assert.Null(twin.NormalizedEmail);
            Assert.Null(twin.Username);
        }
        var byHandle = await other.Http.GetFromJsonAsync<JsonElement>($"/api/users/search?q=@{handle[..5]}");
        Assert.Equal(handle, byHandle[0].GetProperty("username").GetString());
        var plain = await other.Http.GetFromJsonAsync<JsonElement>($"/api/users/search?q={handle}");
        Assert.Equal(tal.Id, plain[0].GetProperty("id").GetGuid()); // the exact username comes first
        var byEmail = await other.Http.GetFromJsonAsync<JsonElement>($"/api/users/search?q={name}@EXAMPLE.com");
        Assert.Equal(tal.Id, byEmail.EnumerateArray().Single().GetProperty("id").GetGuid());
        Assert.DoesNotContain("example.com", byEmail.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var partial = await other.Http.GetFromJsonAsync<JsonElement>($"/api/users/search?q={name}@example");
        Assert.Empty(partial.EnumerateArray());
    }

    [Theory]
    [InlineData("tal_f", null)]
    [InlineData("Tal F", "No spaces")]
    [InlineData("ta", "3-20")]
    [InlineData("tal-f", "only English letters")]
    [InlineData("טל", "only English letters")]
    [InlineData("12345", "at least one letter")]
    [InlineData("admin", "reserved")]
    public void Username_rules(string raw, string? problem)
    {
        var result = Usernames.Problem(Usernames.Normalize(raw));
        if (problem is null) Assert.Null(result);
        else Assert.Contains(problem, result);
    }

    [Fact]
    public async Task Friendship_needs_the_other_side_to_accept_and_can_be_removed()
    {
        await using var a = await factory.LoginAsync(Name("Ana"));
        await using var b = await factory.LoginAsync(Name("Ben"));

        var sent = await a.Http.PostAsJsonAsync("/api/friends/requests", new { userId = b.Id });
        Assert.Equal("Outgoing", (await sent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("relation").GetString());
        // The sender cannot accept their own request.
        Assert.Equal(HttpStatusCode.Conflict, (await a.Http.PostAsync($"/api/friends/requests/{b.Id}/accept", null)).StatusCode);
        // Not friends yet: no private chat.
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Http.PostAsJsonAsync($"/api/friends/{b.Id}/messages", new { text = "hi" })).StatusCode);

        var bView = await b.Http.GetFromJsonAsync<JsonElement>("/api/friends");
        Assert.Equal(a.Id, bView.GetProperty("incoming").EnumerateArray().Single().GetProperty("userId").GetGuid());
        Assert.Empty(bView.GetProperty("friends").EnumerateArray());

        (await b.Http.PostAsync($"/api/friends/requests/{a.Id}/accept", null)).EnsureSuccessStatusCode();
        var aView = await a.Http.GetFromJsonAsync<JsonElement>("/api/friends");
        Assert.Equal(b.Id, aView.GetProperty("friends").EnumerateArray().Single().GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.NoContent, (await b.Http.DeleteAsync($"/api/friends/{a.Id}")).StatusCode);
        Assert.Empty((await a.Http.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("friends").EnumerateArray());
    }

    [Fact]
    public async Task Friends_chat_privately_in_real_time_with_unread_counts()
    {
        var (a, b) = await FriendsAsync();
        await using var _a = a;
        await using var _b = b;
        await b.ConnectAsync();
        var received = new TaskCompletionSource<JsonElement>();
        b.Hub.On<JsonElement>("DirectMessage", m => received.TrySetResult(m));

        (await a.Http.PostAsJsonAsync($"/api/friends/{b.Id}/messages", new { text = "  rematch?  " })).EnsureSuccessStatusCode();
        var live = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("rematch?", live.GetProperty("text").GetString());

        var friend = (await b.Http.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("friends").EnumerateArray().Single();
        Assert.Equal(1, friend.GetProperty("unread").GetInt32());
        Assert.True(friend.GetProperty("online").GetBoolean() is false); // a has no live connection

        var history = await b.Http.GetFromJsonAsync<JsonElement>($"/api/friends/{a.Id}/messages");
        Assert.Single(history.EnumerateArray());
        await b.Http.PostAsync($"/api/friends/{a.Id}/read", null);
        friend = (await b.Http.GetFromJsonAsync<JsonElement>("/api/friends")).GetProperty("friends").EnumerateArray().Single();
        Assert.Equal(0, friend.GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Parties_hold_friends_have_a_chat_and_get_invited_into_a_locked_room()
    {
        var (a, b) = await FriendsAsync();
        await using var _a = a;
        await using var _b = b;
        await using var stranger = await factory.LoginAsync(Name("Cy"));

        // Only friends can be added.
        var bad = await a.Http.PostAsJsonAsync("/api/parties", new { name = "Squad", memberIds = new[] { stranger.Id } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var created = await a.Http.PostAsJsonAsync("/api/parties", new { name = "Squad", memberIds = new[] { b.Id } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var partyId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var bParties = await b.Http.GetFromJsonAsync<JsonElement>("/api/parties");
        var party = bParties.EnumerateArray().Single();
        Assert.Equal(2, party.GetProperty("members").GetArrayLength());
        Assert.Equal(1, party.GetProperty("unread").GetInt32()); // "… created the party."

        (await a.Http.PostAsJsonAsync($"/api/parties/{partyId}/messages", new { text = "gg all" })).EnsureSuccessStatusCode();
        var messages = await b.Http.GetFromJsonAsync<JsonElement>($"/api/parties/{partyId}/messages");
        Assert.Equal("gg all", messages[messages.GetArrayLength() - 1].GetProperty("text").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.GetAsync($"/api/parties/{partyId}/messages")).StatusCode);

        // Invite the party into a password room: b gets a live invite and joins without the password.
        await a.ConnectAsync();
        await b.ConnectAsync();
        var invited = new TaskCompletionSource<JsonElement>();
        b.Hub.On<JsonElement>("GameInvite", i => invited.TrySetResult(i));
        var room = await a.Hub.InvokeAsync<JsonElement>("CreateRoom", new { gameType = "tictactoe", password = "secret" });
        var code = room.GetProperty("room").GetProperty("code").GetString();

        var invite = await a.Http.PostAsJsonAsync("/api/invites", new { partyId });
        Assert.Equal(1, (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("delivered").GetInt32());
        var live = await invited.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(code, live.GetProperty("code").GetString());
        Assert.Equal("Squad", live.GetProperty("partyName").GetString());

        var joined = await b.Hub.InvokeAsync<JsonElement>("JoinRoom", code, (string?)null);
        Assert.Equal(2, joined.GetProperty("room").GetProperty("members").GetArrayLength());

        // A stranger still needs the password.
        await stranger.ConnectAsync();
        await Assert.ThrowsAsync<HubException>(() => stranger.Hub.InvokeAsync<JsonElement>("JoinRoom", code, (string?)null));

        // Leaving: the leader leaves, b becomes leader; the last one out deletes the party.
        (await a.Http.DeleteAsync($"/api/parties/{partyId}/members/{a.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(b.Id, (await b.Http.GetFromJsonAsync<JsonElement>("/api/parties"))[0].GetProperty("ownerId").GetGuid());
        (await b.Http.DeleteAsync($"/api/parties/{partyId}/members/{b.Id}")).EnsureSuccessStatusCode();
        Assert.Empty((await b.Http.GetFromJsonAsync<JsonElement>("/api/parties")).EnumerateArray());
    }

    [Fact]
    public async Task Contact_form_lands_in_the_admin_inbox_and_bots_are_ignored()
    {
        var anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add("X-PlayHub", "1");
        var subject = Name("Hello");
        var ok = await anonymous.PostAsJsonAsync("/api/contact", new { name = "Visitor", email = "visitor@example.com", subject, message = "I love the Backgammon board!" });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var invalid = await anonymous.PostAsJsonAsync("/api/contact", new { name = "V", email = "nope", subject = "", message = "hi" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var bot = await anonymous.PostAsJsonAsync("/api/contact", new { name = "Bot", email = "bot@example.com", subject = "spam!!", message = "buy things now please", website = "http://spam" });
        Assert.Equal(HttpStatusCode.NoContent, bot.StatusCode);

        await using var admin = await factory.LoginAsync(Name("Adm"), admin: true);
        var inbox = await admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/contact");
        var items = inbox.GetProperty("items").EnumerateArray().ToList();
        var mine = items.Single(i => i.GetProperty("subject").GetString() == subject);
        Assert.DoesNotContain(items, i => i.GetProperty("subject").GetString() == "spam!!");
        Assert.False(mine.GetProperty("read").GetBoolean());
        (await admin.Http.PostAsync($"/api/admin/contact/{mine.GetProperty("id").GetInt64()}/read", null)).EnsureSuccessStatusCode();

        await using var player = await factory.LoginAsync(Name("Pl"));
        Assert.Equal(HttpStatusCode.Forbidden, (await player.Http.GetAsync("/api/admin/contact")).StatusCode);

        // Without a Resend key the inbox says email alerts are off and which settings are missing; a test send explains why it can't.
        var email = await admin.Http.GetFromJsonAsync<JsonElement>("/api/admin/contact/email");
        Assert.False(email.GetProperty("enabled").GetBoolean());
        Assert.Contains("Contact__ResendApiKey", email.GetProperty("missing").EnumerateArray().Select(m => m.GetString()));
        var test = await admin.Http.PostAsync("/api/admin/contact/email/test", null);
        Assert.Equal(HttpStatusCode.Conflict, test.StatusCode);
        Assert.Contains("Contact__ResendApiKey", await test.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await player.Http.GetAsync("/api/admin/contact/email")).StatusCode);
    }

    [Fact]
    public async Task Deleting_an_account_removes_friendships_messages_and_party_membership()
    {
        var (a, b) = await FriendsAsync();
        await using var _b = b;
        (await a.Http.PostAsJsonAsync($"/api/friends/{b.Id}/messages", new { text = "bye" })).EnsureSuccessStatusCode();
        await a.Http.PostAsJsonAsync("/api/parties", new { name = "Duo", memberIds = new[] { b.Id } });

        var export = await a.Http.GetFromJsonAsync<JsonElement>("/api/me/export");
        Assert.Single(export.GetProperty("friends").EnumerateArray());
        Assert.Single(export.GetProperty("directMessages").EnumerateArray());

        Assert.Equal(HttpStatusCode.NoContent, (await a.Http.DeleteAsync("/api/me")).StatusCode);
        var view = await b.Http.GetFromJsonAsync<JsonElement>("/api/friends");
        Assert.Empty(view.GetProperty("friends").EnumerateArray());
        var party = (await b.Http.GetFromJsonAsync<JsonElement>("/api/parties")).EnumerateArray().Single();
        Assert.Equal(b.Id, party.GetProperty("ownerId").GetGuid());
        Assert.Single(party.GetProperty("members").EnumerateArray());
        await a.DisposeAsync();
    }
}
