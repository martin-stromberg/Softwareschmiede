using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Data;

/// <summary>Entity-Framework-Core-DbContext des Status-Servers
/// (Identity-Benutzerverwaltung, Relay-Tokens, Server-Einstellungen).</summary>
public sealed class StatusServerDbContext : IdentityDbContext<ApplicationUser, IdentityRole, string>
{
    // Konvention aus SoftwareschmiedeDbContext: DateTimeOffset wird als Unix-ms (long)
    // persistiert, damit SQLite ORDER BY korrekt sortiert.
    private static readonly ValueConverter<DateTimeOffset, long> UnixMillisConverter = new(
        v => v.ToUnixTimeMilliseconds(),
        v => DateTimeOffset.FromUnixTimeMilliseconds(v));

    private static readonly ValueConverter<DateTimeOffset?, long?> NullableUnixMillisConverter = new(
        v => v.HasValue ? v.Value.ToUnixTimeMilliseconds() : (long?)null,
        v => v.HasValue ? DateTimeOffset.FromUnixTimeMilliseconds(v.Value) : (DateTimeOffset?)null);

    /// <inheritdoc/>
    public StatusServerDbContext(DbContextOptions<StatusServerDbContext> options) : base(options) { }

    /// <summary>Relay-Zugangstokens (nur Hash, niemals Klartext).</summary>
    public DbSet<RelayToken> RelayTokens => Set<RelayToken>();

    /// <summary>Admin-konfigurierbare Server-Einstellungen.</summary>
    public DbSet<ServerSetting> ServerSettings => Set<ServerSetting>();

    /// <summary>Nicht geheime Metadaten der verwalteten GitHub-App-Anbindungen.</summary>
    public DbSet<GitHubAppConnection> GitHubAppConnections => Set<GitHubAppConnection>();

    /// <summary>Dauerhaft und dedupliziert entgegengenommene GitHub-Webhook-Zustellungen.</summary>
    public DbSet<GitHubWebhookDelivery> GitHubWebhookDeliveries => Set<GitHubWebhookDelivery>();

    /// <summary>Erkannte Installationen der verwalteten GitHub Apps.</summary>
    public DbSet<GitHubAppInstallation> GitHubAppInstallations => Set<GitHubAppInstallation>();

    /// <summary>Zuordnung von Repositories zu GitHub-App-Installationen.</summary>
    public DbSet<GitHubAppInstallationRepository> GitHubAppInstallationRepositories => Set<GitHubAppInstallationRepository>();

    /// <summary>Persistente SCM-neutrale Transport-Arbeitsaufträge.</summary>
    public DbSet<ScmWorkOrder> ScmWorkOrders => Set<ScmWorkOrder>();

    /// <summary>Persistente Sequenzfortschritte logischer SCM-Ereignisströme.</summary>
    public DbSet<ScmWorkOrderEventStream> ScmWorkOrderEventStreams => Set<ScmWorkOrderEventStream>();

