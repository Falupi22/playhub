using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using PlayHub.Api.Ai;
using PlayHub.Api.Data;
using PlayHub.Api.Games.AiGames;

namespace PlayHub.Api.Rooms;

/// <summary>Leader-chosen Story Duel settings.</summary>
public sealed record StorySettings(int Rounds = 3, int WriteSeconds = 60)
{
    public static readonly int[] RoundOptions = [3, 5, 7];
    public static readonly int[] SecondOptions = [30, 45, 60, 90];

    public StorySettings Validate() => new(
        RoundOptions.Contains(Rounds) ? Rounds : 3,
        SecondOptions.Contains(WriteSeconds) ? WriteSeconds : 60);
}

/// <summary>The AI-hosted games: 20 Questions and Story Duel. Model calls always happen outside the room lock.</summary>
public sealed partial class RoomService
{
    public const int MaxAiGamePlayers = 8;

    /// <summary>Must hold room.Gate.</summary>
    private void StartAiGame(Room room, List<(Guid UserId, string DisplayName)> players)
    {
        var list = players.Select(p => (p.UserId, p.DisplayName)).ToList();
        if (room.GameType == GameTypes.TwentyQuestions)
        {
            room.TwentyQ = new TwentyQuestionsGame(list, Random.Shared);
            return;
        }
        var settings = room.StorySettings;
        room.Story = new StoryDuelGame(list, settings.Rounds, TimeSpan.FromSeconds(settings.WriteSeconds), Random.Shared);
        room.LoopCts?.Cancel();
        room.LoopCts = new CancellationTokenSource();
        var token = room.LoopCts.Token;
        _ = Task.Run(() => RunStoryLoopAsync(room, token));
    }

    // ---------------------------------------------------------------- 20 Questions

    public async Task TwentyQAskAsync(PlayerRef user, string text)
    {
        var room = RequireRoom(user.Id);
        var question = CleanText(text, TwentyQuestionsGame.MaxTextLength);
        if (question.Length < 3) throw new HubException("Ask a yes/no question.");
        TwentyQEntry entry;
        TwentyQSecret secret;
        lock (room.Gate)
        {
            var game = room.TwentyQ ?? throw new HubException("No game of 20 Questions is running.");
            try
            {
                entry = game.Ask(user.Id, question);
            }
            catch (InvalidOperationException ex)
            {
                throw new HubException(ex.Message);
            }
            secret = game.Secret;
            room.Touch();
        }
        await PublishAsync(room);

        var (answer, interactionId) = await aiHost.AnswerAsync(secret, question, new AiContext(user.Id, room.Code), CancellationToken.None);
        ChatMessage? notice = null;
        lock (room.Gate)
        {
            var game = room.TwentyQ;
            if (game is null) return;
            if (answer is { } a)
            {
                game.Answer(entry.Id, a, interactionId);
                if (game.IsOver) notice = FinishTwentyQ(room, game);
            }
            else
            {
                game.Withdraw(entry.Id);
                notice = room.AddChat(null, "PlayHub", "The host couldn't answer that one. Your question wasn't counted; try again.", system: true);
            }
        }
        if (notice is not null) await BroadcastChatAsync(room, notice);
        await PublishAsync(room);
    }

    public async Task TwentyQGuessAsync(PlayerRef user, string text)
    {
        var room = RequireRoom(user.Id);
        var guess = CleanText(text, TwentyQuestionsGame.MaxTextLength);
        if (guess.Length < 2) throw new HubException("Type your guess.");
        ChatMessage? notice = null;
        lock (room.Gate)
        {
            var game = room.TwentyQ ?? throw new HubException("No game of 20 Questions is running.");
            try
            {
                game.Guess(user.Id, guess);
            }
            catch (InvalidOperationException ex)
            {
                throw new HubException(ex.Message);
            }
            if (game.IsOver) notice = FinishTwentyQ(room, game);
            room.Touch();
        }
        if (notice is not null) await BroadcastChatAsync(room, notice);
        await PublishAsync(room);
    }

