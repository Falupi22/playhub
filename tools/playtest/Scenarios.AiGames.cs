using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace PlayHub.PlayTest;

/// <summary>20 Questions and Story Duel: hosted by the AI, so every question and round counts against the AI limit.</summary>
public sealed partial class Scenarios
{
    private async Task TwentyQuestionsAsync(List<Player> table, int cycle)
    {
        const string Area = "20 Questions";
        var host = table[0];
        try
        {
            if (!await report.Step(Area, $"{host.Username} opens a game with {table.Count - 1} friend(s)", async () =>
            {
                if (ai.Used + 3 > ai.Limit) throw new SkipException($"AI limit nearly reached ({ai.Used}/{ai.Limit}): skipped to save API usage");
                var code = await CreateRoomAsync(host, "twentyq", $"Guess it {cycle}", null);
                if (table.Count > 1) await InviteAndJoinAsync(host, code, table.Skip(1).ToList(), viaParty: false);
                try { await host.Hub.InvokeAsync("StartGame"); }
                catch (HubException ex) when (ex.Message.Contains("AI", StringComparison.Ordinal)) { throw new SkipException(ex.Message); }
                var s = await host.WaitForSnapshotAsync(x => Q(x) is not null, Short, "the game");
                return $"category: {Q(s)!.Value.GetProperty("category").GetString()}";
            })) return;

            string[] bank =
            [
                "Is it alive?", "Is it bigger than a shoe box?", "Can you eat it?", "Is it found indoors?", "Is it made by people?",
                "Does it make a sound?", "Is it used every day?", "Can you hold it in one hand?", "Is it older than 100 years?", "Is it soft?",
            ];
            await report.Step(Area, "players take turns asking yes/no questions", async () =>
            {
                var answers = new List<string>();
                for (var q = 0; q < 6; q++)
                {
                    if (!ai.TryUse("20 questions")) break;
                    var asker = table[q % table.Count];
                    var count = Q(host.Snapshot!.Value)!.Value.GetProperty("log").GetArrayLength();
                    await Think(1, 3);
                    await asker.Hub.InvokeAsync("TwentyQAsk", bank[(q + cycle) % bank.Length]);
                    var s = await host.WaitForSnapshotAsync(x => Q(x) is { } g && g.GetProperty("log").GetArrayLength() > count && !g.GetProperty("thinking").GetBoolean(),
                        TimeSpan.FromSeconds(40), "the host's answer");
                    var last = Q(s)!.Value.GetProperty("log").EnumerateArray().Last();
                    answers.Add($"{last.GetProperty("text").GetString()} {last.GetProperty("answer")}");
                }
                if (answers.Count == 0) throw new SkipException("AI limit reached before the first question");
                return string.Join(" · ", answers);
            });

            await report.Step(Area, "a wrong guess, then the group gives up and sees the answer", async () =>
            {
                if (!Q(host.Snapshot!.Value)!.Value.GetProperty("isOver").GetBoolean())
                {
                    if (ai.TryUse("20 questions"))
                    {
                        var count = Q(host.Snapshot!.Value)!.Value.GetProperty("log").GetArrayLength();
                        await table[^1].Hub.InvokeAsync("TwentyQGuess", "a rubber duck");
                        await host.WaitForSnapshotAsync(x => Q(x) is { } g && (g.GetProperty("log").GetArrayLength() > count || g.GetProperty("isOver").GetBoolean())
                            && !g.GetProperty("thinking").GetBoolean(), TimeSpan.FromSeconds(40), "the guess result");
                    }
                    if (!Q(host.Snapshot!.Value)!.Value.GetProperty("isOver").GetBoolean()) await host.Hub.InvokeAsync("TwentyQGiveUp");
                }
                var end = await host.WaitForSnapshotAsync(x => Q(x) is { } g && g.GetProperty("isOver").GetBoolean(), Short, "the game to end");
                var secret = Q(end)!.Value.GetProperty("secret").GetString();
                if (string.IsNullOrWhiteSpace(secret)) throw new PlayTestException("the answer wasn't revealed");
                return $"it was \"{secret}\"";
            });
            await RoomChatAsync(Area, table, "gg");
        }
        finally
        {
            foreach (var p in table) await LeaveAsync(p);
        }
    }

