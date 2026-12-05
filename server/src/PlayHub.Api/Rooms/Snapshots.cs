using PlayHub.Api.Data;
using PlayHub.Api.Games.AiGames;
using PlayHub.Api.Games.Backgammon;
using PlayHub.Api.Games.Bingo;
using PlayHub.Api.Games.Bots;
using PlayHub.Api.Games.TicTacToe;

namespace PlayHub.Api.Rooms;

// Everything a client needs to render a room. Snapshots are built per user (Bingo cards are private).

public sealed record MemberDto(Guid UserId, string DisplayName, bool IsLeader, bool Connected, bool IsBot, BotDifficulty? BotDifficulty);

public sealed record RoomSummary(string Code, string? Name, string GameType, bool HasPassword, RoomStatus Status, int Players, int MaxPlayers, string LeaderName, DateTimeOffset CreatedAt);

public sealed record RoomSnapshot(
    long Version,
    string Code,
    string? Name,
    string GameType,
    bool HasPassword,
    Guid LeaderId,
    RoomStatus Status,
    int MaxPlayers,
    IReadOnlyList<MemberDto> Members,
    BingoView? Bingo,
    TicTacToeView? TicTacToe,
    BackgammonView? Backgammon,
    TwentyQView? TwentyQ,
    StoryView? Story);

public sealed record JoinResult(RoomSnapshot Room, IReadOnlyList<ChatMessage> Chat);

public sealed record BingoView(
    BingoSettings Settings,
    string? ResolvedTheme,
    WordSource? WordSource,
    bool PreparingWords,
    string? WordsNotice,
    IReadOnlyList<string>? WordPreview,
    BingoGameView? Game,
    IReadOnlyList<BingoStanding>? Results,
    Guid? AiInteractionId);

public sealed record BingoWinnerDto(Guid UserId, string Name, int Placement);

public sealed record BingoGameView(
    IReadOnlyList<string> Card,
    IReadOnlyList<bool> Marked,
    IReadOnlyList<string> Drawn,
    int TotalWords,
    DateTimeOffset? NextDrawAt,
    IReadOnlyList<BingoWinnerDto> Winners,
    int TargetWinners,
    int? YourPlacement,
    bool Spectating);

public sealed record TicTacToePlayerDto(Guid UserId, string Name, string Mark, int Score);

public sealed record TicTacToeMatchView(
    int Size,
    int Sequence,
    IReadOnlyList<string> Cells,
    IReadOnlyList<TicTacToePlayerDto> Players,
    Guid CurrentTurn,
    RoundStatus Status,
    Guid? WinnerId,
    IReadOnlyList<int> WinningLine,
    int Round,
    int Draws);

public sealed record TicTacToeView(TicTacToeSettings Settings, TicTacToeMatchView? Match);

public sealed record BackgammonPlayerDto(Guid UserId, string Name, BgColor Color, int Score, int Bar, int Off, int Pips);

/// <param name="Points">Absolute board, index 0..23 (White's point n is index n-1): positive = White checkers, negative = Black.</param>
/// <param name="LegalMoves">Only filled for the player whose turn it is.</param>
public sealed record BackgammonMatchView(
    IReadOnlyList<int> Points,
    IReadOnlyList<BackgammonPlayerDto> Players,
    Guid CurrentTurn,
    BgPhase Phase,
    IReadOnlyList<int> Dice,
    IReadOnlyList<int> Remaining,
    IReadOnlyList<BgMove> LegalMoves,
    bool CanUndo,
    Guid? WinnerId,
    BgResult? Result,
    bool Forfeited,
    int GameNumber,
    Guid? LastTurnBy,
    string? LastTurnNotation,
    int CubeValue,
    Guid? CubeOwner,
    bool CanDouble,
    bool Declined,
    int GamePoints,
    Guid ToAct,
    int? TurnSeconds,
    int? TimeLeftMs);

public sealed record BackgammonView(BackgammonMatchView? Match);