    /// <summary>The leader ends the round and the secret is revealed.</summary>
    public async Task TwentyQGiveUpAsync(PlayerRef user)
    {
        var room = RequireRoom(user.Id);
        ChatMessage notice;
        lock (room.Gate)
        {
            var game = room.TwentyQ ?? throw new HubException("No game of 20 Questions is running.");
            if (room.LeaderId != user.Id) throw new HubException("Only the room leader can give up.");
            try
            {
                game.GiveUp();
            }
            catch (InvalidOperationException ex)
            {
                throw new HubException(ex.Message);
            }
            notice = FinishTwentyQ(room, game);
            room.Touch();
        }
        await BroadcastChatAsync(room, notice);
        await PublishAsync(room);
    }

    /// <summary>Must hold room.Gate.</summary>
    private ChatMessage FinishTwentyQ(Room room, TwentyQuestionsGame game)
    {
        room.Status = RoomStatus.Finished;
        var used = TwentyQuestionsGame.Questions - game.QuestionsLeft;
        var participants = game.Players.Select(p => new GameParticipant
        {
            UserId = p.Id,
            Placement = game.WinnerId == p.Id ? 1 : 2,
            Score = game.WinnerId == p.Id ? game.QuestionsLeft + 1 : 0,
            Result = game.WinnerId == p.Id ? ParticipantResult.Win : ParticipantResult.Loss,
        }).ToList();
        results.Enqueue(new GameResult(
            GameTypes.TwentyQuestions, room.Code, room.Name, game.StartedAt, DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(new { Secret = game.Secret.Name, game.Secret.Category, QuestionsUsed = used, Solved = game.WinnerId is not null }, SettingsJson),
            participants));
        var text = game.WinnerId is { } w
            ? $"{game.Players.First(p => p.Id == w).Name} found it with {used} question{(used == 1 ? "" : "s")}: it was \"{game.Secret.Name}\"!"
            : game.GaveUp
                ? $"Given up after {used} question{(used == 1 ? "" : "s")}. It was \"{game.Secret.Name}\"."
                : $"Out of questions! The AI wins this one. It was \"{game.Secret.Name}\".";
        return room.AddChat(null, "PlayHub", text, system: true);
    }

    // ---------------------------------------------------------------- Story Duel

    public async Task UpdateStorySettingsAsync(PlayerRef user, StorySettings requested)
    {
        var room = RequireRoom(user.Id);
        lock (room.Gate)
        {
            RequireLeaderInLobby(room, user.Id, GameTypes.StoryDuel);
            room.StorySettings = requested.Validate();
            room.Touch();
        }
        await PublishAsync(room);
    }

    public async Task StorySubmitAsync(PlayerRef user, string text)
    {
        var room = RequireRoom(user.Id);
        var line = CleanText(text, StoryDuelGame.MaxLineLength);
        if (line.Length < 3) throw new HubException("Write a sentence first.");
        lock (room.Gate)
        {
            var game = room.Story ?? throw new HubException("No Story Duel is running.");
            try
            {
                game.Submit(user.Id, line);
            }
            catch (InvalidOperationException ex)
            {
                throw new HubException(ex.Message);
            }
            room.Touch();
        }
        await PublishAsync(room);
    }

