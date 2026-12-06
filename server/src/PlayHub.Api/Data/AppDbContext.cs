using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PlayHub.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    /// <summary>Sign-in cookie encryption keys, when no key folder is configured (see Program.cs).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<User> Users => Set<User>();
    public DbSet<UserLogin> UserLogins => Set<UserLogin>();
    public DbSet<GameRecord> GameRecords => Set<GameRecord>();
    public DbSet<GameParticipant> GameParticipants => Set<GameParticipant>();
    public DbSet<BingoTheme> BingoThemes => Set<BingoTheme>();
    public DbSet<BingoWord> BingoWords => Set<BingoWord>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AiInteraction> AiInteractions => Set<AiInteraction>();
    public DbSet<AiFeedback> AiFeedback => Set<AiFeedback>();
    public DbSet<AiEvalRun> AiEvalRuns => Set<AiEvalRun>();
    public DbSet<Friendship> Friendships => Set<Friendship>();
    public DbSet<DirectMessage> DirectMessages => Set<DirectMessage>();
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<PartyMember> PartyMembers => Set<PartyMember>();
    public DbSet<PartyMessage> PartyMessages => Set<PartyMessage>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // SQLite (tests / quick local runs) cannot compare DateTimeOffset values; store them as ticks there.
        if (Database.IsSqlite())
        {
            builder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        }
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Property(u => u.DisplayName).HasMaxLength(32);
            e.Property(u => u.Email).HasMaxLength(256);
            e.Property(u => u.AvatarUrl).HasMaxLength(512);
            e.Property(u => u.BanReason).HasMaxLength(500);
            e.Property(u => u.Role).HasConversion<string>().HasMaxLength(16);
            e.Property(u => u.NormalizedName).HasMaxLength(32);
            e.Property(u => u.NormalizedEmail).HasMaxLength(256);
            e.Property(u => u.Username).HasMaxLength(20);
            e.HasIndex(u => u.NormalizedName);
            e.HasIndex(u => u.Username).IsUnique();
            e.HasIndex(u => u.NormalizedEmail).IsUnique();
        });

        b.Entity<UserLogin>(e =>
        {
            e.Property(l => l.Provider).HasMaxLength(32);
            e.Property(l => l.ProviderKey).HasMaxLength(256);
            e.Property(l => l.PasswordHash).HasMaxLength(256);
            e.HasIndex(l => new { l.Provider, l.ProviderKey }).IsUnique();
            e.HasOne(l => l.User).WithMany(u => u.Logins).HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<GameRecord>(e =>
        {
            e.Property(g => g.GameType).HasMaxLength(32);
            e.Property(g => g.RoomCode).HasMaxLength(16);
            e.Property(g => g.RoomName).HasMaxLength(64);
            e.HasIndex(g => new { g.GameType, g.EndedAt });
            e.HasIndex(g => g.EndedAt);
        });

        b.Entity<GameParticipant>(e =>
        {
            e.HasKey(p => new { p.GameRecordId, p.UserId });
            e.Property(p => p.Result).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(p => p.UserId);
            e.HasOne(p => p.GameRecord).WithMany(g => g.Participants).HasForeignKey(p => p.GameRecordId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.User).WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<BingoTheme>(e =>
        {
            e.Property(t => t.Name).HasMaxLength(48);
            e.Property(t => t.NormalizedName).HasMaxLength(48);
            e.Property(t => t.Source).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(t => t.NormalizedName).IsUnique();
            e.HasMany(t => t.Words).WithOne(w => w.Theme).HasForeignKey(w => w.ThemeId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BingoWord>(e => e.Property(w => w.Text).HasMaxLength(32));

        b.Entity<AiInteraction>(e =>
        {
            e.Property(a => a.Feature).HasConversion<string>().HasMaxLength(24);
            e.Property(a => a.Outcome).HasConversion<string>().HasMaxLength(16);
            e.Property(a => a.Provider).HasMaxLength(16);
            e.Property(a => a.Model).HasMaxLength(64);
            e.Property(a => a.SystemPrompt).HasMaxLength(4000);
            e.Property(a => a.UserPrompt).HasMaxLength(8000);
            e.Property(a => a.Response).HasMaxLength(8000);
            e.Property(a => a.Note).HasMaxLength(500);
            e.Property(a => a.RoomCode).HasMaxLength(16);
            e.HasIndex(a => a.CreatedAt);
            e.HasIndex(a => new { a.Feature, a.CreatedAt });
            e.HasIndex(a => a.EvalRunId);
            e.HasIndex(a => a.UserId);
        });
        b.Entity<AiFeedback>(e =>
        {
            e.Property(f => f.FlaggedWordsJson).HasMaxLength(2000);
            e.HasIndex(f => new { f.InteractionId, f.UserId }).IsUnique();
            e.HasIndex(f => f.UserId);
            e.HasOne(f => f.Interaction).WithMany(i => i.Feedback).HasForeignKey(f => f.InteractionId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AiEvalRun>(e =>
        {
            e.Property(r => r.Provider).HasMaxLength(16);
            e.Property(r => r.Model).HasMaxLength(64);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(r => r.Note).HasMaxLength(500);
            e.HasIndex(r => r.StartedAt);
        });
        b.Entity<AuditLog>(e =>
        {
            e.Property(a => a.Action).HasMaxLength(64);
            e.Property(a => a.Details).HasMaxLength(1000);
            e.HasIndex(a => a.CreatedAt);
        });

        // ---------------------------------------------------------------- social
        b.Entity<Friendship>(e =>
        {
            e.Property(f => f.PairKey).HasMaxLength(73);
            e.Property(f => f.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(f => f.PairKey).IsUnique();
            e.HasIndex(f => f.RequesterId);
            e.HasIndex(f => f.AddresseeId);
        });
        b.Entity<DirectMessage>(e =>
        {
            e.Property(m => m.Text).HasMaxLength(1000);
            e.HasIndex(m => new { m.FromId, m.ToId, m.Id });
            e.HasIndex(m => new { m.ToId, m.ReadAt });
            e.HasIndex(m => m.SentAt);
        });
        b.Entity<Party>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(32);
            e.HasMany(p => p.Members).WithOne(m => m.Party).HasForeignKey(m => m.PartyId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PartyMember>(e =>
        {
            e.HasIndex(m => new { m.PartyId, m.UserId }).IsUnique();
            e.HasIndex(m => m.UserId);
        });
        b.Entity<PartyMessage>(e =>
        {
            e.Property(m => m.Text).HasMaxLength(1000);
            e.HasIndex(m => new { m.PartyId, m.Id });
            e.HasIndex(m => m.SentAt);
            e.HasOne<Party>().WithMany().HasForeignKey(m => m.PartyId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ContactMessage>(e =>
        {
            e.Property(m => m.Name).HasMaxLength(64);
            e.Property(m => m.Email).HasMaxLength(256);
            e.Property(m => m.Subject).HasMaxLength(120);
            e.Property(m => m.Body).HasMaxLength(4000);
            e.HasIndex(m => m.CreatedAt);
        });
    }
}