public static class SnapshotBuilder
{
    /// <summary>Must be called while holding room.Gate.</summary>
    public static RoomSnapshot Build(Room room, Guid viewer) => new(
        room.Version,
        room.Code,
        room.Name,
        room.GameType,
        room.PasswordHash is not null,
        room.LeaderId,
        room.Status,
        room.MaxPlayers,
        room.Members.Select(m => new MemberDto(m.UserId, m.DisplayName, m.UserId == room.LeaderId, m.Connected, m.IsBot, GameTypes.HasBotDifficulty(room.GameType) ? m.Bot?.Difficulty : null)).ToList(),
        room.GameType == Data.GameTypes.Bingo ? BuildBingo(room, viewer) : null,
        room.GameType == Data.GameTypes.TicTacToe ? BuildTicTacToe(room) : null,
        room.GameType == Data.GameTypes.Backgammon ? BuildBackgammon(room, viewer) : null,
        room.GameType == Data.GameTypes.TwentyQuestions ? BuildTwentyQ(room) : null,
        room.GameType == Data.GameTypes.StoryDuel ? BuildStory(room, viewer) : null);

    private static TwentyQView BuildTwentyQ(Room room)
    {
        if (room.TwentyQ is not { } g) return new TwentyQView(null);
        return new TwentyQView(new TwentyQGameView(
            g.Secret.Category,
            g.QuestionsLeft,
            TwentyQuestionsGame.Questions,
            g.Log.Select(e => new TwentyQEntryView(e.Id, e.PlayerId, e.PlayerName, e.Kind, e.Text, e.Answer, e.Correct, e.AiInteractionId)).ToList(),
            g.Pending is not null,
            g.WinnerId,
            g.IsOver,
            g.IsOver ? g.Secret.Name : null));
    }

    private static StoryView BuildStory(Room room, Guid viewer)
    {
        if (room.Story is not { } g) return new StoryView(room.StorySettings, null);
        var last = g.Results.Count > 0 ? g.Results[^1] : null;
        // While writing, nobody sees the others' lines; once judged, the round's entries are shown with their authors.
        var reveal = g.Phase is StoryPhase.Results or StoryPhase.Over ? last : null;
        return new StoryView(room.StorySettings, new StoryGameView(
            g.Round,
            g.Rounds,
            g.Phase,
            g.Phase == StoryPhase.Writing ? (int)Math.Max(0, (g.Deadline - DateTimeOffset.UtcNow).TotalMilliseconds) : null,
            (int)g.WriteTime.TotalSeconds,
            g.Story,
            g.Players.Select(p => new StoryPlayerView(p.Id, p.Name, g.Scores[p.Id], g.Submitted.Contains(p.Id), g.Left.Contains(p.Id))).ToList(),
            g.AiScore,
            g.EntryOf(viewer),
            reveal is null ? null : new StoryResultView(
                reveal.Round,
                reveal.Entries.Select((e, i) => new StoryEntryView(e.Author, e.AuthorId is null, e.Text, i == reveal.WinnerIndex)).ToList(),
                reveal.Reason,
                reveal.JudgedByAi,
                reveal.AiInteractionId),
            g.IsOver ? g.Standings().Select(s => new StoryStanding(s.Id, s.Name, s.Score, s.Placement)).ToList() : null));
    }