    /// <summary>Drives the rounds: writing (until the deadline or everyone has written), judging, a short results pause.</summary>
    private async Task RunStoryLoopAsync(Room room, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                StoryDuelGame game;
                IReadOnlyList<StoryLine> story;
                lock (room.Gate)
                {
                    if (room.Story is null || room.Story.IsOver) return;
                    game = room.Story;
                    story = game.Story.ToList();
                }

                // The AI writes its entry while the players do.
                var aiLine = aiHost.WriteLineAsync(story, new AiContext(RoomCode: room.Code), ct);

                while (!ct.IsCancellationRequested)
                {
                    lock (room.Gate)
                    {
                        if (game.IsOver) return;
                        if (DateTimeOffset.UtcNow >= game.Deadline || game.EveryoneSubmitted) break;
                    }
                    await Task.Delay(250, ct);
                }

                var (line, _) = await aiLine;
                IReadOnlyList<StoryEntry> entries;
                lock (room.Gate)
                {
                    if (game.IsOver || room.Story != game) return;
                    game.SetAiEntry(line);
                    entries = game.CloseWriting(Random.Shared);
                }
                await PublishAsync(room);

                (int? Index, string? Reason, Guid? InteractionId) verdict = (null, null, null);
                if (entries.Count > 1) verdict = await aiHost.JudgeAsync(story, entries, new AiContext(RoomCode: room.Code), ct);

                ChatMessage message;
                lock (room.Gate)
                {
                    if (game.IsOver || room.Story != game) return;
                    if (entries.Count == 0)
                    {
                        game.Judge(entries, 0, "Nobody wrote anything this round.", false, null);
                    }
                    else if (verdict.Index is { } index)
                    {
                        game.Judge(entries, index, verdict.Reason ?? "A clear winner.", true, verdict.InteractionId);
                    }
                    else
                    {
                        var reason = entries.Count == 1 ? "The only entry wins the round." : "The judge dozed off, so the winner was drawn at random.";
                        game.Judge(entries, Random.Shared.Next(entries.Count), reason, false, null);
                    }
                    var result = game.Results[^1];
                    message = entries.Count == 0
                        ? room.AddChat(null, "PlayHub", $"Round {result.Round}: no entries.", system: true)
                        : room.AddChat(null, "PlayHub", $"Round {result.Round} goes to {result.Entries[result.WinnerIndex].Author}!", system: true);
                }
                await BroadcastChatAsync(room, message);
                await PublishAsync(room);

                await Task.Delay(TimeSpan.FromSeconds(_options.StoryResultsSeconds), ct);
                ChatMessage? end = null;
                lock (room.Gate)
                {
                    if (room.Story != game) return;
                    game.Advance(DateTimeOffset.UtcNow);
                    if (game.IsOver) end = FinishStory(room, game);
                }
                if (end is not null) await BroadcastChatAsync(room, end);
                await PublishAsync(room);
            }
        }
        catch (OperationCanceledException)
        {
            // room closed or back to lobby
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Story Duel loop failed in room {Room}", room.Code);
        }
    }

    /// <summary>Must hold room.Gate.</summary>
    private ChatMessage FinishStory(Room room, StoryDuelGame game)
    {
        room.Status = RoomStatus.Finished;
        var standings = game.Standings();
        var humans = standings.Where(s => s.Id is not null).ToList();
        var participants = humans.Select(s => new GameParticipant
        {
            UserId = s.Id!.Value,
            Placement = s.Placement,
            Score = s.Score,
            Result = game.Left.Contains(s.Id.Value) ? ParticipantResult.Forfeit : s.Placement == 1 ? ParticipantResult.Win : ParticipantResult.Loss,
        }).ToList();
        if (participants.Count > 0 && game.Round > 0)
        {
            results.Enqueue(new GameResult(
                GameTypes.StoryDuel, room.Code, room.Name, game.StartedAt, DateTimeOffset.UtcNow,
                JsonSerializer.Serialize(new { game.Rounds, Story = game.Story.Select(l => l.Text), AiScore = game.AiScore }, SettingsJson),
                participants));
        }
        var top = standings.Where(s => s.Placement == 1).Select(s => s.Name).ToList();
        return room.AddChat(null, "PlayHub", $"The story is finished! Winner: {string.Join(" and ", top)}.", system: true);
    }

    /// <summary>Must hold room.Gate.</summary>
    private void AiGamePlayerLeft(Room room, Guid userId)
    {
        if (room.TwentyQ is { IsOver: false } q)
        {
            q.PlayerLeft(userId);
            if (q.IsOver) FinishTwentyQ(room, q);
        }
        else if (room.Story is { IsOver: false } s && s.Players.Any(p => p.Id == userId))
        {
            s.PlayerLeft(userId);
            if (s.IsOver)
            {
                room.LoopCts?.Cancel();
                FinishStory(room, s);
            }
        }
    }
}
