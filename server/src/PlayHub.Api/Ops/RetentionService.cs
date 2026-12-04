using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlayHub.Api.Data;

namespace PlayHub.Api.Ops;

/// <summary>Daily job that deletes data past its retention period (see docs/OPERATIONS.md).</summary>
public sealed class RetentionService(IServiceScopeFactory scopes, IOptions<RetentionOptions> options, ILogger<RetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Small delay so start-up (migrations) finishes first.
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Retention run failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int games, int audit, int themes)> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var o = options.Value;
        var now = DateTimeOffset.UtcNow;
        int games = 0, audit = 0, themes = 0;

        if (o.GameHistoryDays > 0)
        {
            var cutoff = now.AddDays(-o.GameHistoryDays);
            games = await db.GameRecords.Where(g => g.EndedAt < cutoff).ExecuteDeleteAsync(ct);
        }
        if (o.AuditLogDays > 0)
        {
            var cutoff = now.AddDays(-o.AuditLogDays);
            audit = await db.AuditLogs.Where(a => a.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
        }
        if (o.AiThemeDays > 0)
        {
            var cutoff = now.AddDays(-o.AiThemeDays);
            var old = await db.BingoThemes.Where(t => t.Source == ThemeSource.Ai && t.CreatedAt < cutoff).ToListAsync(ct);
            db.BingoThemes.RemoveRange(old);
            themes = old.Count;
            await db.SaveChangesAsync(ct);
        }

        var aiLog = 0;
        if (o.AiLogDays > 0)
        {
            var cutoff = now.AddDays(-o.AiLogDays);
            await db.AiFeedback.Where(f => f.Interaction!.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
            aiLog = await db.AiInteractions.Where(a => a.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
            await db.AiEvalRuns.Where(r => r.StartedAt < cutoff).ExecuteDeleteAsync(ct);
        }
        if (o.ChatMessageDays > 0)
        {
            var cutoff = now.AddDays(-o.ChatMessageDays);
            await db.DirectMessages.Where(m => m.SentAt < cutoff).ExecuteDeleteAsync(ct);
            await db.PartyMessages.Where(m => m.SentAt < cutoff).ExecuteDeleteAsync(ct);
        }
        if (o.ContactMessageDays > 0)
        {
            var cutoff = now.AddDays(-o.ContactMessageDays);
            await db.ContactMessages.Where(m => m.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
        }
        logger.LogInformation("Retention: deleted {Games} games, {Audit} audit entries, {Themes} AI themes, {AiLog} AI log entries", games, audit, themes, aiLog);
        return (games, audit, themes);
    }
}
