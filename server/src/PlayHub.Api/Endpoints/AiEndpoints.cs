using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PlayHub.Api.Ai;
using PlayHub.Api.Auth;
using PlayHub.Api.Data;

namespace PlayHub.Api.Endpoints;

public sealed record AiFeedbackRequest(Guid InteractionId, bool Positive, string[]? FlaggedWords);
public sealed record StartEvalRequest(string? Model, string? Note);

public static partial class AiEndpoints
{
    private const int MaxFlaggedWords = 40;
    private static readonly JsonSerializerOptions Jsonl = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void MapAiEndpoints(this WebApplication app)
    {
        // ---------------------------------------------------------------- players: rate an AI answer
        app.MapPost("/api/ai/feedback", async (AiFeedbackRequest request, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.GetUserId();
            var flagged = (request.FlaggedWords ?? [])
                .Select(w => w.Trim()).Where(w => w.Length is > 0 and <= 32).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxFlaggedWords).ToList();

            // Only answers that players actually saw can be rated (not test-bench runs, not failures).
            var exists = await db.AiInteractions.AnyAsync(a => a.Id == request.InteractionId && a.EvalRunId == null && a.Outcome == AiOutcome.Ok, ct);
            if (!exists) return Results.NotFound();

            var feedback = await db.AiFeedback.FirstOrDefaultAsync(f => f.InteractionId == request.InteractionId && f.UserId == userId, ct);
            if (feedback is null)
            {
                feedback = new AiFeedback { InteractionId = request.InteractionId, UserId = userId };
                db.AiFeedback.Add(feedback);
            }
            feedback.Positive = request.Positive;
            feedback.FlaggedWordsJson = request.Positive || flagged.Count == 0 ? null : JsonSerializer.Serialize(flagged, Jsonl);
            feedback.CreatedAt = DateTimeOffset.UtcNow;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return Results.Conflict(); // a double click raced itself; the first one counted
            }
            return Results.NoContent();
        }).RequireAuthorization();

        // ---------------------------------------------------------------- admin: the AI lab
        var admin = app.MapGroup("/api/admin/ai").RequireAuthorization(AuthSetup.AdminPolicy);

        admin.MapGet("/summary", async (AppDbContext db, AiGateway ai, AiBudget budget, AiEvalService evals, int? days, CancellationToken ct) =>
        {
            var since = DateTimeOffset.UtcNow.AddDays(-Math.Clamp(days ?? 30, 1, 365));
            var live = db.AiInteractions.AsNoTracking().Where(a => a.CreatedAt >= since && a.EvalRunId == null);
            var rows = await live.Select(a => new { a.Feature, a.Outcome, a.LatencyMs, a.CostMicroUsd, a.InputTokens, a.OutputTokens }).ToListAsync(ct);
            var ratings = await db.AiFeedback.AsNoTracking()
                .Where(f => f.Interaction!.CreatedAt >= since && f.Interaction.EvalRunId == null)
                .Select(f => new { f.Interaction!.Feature, f.Positive }).ToListAsync(ct);

            var features = Enum.GetValues<AiFeature>().Select(feature =>
            {
                var calls = rows.Where(r => r.Feature == feature).ToList();
                var answered = calls.Where(r => r.Outcome is AiOutcome.Ok or AiOutcome.Rejected).ToList();
                return new
                {
                    feature,
                    calls = calls.Count,
                    outcomes = calls.GroupBy(r => r.Outcome).ToDictionary(g => g.Key.ToString(), g => g.Count()),
                    averageLatencyMs = answered.Count == 0 ? 0 : (int)answered.Average(r => r.LatencyMs),
                    inputTokens = calls.Sum(r => (long)r.InputTokens),
                    outputTokens = calls.Sum(r => (long)r.OutputTokens),
                    costUsd = calls.Sum(r => r.CostMicroUsd) / 1e6,
                    thumbsUp = ratings.Count(r => r.Feature == feature && r.Positive),
                    thumbsDown = ratings.Count(r => r.Feature == feature && !r.Positive),
                };
            }).ToList();

            return new
            {
                provider = ai.Provider,
                model = ai.Model,
                enabled = ai.IsEnabled,
                budget = await budget.GetStatusAsync(ct),
                evalRunning = evals.IsRunning,
                days = days ?? 30,
                features,
            };
        });

        admin.MapGet("/interactions", async (AppDbContext db, AiFeature? feature, AiOutcome? outcome, string? rating, Guid? evalRunId, int? page, CancellationToken ct) =>
        {
            const int size = 25;
            var p = Math.Max(1, page ?? 1);
            var q = db.AiInteractions.AsNoTracking().Where(a => a.EvalRunId == evalRunId);
            if (feature is { } f) q = q.Where(a => a.Feature == f);
            if (outcome is { } o) q = q.Where(a => a.Outcome == o);
            if (rating == "up") q = q.Where(a => a.Feedback.Any(x => x.Positive));
            if (rating == "down") q = q.Where(a => a.Feedback.Any(x => !x.Positive));
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(a => a.CreatedAt).Skip((p - 1) * size).Take(size)
                .Select(a => new
                {
                    a.Id, a.CreatedAt, a.Feature, a.Model, a.Outcome, a.Note, a.LatencyMs, a.InputTokens, a.OutputTokens, a.Score,
                    a.CostMicroUsd, a.Response,
                    up = a.Feedback.Count(x => x.Positive),
                    down = a.Feedback.Count(x => !x.Positive),
                })
                .ToListAsync(ct);
            var items = rows.Select(a => new
            {
                a.Id, a.CreatedAt, a.Feature, a.Model, a.Outcome, a.Note, a.LatencyMs, a.InputTokens, a.OutputTokens, a.Score,
                costUsd = a.CostMicroUsd / 1e6,
                preview = a.Response is null ? null : a.Response.Length <= 140 ? a.Response : a.Response[..140] + "…",
                a.up,
                a.down,
            });
            return new { total, page = p, pageSize = size, items };
        });

        admin.MapGet("/interactions/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
        {
            var a = await db.AiInteractions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (a is null) return Results.NotFound();
            var feedback = await db.AiFeedback.AsNoTracking().Where(f => f.InteractionId == id).OrderByDescending(f => f.CreatedAt)
                .Select(f => new
                {
                    f.Positive, f.FlaggedWordsJson, f.CreatedAt,
                    user = db.Users.Where(u => u.Id == f.UserId).Select(u => u.DisplayName).FirstOrDefault(),
                })
                .ToListAsync(ct);
            return Results.Ok(new
            {
                a.Id, a.CreatedAt, a.Feature, a.Provider, a.Model, a.SystemPrompt, a.UserPrompt, a.Response, a.Outcome, a.Note,
                a.LatencyMs, a.InputTokens, a.OutputTokens, costUsd = a.CostMicroUsd / 1e6, a.RoomCode, a.EvalRunId, a.Score,
                feedback = feedback.Select(f => new
                {
                    f.Positive, f.CreatedAt, f.user,
                    flaggedWords = f.FlaggedWordsJson == null ? null : JsonSerializer.Deserialize<string[]>(f.FlaggedWordsJson),
                }),
            });
        });

        // Training data for fine-tuning: one chat-format example per line (system, user, assistant).
        // How many examples each export would contain, so the AI lab can show the numbers and never offer an empty file.
        admin.MapGet("/export/counts", async (AppDbContext db, CancellationToken ct) =>
        {
            var rows = await Exportable(db)
                .GroupBy(a => a.Feature)
                .Select(g => new { feature = g.Key, all = g.Count(), up = g.Count(a => a.Feedback.Count(x => x.Positive) > a.Feedback.Count(x => !x.Positive)) })
                .ToListAsync(ct);
            return rows;
        });

        admin.MapGet("/export", async (HttpContext http, AppDbContext db, AiFeature? feature, string? rating, CancellationToken ct) =>
        {
            var q = Exportable(db);
            if (feature is { } f) q = q.Where(a => a.Feature == f);
            if (rating == "up") q = q.Where(a => a.Feedback.Count(x => x.Positive) > a.Feedback.Count(x => !x.Positive));
            var rows = await q.OrderBy(a => a.CreatedAt).Take(50_000)
                .Select(a => new
                {
                    a.Id, a.Feature, a.Model, a.CreatedAt, a.SystemPrompt, a.UserPrompt, a.Response,
                    up = a.Feedback.Count(x => x.Positive),
                    down = a.Feedback.Count(x => !x.Positive),
                })
                .ToListAsync(ct);

            var sb = new StringBuilder();
            foreach (var r in rows)
            {
                sb.AppendLine(JsonSerializer.Serialize(new
                {
                    messages = new[]
                    {
                        new { role = "system", content = r.SystemPrompt },
                        new { role = "user", content = r.UserPrompt },
                        new { role = "assistant", content = r.Response! },
                    },
                    metadata = new { id = r.Id, feature = r.Feature.ToString(), model = r.Model, createdAt = r.CreatedAt, thumbsUp = r.up, thumbsDown = r.down },
                }, Jsonl));
            }
            db.AuditLogs.Add(new AuditLog { ActorUserId = http.User.GetUserId(), Action = "ai.export", Details = $"{rows.Count} examples, feature={feature?.ToString() ?? "all"}, rating={rating ?? "any"}" });
            await db.SaveChangesAsync(ct);
            var name = $"playhub-ai-{(feature?.ToString() ?? "all").ToLowerInvariant()}-{DateTime.UtcNow:yyyyMMdd}.jsonl";
            return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "application/jsonl", name);
        });

        // ---------------------------------------------------------------- admin: the test bench
        admin.MapGet("/evals", async (AppDbContext db, CancellationToken ct) =>
            await db.AiEvalRuns.AsNoTracking().OrderByDescending(r => r.StartedAt).Take(50)
                .Select(r => new
                {
                    r.Id, r.StartedAt, r.FinishedAt, r.Provider, r.Model, r.Status, r.Cases, r.Passed, r.AverageScore,
                    r.AverageLatencyMs, costUsd = r.CostMicroUsd / 1e6, r.Note,
                    done = db.AiInteractions.Count(a => a.EvalRunId == r.Id),
                })
                .ToListAsync(ct));

        admin.MapPost("/evals", async (StartEvalRequest request, HttpContext http, AppDbContext db, AiGateway ai, AiEvalService evals, Microsoft.Extensions.Options.IOptions<AiOptions> options, CancellationToken ct) =>
        {
            if (!ai.IsEnabled) return Results.Problem("AI is turned off on this server.", statusCode: StatusCodes.Status409Conflict);
            var model = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim();
            if (model is not null && !ModelName().IsMatch(model))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["model"] = ["Use letters, digits and . _ : / - only (at most 64 characters)."] });
            if (AiPricing.For(ai.Provider, model ?? ai.Model, options.Value) is null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["model"] = [$"No price is known for {model}, so the spending cap could not protect you. Pick a listed Claude model."] });
            var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()[..Math.Min(request.Note.Trim().Length, 200)];

            var id = await evals.StartAsync(http.User.GetUserId(), model, note);
            if (id is null) return Results.Problem("A test-bench run is already going.", statusCode: StatusCodes.Status409Conflict);
            db.AuditLogs.Add(new AuditLog { ActorUserId = http.User.GetUserId(), Action = "ai.eval", Details = $"model={model ?? ai.Model}" });
            await db.SaveChangesAsync(ct);
            return Results.Accepted($"/api/admin/ai/evals/{id}", new { id });
        });
    }

    [GeneratedRegex("^[A-Za-z0-9._:/-]{1,64}$")]
    private static partial Regex ModelName();

    /// <summary>What can be exported as training data: real players' successful answers (no test-bench runs).</summary>
    private static IQueryable<AiInteraction> Exportable(AppDbContext db) =>
        db.AiInteractions.AsNoTracking().Where(a => a.EvalRunId == null && a.Outcome == AiOutcome.Ok && a.Response != null);
}