    /// <summary>Persistente Fortschritte der repository-bezogenen GitHub-Reconciliation.</summary>
    public DbSet<GitHubReconciliationCheckpoint> GitHubReconciliationCheckpoints => Set<GitHubReconciliationCheckpoint>();

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.LockoutEnd).HasConversion(NullableUnixMillisConverter);
        });

        modelBuilder.Entity<RelayToken>(e =>
        {
            e.HasKey(t => t.Id);
            e.Property(t => t.Id).ValueGeneratedOnAdd();
            e.Property(t => t.Label).HasMaxLength(200);
            e.Property(t => t.TokenHash).HasMaxLength(100);
            e.Property(t => t.ConsumerKind).HasConversion<string>().HasMaxLength(40);
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.Property(t => t.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(t => t.RevokedUtc).HasConversion(NullableUnixMillisConverter);
        });

        modelBuilder.Entity<ServerSetting>(e =>
        {
            e.HasKey(s => s.Key);
            e.Property(s => s.Key).HasMaxLength(100);
            e.Property(s => s.Value).HasMaxLength(500);
        });

        modelBuilder.Entity<GitHubAppConnection>(e =>
        {
            e.HasKey(c => c.Id);
            e.Property(c => c.Name).HasMaxLength(200);
            e.HasIndex(c => c.AppId);
            e.Property(c => c.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(c => c.UpdatedUtc).HasConversion(UnixMillisConverter);
        });

        modelBuilder.Entity<GitHubWebhookDelivery>(e =>
        {
            e.HasKey(d => d.Id);
            e.Property(d => d.DeliveryId).HasMaxLength(100);
            e.Property(d => d.EventType).HasMaxLength(100);
            e.Property(d => d.PayloadSha256).HasMaxLength(64);
            e.HasIndex(d => d.DeliveryId).IsUnique();
            e.HasIndex(d => d.ConnectionId);
            e.Property(d => d.ReceivedUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubAppConnection>()
                .WithMany()
                .HasForeignKey(d => d.ConnectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GitHubAppInstallation>(e =>
        {
            e.HasKey(i => i.Id);
            e.Property(i => i.AccountLogin).HasMaxLength(200);
            e.Property(i => i.AccountType).HasMaxLength(100);
            e.HasIndex(i => new { i.ConnectionId, i.InstallationId }).IsUnique();
            e.Property(i => i.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(i => i.UpdatedUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubAppConnection>()
                .WithMany()
                .HasForeignKey(i => i.ConnectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GitHubReconciliationCheckpoint>(e =>
        {
            e.HasKey(c => c.Id);
            e.HasIndex(c => new { c.ConnectionId, c.InstallationId, c.RepositoryId }).IsUnique();
            e.HasIndex(c => c.ConnectionId);
            e.Property(c => c.LastScanUtc).HasConversion(UnixMillisConverter);
            e.Property(c => c.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(c => c.UpdatedUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubAppConnection>()
                .WithMany()
                .HasForeignKey(c => c.ConnectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ScmWorkOrder>(e =>
        {
            e.HasKey(o => o.Id);
            e.Property(o => o.ScmType).HasMaxLength(50);
            e.Property(o => o.ProviderInstallationKey).HasMaxLength(200);
            e.Property(o => o.ConsumerKind).HasConversion<string>().HasMaxLength(40);
            e.Property(o => o.EventStreamKey).HasMaxLength(2200);
            e.Property(o => o.Host).HasMaxLength(200);
            e.Property(o => o.RepositoryId).HasMaxLength(300);
            e.Property(o => o.NumericRepositoryId).HasMaxLength(100);
            e.Property(o => o.RepositoryOwner).HasMaxLength(200);
            e.Property(o => o.RepositoryName).HasMaxLength(200);
            e.Property(o => o.EventType).HasMaxLength(100);
            e.Property(o => o.ReferenceKind).HasMaxLength(50);
            e.Property(o => o.ReferenceNodeId).HasMaxLength(300);
            e.Property(o => o.ReferenceUrl).HasMaxLength(1000);
            e.Property(o => o.EventKey).HasMaxLength(500);
            e.Property(o => o.EventVersionKey).HasMaxLength(800);
            e.Property(o => o.DeduplicationKey).HasMaxLength(800);
            e.Property(o => o.SourceDeliveryKey).HasMaxLength(200);
            e.Property(o => o.LeaseOwner).HasMaxLength(200);
            e.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(o => o.DeduplicationKey).IsUnique();
            e.HasIndex(o => o.EventVersionKey).IsUnique();
            e.HasIndex(o => o.ProviderInstallationKey);
            e.HasIndex(o => new { o.EventStreamKey, o.ServerSequence }).IsUnique();
            e.HasIndex(o => new { o.ConsumerKind, o.Status, o.NextAttemptUtc });
            e.HasIndex(o => new { o.Status, o.NextAttemptUtc });
            e.HasIndex(o => o.LeaseUntilUtc);
            e.HasIndex(o => o.CompletedUtc);
            e.HasIndex(o => o.FailedUtc);
            e.Property(o => o.EventTimestampUtc).HasConversion(UnixMillisConverter);
            e.Property(o => o.NextAttemptUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(o => o.LeaseUntilUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(o => o.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(o => o.UpdatedUtc).HasConversion(UnixMillisConverter);
            e.Property(o => o.CompletedUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(o => o.FailedUtc).HasConversion(NullableUnixMillisConverter);
        });

        modelBuilder.Entity<ScmWorkOrderEventStream>(e =>
        {
            e.HasKey(s => s.StreamKey);
            e.Property(s => s.StreamKey).HasMaxLength(2200);
        });

        modelBuilder.Entity<GitHubAppInstallationRepository>(e =>
        {
            e.HasKey(r => r.Id);
            e.Property(r => r.FullName).HasMaxLength(300);
            e.HasIndex(r => new { r.InstallationRowId, r.RepositoryId }).IsUnique();
            e.HasIndex(r => r.RepositoryId);
            e.HasIndex(r => r.FullName);
            e.Property(r => r.CreatedUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubAppInstallation>()
                .WithMany(i => i.Repositories)
                .HasForeignKey(r => r.InstallationRowId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
