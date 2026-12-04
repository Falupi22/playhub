using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PlayHub.Api.Auth;
using PlayHub.Api.Data;

namespace PlayHub.Api.Endpoints;

/// <param name="Website">A honeypot: hidden from people, so only bots fill it in.</param>
public sealed record ContactRequest(string? Name, string? Email, string? Subject, string? Message, string? Website);

/// <summary>The public contact form and the admin inbox.</summary>
public static class ContactEndpoints
{
    // 3 messages per hour per address (or player), so the inbox can't be flooded.
    private static readonly PartitionedRateLimiter<string> PerSender = PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = 3, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));

    private static readonly EmailAddressAttribute EmailCheck = new();

    public static void MapContactEndpoints(this WebApplication app)
    {
        app.MapPost("/api/contact", async (ContactRequest request, HttpContext http, AppDbContext db, IHttpClientFactory clients,
            IOptions<ContactOptions> options, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (!string.IsNullOrEmpty(request.Website)) return Results.NoContent(); // a bot: pretend it worked

            var name = RoomsText(request.Name, 64);
            var email = (request.Email ?? "").Trim();
            var subject = RoomsText(request.Subject, 120);
            var body = (request.Message ?? "").Replace("\r\n", "\n").Trim();
            var errors = new Dictionary<string, string[]>();
            if (name.Length < 2) errors["name"] = ["Tell me your name."];
            if (email.Length > 256 || !EmailCheck.IsValid(email) || !email.Contains('.')) errors["email"] = ["Enter an email address I can reply to."];
            if (subject.Length < 2) errors["subject"] = ["Add a subject."];
            if (body.Length < 10) errors["message"] = ["Write at least a sentence."];
            if (body.Length > 4000) errors["message"] = ["Keep it under 4000 characters."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var userId = http.User.GetUserId();
            var key = userId != Guid.Empty ? userId.ToString() : http.Connection.RemoteIpAddress?.ToString() ?? "anon";
            using var lease = PerSender.AttemptAcquire(key);
            if (!lease.IsAcquired) return Results.Problem("You've sent a few messages already. Try again in an hour.", statusCode: StatusCodes.Status429TooManyRequests);

            var message = new ContactMessage { Name = name, Email = email, Subject = subject, Body = body, UserId = userId == Guid.Empty ? null : userId };
            db.ContactMessages.Add(message);
            await db.SaveChangesAsync(ct);

            var o = options.Value;
            if (!string.IsNullOrWhiteSpace(o.ResendApiKey) && !string.IsNullOrWhiteSpace(o.NotifyEmail))
            {
                // Best effort, after the message is safely stored: the inbox is the source of truth.
                var logger = loggers.CreateLogger("Contact");
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var client = clients.CreateClient("resend");
                        using var send = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
                        {
                            Content = JsonContent.Create(new
                            {
                                from = o.FromEmail,
                                to = new[] { o.NotifyEmail },
                                reply_to = email,
                                subject = $"[PlayHub] {subject}",
                                text = $"From: {name} <{email}>\n\n{body}\n\n— Sent from the PlayHub contact form. Also in Admin → Inbox.",
                            }),
                        };
                        send.Headers.Authorization = new("Bearer", o.ResendApiKey);
                        using var response = await client.SendAsync(send);
                        if (!response.IsSuccessStatusCode) logger.LogWarning("Resend returned {Status} for contact message {Id}", (int)response.StatusCode, message.Id);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Could not email contact message {Id}", message.Id);
                    }
                });
            }
            return Results.NoContent();
        });

        var admin = app.MapGroup("/api/admin/contact").RequireAuthorization(AuthSetup.AdminPolicy);

        admin.MapGet("", async (AppDbContext db, int? page, CancellationToken ct) =>
        {
            const int size = 20;
            var p = Math.Max(1, page ?? 1);
            var total = await db.ContactMessages.CountAsync(ct);
            var unread = await db.ContactMessages.CountAsync(m => m.ReadAt == null, ct);
            var items = await db.ContactMessages.AsNoTracking().OrderByDescending(m => m.CreatedAt).Skip((p - 1) * size).Take(size)
                .Select(m => new { m.Id, m.Name, m.Email, m.Subject, m.Body, m.CreatedAt, read = m.ReadAt != null, signedIn = m.UserId != null })
                .ToListAsync(ct);
            return new { total, unread, page = p, pageSize = size, items };
        });

        admin.MapPost("/{id:long}/read", async (long id, AppDbContext db, CancellationToken ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var n = await db.ContactMessages.Where(m => m.Id == id && m.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadAt, now), ct);
            return n > 0 || await db.ContactMessages.AnyAsync(m => m.Id == id, ct) ? Results.NoContent() : Results.NotFound();
        });

        admin.MapDelete("/{id:long}", async (long id, HttpContext http, AppDbContext db, CancellationToken ct) =>
        {
            var n = await db.ContactMessages.Where(m => m.Id == id).ExecuteDeleteAsync(ct);
            if (n == 0) return Results.NotFound();
            db.AuditLogs.Add(new AuditLog { ActorUserId = http.User.GetUserId(), Action = "contact.delete", Details = $"message {id}" });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static string RoomsText(string? text, int max) => Rooms.RoomService.CleanText(text, max);
}
