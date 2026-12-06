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
        app.MapPost("/api/contact", async (ContactRequest request, HttpContext http, AppDbContext db, ContactMailer mailer, CancellationToken ct) =>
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

            if (mailer.IsConfigured)
            {
                // Best effort, after the message is safely stored: the inbox is the source of truth.
                _ = Task.Run(() => mailer.SendAsync(
                    $"[PlayHub] {subject}",
                    $"From: {name} <{email}>\n\n{body}\n\n— Sent from the PlayHub contact form. Also in Admin → Inbox.",
                    replyTo: email, what: $"contact message {message.Id}", CancellationToken.None));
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

        // Whether new messages are also emailed, and where to. Shown at the top of Admin → Inbox.
        admin.MapGet("/email", (ContactMailer mailer) => new { enabled = mailer.IsConfigured, to = mailer.NotifyEmail, from = mailer.FromEmail, missing = mailer.Missing });

        // Sends a test email right away and returns Resend's answer, so a wrong key or sender shows up here, not in server logs.
        admin.MapPost("/email/test", async (ContactMailer mailer, CancellationToken ct) =>
        {
            if (!mailer.IsConfigured) return Results.Problem($"Email alerts are off: set {string.Join(" and ", mailer.Missing)}.", statusCode: StatusCodes.Status409Conflict);
            var result = await mailer.SendAsync("[PlayHub] Test email", "This is a test from Admin → Inbox. Contact form messages will arrive like this.",
                replyTo: null, what: "test email", ct);
            return result.Ok ? Results.Ok(new { sent = true, to = mailer.NotifyEmail })
                : Results.Problem($"Resend refused the email: {result.Error}", statusCode: StatusCodes.Status502BadGateway);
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

/// <summary>Emails a contact form message to the site owner through Resend (optional: without a key, the inbox is all there is).</summary>
public sealed class ContactMailer(IHttpClientFactory clients, IOptions<ContactOptions> options, ILogger<ContactMailer> logger)
{
    private ContactOptions O => options.Value;
    public bool IsConfigured => Missing.Count == 0;
    public string? NotifyEmail => O.NotifyEmail;
    public string FromEmail => O.FromEmail;

    public IReadOnlyList<string> Missing =>
        [.. new[] { ("Contact__ResendApiKey (or RESEND_API_KEY)", O.ResendApiKey), ("Contact__NotifyEmail (or CONTACT_TO)", O.NotifyEmail) }
            .Where(x => string.IsNullOrWhiteSpace(x.Item2)).Select(x => x.Item1)];

    public async Task<(bool Ok, string? Error)> SendAsync(string subject, string text, string? replyTo, string what, CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient("resend");
            using var send = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
            {
                Content = JsonContent.Create(new Dictionary<string, object?>
                {
                    ["from"] = O.FromEmail,
                    ["to"] = new[] { O.NotifyEmail },
                    ["reply_to"] = replyTo,
                    ["subject"] = subject,
                    ["text"] = text,
                }.Where(kv => kv.Value is not null).ToDictionary()),
            };
            send.Headers.Authorization = new("Bearer", O.ResendApiKey);
            using var response = await client.SendAsync(send, ct);
            if (response.IsSuccessStatusCode) return (true, null);
            // Resend explains itself in the body, e.g. "You can only send testing emails to your own email address".
            var detail = await response.Content.ReadAsStringAsync(ct);
            if (detail.Length > 400) detail = detail[..400];
            logger.LogWarning("Resend returned {Status} for {What}: {Detail}", (int)response.StatusCode, what, detail);
            return (false, $"{(int)response.StatusCode} {detail}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not email {What}", what);
            return (false, ex.Message);
        }
    }
}