    private static BackgammonView BuildBackgammon(Room room, Guid viewer)
    {
        if (room.Backgammon is not { } m) return new BackgammonView(null);
        var b = m.Board;
        return new BackgammonView(new BackgammonMatchView(
            b.PointValues.ToList(),
            m.Players.Select(p => new BackgammonPlayerDto(p.UserId, p.Name, p.Color, p.Score, b.BarCount(p.Color), b.OffCount(p.Color), b.PipCount(p.Color))).ToList(),
            m.CurrentTurn,
            m.Phase,
            m.Dice,
            m.Remaining.ToList(),
            m.CurrentTurn == viewer && room.Status == RoomStatus.Playing ? m.LegalSteps() : [],
            m.CanUndo && m.CurrentTurn == viewer,
            m.WinnerId,
            m.Result,
            m.Forfeited,
            m.GameNumber,
            m.LastTurn?.UserId,
            m.LastTurn?.Notation,
            m.CubeValue,
            m.CubeOwner,
            room.Status == RoomStatus.Playing && m.CanDouble(viewer),
            m.Declined,
            m.Points,
            m.ToAct,
            m.TurnLimit is { } limit ? (int)limit.TotalSeconds : null,
            m.Deadline is { } d ? (int)Math.Max(0, (d - DateTimeOffset.UtcNow).TotalMilliseconds) : null));
    }

    private static BingoView BuildBingo(Room room, Guid viewer)
    {
        BingoGameView? game = null;
        if (room.Bingo is { } g)
        {
            g.Players.TryGetValue(viewer, out var me);
            game = new BingoGameView(
                me?.Card ?? [],
                me?.Marked ?? [],
                g.Drawn.ToList(),
                g.TotalWords,
                room.NextDrawAt,
                g.Winners.Select(id => new BingoWinnerDto(id, g.Players[id].Name, g.Players[id].Placement ?? 0)).ToList(),
                g.TargetWinners,
                me?.Placement,
                me is null || me.Left);
        }
        return new BingoView(
            room.BingoSettings,
            room.Words?.Theme,
            room.Words?.Source,
            room.PreparingWords,
            room.Words?.Notice,
            room.Status == RoomStatus.Lobby ? room.Words?.Words : null,
            game,
            room.BingoResults,
            room.Words?.Source == WordSource.Ai ? room.Words.AiInteractionId : null);
    }

    private static TicTacToeView BuildTicTacToe(Room room)
    {
        TicTacToeMatchView? match = null;
        if (room.TicTacToe is { } m)
        {
            match = new TicTacToeMatchView(
                m.Board.Size,
                m.Board.Sequence,
                m.Board.Cells.Select(c => c == Mark.None ? "" : c.ToString()).ToList(),
                m.Players.Select(p => new TicTacToePlayerDto(p.UserId, p.Name, p.Mark.ToString(), p.Score)).ToList(),
                m.CurrentTurn,
                m.Status,
                m.WinnerId,
                m.WinningLine,
                m.Round,
                m.Draws);
        }
        return new TicTacToeView(room.TicTacToeSettings, match);
    }
}

public sealed record TwentyQView(TwentyQGameView? Game);

public sealed record TwentyQEntryView(int Id, Guid PlayerId, string PlayerName, QuestionKind Kind, string Text, HostAnswer? Answer, bool Correct, Guid? AiInteractionId);

/// <param name="Secret">Only once the game is over.</param>
public sealed record TwentyQGameView(string Category, int QuestionsLeft, int Questions, IReadOnlyList<TwentyQEntryView> Log, bool Thinking, Guid? WinnerId, bool IsOver, string? Secret);

public sealed record StoryView(StorySettings Settings, StoryGameView? Game);

public sealed record StoryPlayerView(Guid UserId, string Name, int Score, bool Submitted, bool Left);
public sealed record StoryEntryView(string Author, bool ByAi, string Text, bool Winner);
public sealed record StoryResultView(int Round, IReadOnlyList<StoryEntryView> Entries, string Reason, bool JudgedByAi, Guid? AiInteractionId);
public sealed record StoryStanding(Guid? UserId, string Name, int Score, int Placement);

public sealed record StoryGameView(
    int Round,
    int Rounds,
    StoryPhase Phase,
    int? TimeLeftMs,
    int WriteSeconds,
    IReadOnlyList<StoryLine> Story,
    IReadOnlyList<StoryPlayerView> Players,
    int AiScore,
    string? YourEntry,
    StoryResultView? LastRound,
    IReadOnlyList<StoryStanding>? Standings);
