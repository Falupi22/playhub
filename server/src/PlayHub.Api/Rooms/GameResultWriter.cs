using System.Threading.Channels;
using PlayHub.Api.Data;

namespace PlayHub.Api.Rooms;

public sealed record GameResult(
    string GameType,
    string RoomCode,
    string? RoomName,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string SettingsJson,
    IReadOnlyList<GameParticipant> Participants,
    int BotCount = 0);

/// <summary>Decouples game play from the database: finished games are queued and written in the background.</summary>
public sealed class GameResultQueue
{
    private readonly Channel<GameResult> _channel = Channel.CreateBounded<GameResult>(new BoundedChannelOptions(10_000)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
    });

    public ChannelReader<GameResult> Reader => _channel.Reader;

    public void Enqueue(GameResult result)
    {
        if (!_channel.Writer.TryWrite(result))
            throw new InvalidOperationException("The game result queue is full.");
    }

    public void Complete() => _channel.Writer.TryComplete();
}

public sealed class GameResultWriter(GameResultQueue queue, IServiceScopeFactory scopes, ILogger<GameResultWriter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Drain the queue even during shutdown so results of just-finished games are not lost.
        await foreach (var result in queue.Reader.ReadAllAsync(CancellationToken.None))
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await SaveAsync(result);
                    break;
                }
                catch (Exception ex) when (attempt < 5)
                {
                    logger.LogWarning(ex, "Saving game result for room {Room} failed (attempt {Attempt}), retrying", result.RoomCode, attempt);
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Giving up saving game result for room {Room}: {@Result}", result.RoomCode, result);
                    break;
                }
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        queue.Complete();
        await base.StopAsync(cancellationToken);
    }

    private async Task SaveAsync(GameResult result)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var record = new GameRecord
        {
            GameType = result.GameType,
            RoomCode = result.RoomCode,
            RoomName = result.RoomName,
            StartedAt = result.StartedAt,
            EndedAt = result.EndedAt,
            SettingsJson = result.SettingsJson,
            BotCount = result.BotCount,
        };
        foreach (var p in result.Participants)
        {
            record.Participants.Add(new GameParticipant { UserId = p.UserId, Placement = p.Placement, Result = p.Result, Score = p.Score });
        }
        db.GameRecords.Add(record);
        await db.SaveChangesAsync();
    }
}
