using System.Text.Json;

namespace PlayHub.PlayTest;

/// <summary>Friends, private chat and parties.</summary>
public sealed partial class Scenarios
{
    private async Task<string?> EnsureFriendsAsync(Player a, Player b)
    {
        var mine = await a.GetAsync("/api/friends");
        if (mine.GetProperty("friends").EnumerateArray().Any(f => f.GetProperty("id").GetGuid() == b.Id)) return "already friends";
        if (mine.GetProperty("incoming").EnumerateArray().Any(r => r.GetProperty("userId").GetGuid() == b.Id))
        {
            await a.PostAsync($"/api/friends/requests/{b.Id}/accept");
            return "accepted a waiting request";
        }

        // Find them the way a person would: by @username.
        var found = await a.GetAsync($"/api/users/search?q={Uri.EscapeDataString("@" + b.Username)}");
        if (!found.EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == b.Id)) throw new PlayTestException($"search for @{b.Username} didn't find them");

        var before = b.FriendsChanged;
        await a.PostAsync("/api/friends/requests", new { userId = b.Id });
        await Until(() => b.FriendsChanged > before, Push, $"@{b.Username} to be told about the request");
        await Think();
        await b.PostAsync($"/api/friends/requests/{a.Id}/accept");
        await Until(async () => (await a.GetAsync("/api/friends")).GetProperty("friends").EnumerateArray().Any(f => f.GetProperty("id").GetGuid() == b.Id),
            Short, "the friendship on both lists");
        return "found by @username, request sent and accepted";
    }

    private async Task SocialAsync(int cycle)
    {
        // Private chats along the ring, both ways, with delivery time.
        for (var i = 0; i + 1 < N; i++)
        {
            var (a, b) = (P(i), P(i + 1));
            await report.Step("Friend chat", $"{a.Username} ↔ {b.Username} private messages", async () =>
            {
                var d1 = await DirectAsync(a, b);
                await Think();
                var d2 = await DirectAsync(b, a);
                var history = await b.GetAsync($"/api/friends/{a.Id}/messages");
                if (history.GetArrayLength() < 2) throw new PlayTestException("conversation history is missing messages");
                await b.PostAsync($"/api/friends/{a.Id}/read");
                return $"delivered in {d1:0} ms and {d2:0} ms";
            });
        }

        // Unfriend and befriend again; a declined request leaves no trace.
        if (N >= 3)
        {
            await report.Step("Friends", $"{P(1).Username} unfriends {P(2).Username}, then they make up", async () =>
            {
                await P(1).DeleteAsync($"/api/friends/{P(2).Id}");
                await Until(async () => !(await P(2).GetAsync("/api/friends")).GetProperty("friends").EnumerateArray().Any(f => f.GetProperty("id").GetGuid() == P(1).Id),
                    Short, "the friendship to disappear for both");
                return await EnsureFriendsAsync(P(2), P(1));
            });
        }
        if (N >= 6)
        {
            await report.Step("Friends", $"{P(5).Username} declines a request from {P(3).Username}", async () =>
            {
                await P(3).PostAsync("/api/friends/requests", new { userId = P(5).Id });
                await Until(async () => (await P(5).GetAsync("/api/friends")).GetProperty("incoming").EnumerateArray().Any(r => r.GetProperty("userId").GetGuid() == P(3).Id),
                    Short, "the incoming request");
                await P(5).DeleteAsync($"/api/friends/{P(3).Id}");
                var outgoing = (await P(3).GetAsync("/api/friends")).GetProperty("outgoing");
                if (outgoing.EnumerateArray().Any(r => r.GetProperty("userId").GetGuid() == P(5).Id)) throw new PlayTestException("the declined request still shows as sent");
                return null;
            });
        }

        // A party: Ana with the next three; another friend is added, then leaves; everyone talks in the party chat.
        var members = players.Skip(1).Take(Math.Min(3, N - 1)).ToList();
        await report.Step("Party", $"{P(0).Username} creates a party with {string.Join(", ", members.Select(m => m.Username))}", async () =>
        {
            var created = await P(0).PostAsync("/api/parties", new { name = $"Game night {cycle}", memberIds = members.Select(m => m.Id).ToArray() });
            _partyId = created!.Value.GetProperty("id").GetGuid();
            foreach (var m in members)
                await Until(async () => (await m.GetAsync("/api/parties")).EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == _partyId), Short, $"@{m.Username} to see the party");
            return null;
        });
        if (_partyId is not { } party) return;

        var everyone = members.Prepend(P(0)).ToList();
        await report.Step("Party", "everyone talks in the party chat", async () =>
        {
            var delays = new List<double>();
            foreach (var speaker in everyone)
            {
                var text = $"{Say("party")} ({speaker.DisplayName.Split(' ')[0]})";
                var sent = DateTimeOffset.UtcNow;
                await speaker.PostAsync($"/api/parties/{party}/messages", new { text });
                foreach (var listener in everyone.Where(x => x != speaker))
                {
                    var got = await listener.WaitForPartyMessageAsync(m => m.GetProperty("text").GetString() == text, Push, "party message");
                    var ms = (got.GetProperty("_receivedAt").GetDateTimeOffset() - sent).TotalMilliseconds;
                    delays.Add(ms);
                    report.Delay("party chat", ms);
                }
                await Think(0.5, 2);
            }
            return $"{delays.Count} deliveries, slowest {delays.Max():0} ms";
        });
        if (N >= 5)
        {
            await report.Step("Party", $"{P(4).Username} is added, then leaves", async () =>
            {
                await P(0).PostAsync($"/api/parties/{party}/members", new { userId = P(4).Id });
                await Until(async () => (await P(4).GetAsync("/api/parties")).EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == party), Short, "the new member to see the party");
                await Think();
                await P(4).DeleteAsync($"/api/parties/{party}/members/{P(4).Id}");
                var view = (await P(0).GetAsync("/api/parties")).EnumerateArray().First(x => x.GetProperty("id").GetGuid() == party);
                if (view.GetProperty("members").EnumerateArray().Any(m => m.GetProperty("id").GetGuid() == P(4).Id)) throw new PlayTestException("member still listed after leaving");
                return null;
            });
        }
    }

    private async Task<double> DirectAsync(Player from, Player to)
    {
        var text = $"{Say("dm")} · {Guid.NewGuid().ToString()[..4]}";
        var sent = DateTimeOffset.UtcNow;
        await from.PostAsync($"/api/friends/{to.Id}/messages", new { text });
        var got = await to.WaitForDmAsync(m => m.GetProperty("text").GetString() == text, Push, "private message");
        var ms = (got.GetProperty("_receivedAt").GetDateTimeOffset() - sent).TotalMilliseconds;
        report.Delay("friend chat", ms);
        return ms;
    }

    private async Task LeavePartyAsync()
    {
        if (_partyId is not { } party) return;
        foreach (var p in players)
            try { await p.DeleteAsync($"/api/parties/{party}/members/{p.Id}"); } catch { /* not a member */ }
        _partyId = null;
    }
}