    private static JsonElement? Q(JsonElement s) =>
        s.GetProperty("twentyQ") is { ValueKind: JsonValueKind.Object } t && t.GetProperty("game") is { ValueKind: JsonValueKind.Object } g ? g : null;

    private static JsonElement? Story(JsonElement s) =>
        s.GetProperty("story") is { ValueKind: JsonValueKind.Object } t && t.GetProperty("game") is { ValueKind: JsonValueKind.Object } g ? g : null;

    private async Task StoryDuelAsync(List<Player> table, int cycle)
    {
        const string Area = "Story Duel";
        const int Rounds = 3;
        var host = table[0];
        string[] lines =
        [
            "Suddenly the lights went out and someone screamed \"my sandwich!\"", "A cat in a tiny hat walked in like it owned the place.",
            "Nobody noticed the dragon parking outside.", "The map was upside down the whole time.", "Then the toaster started giving advice.",
            "Grandma revealed she was a retired pirate.", "The door opened to a room full of rubber ducks.", "Everyone agreed to blame the pigeon.",
        ];
        try
        {
            if (!await report.Step(Area, $"{host.Username} opens a {Rounds}-round game for {table.Count}", async () =>
            {
                // Each round the AI writes a line and judges: about 2 calls a round.
                ai.Use("story duel", Rounds * 2);
                var code = await CreateRoomAsync(host, "storyduel", $"Story time {cycle}", null);
                if (table.Count > 1) await InviteAndJoinAsync(host, code, table.Skip(1).ToList(), viaParty: _partyId is not null);
                await host.Hub.InvokeAsync("UpdateStorySettings", new { rounds = Rounds, writeSeconds = 30 });
                try { await host.Hub.InvokeAsync("StartGame"); }
                catch (HubException ex) when (ex.Message.Contains("AI", StringComparison.Ordinal)) { throw new SkipException(ex.Message); }
                await host.WaitForSnapshotAsync(s => Story(s) is not null, Short, "the first round");
                return null;
            })) return;

            await Task.WhenAll(table.Select(async p =>
            {
                var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(6);
                var submitted = new HashSet<int>();
                while (DateTime.UtcNow < deadline)
                {
                    if (p.Snapshot is not { } s || Story(s) is not { } game) { await Task.Delay(300); continue; }
                    var phase = game.GetProperty("phase").GetString();
                    if (phase == "Over") return;
                    var round = game.GetProperty("round").GetInt32();
                    if (phase == "Writing" && submitted.Add(round))
                    {
                        await Think(2, p.Persona == "slow" ? 20 : 8);
                        try { await p.Hub.InvokeAsync("StorySubmit", lines[_rng.Next(lines.Length)]); }
                        catch (HubException ex) { report.Add(Area, $"{p.Username} submits a line in round {round}", Outcome.Fail, ex.Message); }
                    }
                    await Task.Delay(400);
                }
            }));

            await report.Step(Area, "every round is judged and the game ends with standings", async () =>
            {
                var end = await host.WaitForSnapshotAsync(s => Story(s) is { } g && g.GetProperty("phase").GetString() == "Over", TimeSpan.FromSeconds(60), "the end of the story");
                var g = Story(end)!.Value;
                var standings = g.GetProperty("standings").EnumerateArray()
                    .Select(x => $"{x.GetProperty("placement").GetInt32()}. {x.GetProperty("name").GetString()} {x.GetProperty("score").GetInt32()}").ToList();
                if (standings.Count < table.Count) throw new PlayTestException($"only {standings.Count} in the standings");
                var last = g.GetProperty("lastRound");
                var judge = last.ValueKind == JsonValueKind.Object ? (last.GetProperty("judgedByAi").GetBoolean() ? "judged by the AI" : "judged without AI") : "";
                return $"{string.Join(", ", standings)} · {g.GetProperty("story").GetArrayLength()} story lines · {judge}";
            });
            await RoomChatAsync(Area, table, "gg");
        }
        finally
        {
            foreach (var p in table) await LeaveAsync(p);
        }
    }
}
