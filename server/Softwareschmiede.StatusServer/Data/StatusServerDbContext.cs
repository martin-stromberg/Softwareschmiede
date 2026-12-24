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

    /// <summary>Pro Auftrag persistierte individuelle Sperrfristen freigebender Besitzer.</summary>
    public DbSet<ScmWorkOrderReleaseBackoff> ScmWorkOrderReleaseBackoffs => Set<ScmWorkOrderReleaseBackoff>();

    /// <summary>Persistierte Erstregistrierungs-Watermarks der Consumer-Arten (Backfill-Horizont).</summary>
    public DbSet<ScmConsumerKindWatermark> ScmConsumerKindWatermarks => Set<ScmConsumerKindWatermark>();

    /// <summary>Persistente Sequenzfortschritte logischer SCM-Ereignisströme.</summary>
    public DbSet<ScmWorkOrderEventStream> ScmWorkOrderEventStreams => Set<ScmWorkOrderEventStream>();

    /// <summary>Persistente Fortschritte der repository-bezogenen GitHub-Reconciliation.</summary>
    public DbSet<GitHubReconciliationCheckpoint> GitHubReconciliationCheckpoints => Set<GitHubReconciliationCheckpoint>();

    /// <summary>Kumulativ-historischer Katalog eindeutig erkannter GitHub-Repositories.</summary>
    public DbSet<GitHubRepositoryCatalogEntry> GitHubRepositoryCatalogEntries => Set<GitHubRepositoryCatalogEntry>();

    /// <summary>Lokal persistierte Stammdaten echter GitHub-Issues.</summary>
    public DbSet<GitHubRepositoryIssue> GitHubRepositoryIssues => Set<GitHubRepositoryIssue>();

    /// <summary>Ereigniszeilen zu Issues (rekonstruiert oder echt beobachtet).</summary>
    public DbSet<GitHubRepositoryIssueEvent> GitHubRepositoryIssueEvents => Set<GitHubRepositoryIssueEvent>();

    /// <summary>Persistente Sync-Zustände und authoritative Queue der Issue-Statistik.</summary>
    public DbSet<GitHubRepositoryStatisticsSyncState> GitHubRepositoryStatisticsSyncStates => Set<GitHubRepositoryStatisticsSyncState>();

    /// <summary>Vorberechnete Statistik-Snapshots der Repositories.</summary>
    public DbSet<GitHubRepositoryStatisticsSnapshot> GitHubRepositoryStatisticsSnapshots => Set<GitHubRepositoryStatisticsSnapshot>();

    /// <summary>Persistierte Monatszeilen der Issue-Aktivität.</summary>
    public DbSet<GitHubRepositoryStatisticsMonthlyPoint> GitHubRepositoryStatisticsMonthlyPoints => Set<GitHubRepositoryStatisticsMonthlyPoint>();

    /// <summary>Persistierte tägliche Backlog-Stützstellen.</summary>
    public DbSet<GitHubRepositoryStatisticsBacklogPoint> GitHubRepositoryStatisticsBacklogPoints => Set<GitHubRepositoryStatisticsBacklogPoint>();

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
            e.Property(c => c.LastRejectedWebhookUtc).HasConversion(NullableUnixMillisConverter);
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
            e.HasIndex(o => o.NumericRepositoryId);
            e.Property(o => o.EventTimestampUtc).HasConversion(UnixMillisConverter);
            e.Property(o => o.NextAttemptUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(o => o.LeaseUntilUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(o => o.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(o => o.UpdatedUtc).HasConversion(UnixMillisConverter);
            e.Property(o => o.CompletedUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(o => o.FailedUtc).HasConversion(NullableUnixMillisConverter);
        });

        modelBuilder.Entity<ScmWorkOrderReleaseBackoff>(e =>
        {
            e.HasKey(b => new { b.WorkOrderId, b.Owner });
            e.Property(b => b.Owner).HasMaxLength(200);
            e.Property(b => b.BackoffUntilUtc).HasConversion(UnixMillisConverter);
            e.HasOne<ScmWorkOrder>()
                .WithMany()
                .HasForeignKey(b => b.WorkOrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ScmWorkOrderEventStream>(e =>
        {
            e.HasKey(s => s.StreamKey);
            e.Property(s => s.StreamKey).HasMaxLength(2200);
        });

        modelBuilder.Entity<ScmConsumerKindWatermark>(e =>
        {
            e.HasKey(w => w.ConsumerKind);
            e.Property(w => w.ConsumerKind).HasMaxLength(40);
            e.Property(w => w.FirstRegisteredUtc).HasConversion(UnixMillisConverter);
            e.Property(w => w.UpdatedUtc).HasConversion(UnixMillisConverter);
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

        modelBuilder.Entity<GitHubRepositoryCatalogEntry>(e =>
        {
            e.HasKey(c => c.RepositoryId);
            // Die numerische Id wird extern von GitHub vergeben und immer explizit
            // eingefügt — kein Autoincrement auf einem fremdvergebenen Primärschlüssel.
            e.Property(c => c.RepositoryId).ValueGeneratedNever();
            e.Property(c => c.Owner).HasMaxLength(200);
            e.Property(c => c.Name).HasMaxLength(200);
            e.Property(c => c.FullName).HasMaxLength(300);
            e.Property(c => c.FullNameNormalized).HasMaxLength(300);
            e.Property(c => c.HtmlUrl).HasMaxLength(1000);
            e.HasIndex(c => c.FullNameNormalized);
            e.HasIndex(c => c.Sources);
            e.Property(c => c.RepositoryCreatedUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(c => c.FirstSeenUtc).HasConversion(UnixMillisConverter);
            e.Property(c => c.LastSeenUtc).HasConversion(UnixMillisConverter);
            e.Property(c => c.UpdatedUtc).HasConversion(UnixMillisConverter);
        });

        modelBuilder.Entity<GitHubRepositoryIssue>(e =>
        {
            e.HasKey(i => new { i.RepositoryId, i.Number });
            e.Property(i => i.State).HasMaxLength(16);
            e.HasIndex(i => new { i.RepositoryId, i.IssueId }).IsUnique();
            e.HasIndex(i => new { i.RepositoryId, i.CreatedUtc });
            e.HasIndex(i => new { i.RepositoryId, i.ClosedUtc });
            e.HasIndex(i => new { i.RepositoryId, i.LastSeenUtc });
            e.Property(i => i.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(i => i.UpdatedUtc).HasConversion(UnixMillisConverter);
            e.Property(i => i.ClosedUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(i => i.FirstSeenUtc).HasConversion(UnixMillisConverter);
            e.Property(i => i.LastSeenUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubRepositoryCatalogEntry>()
                .WithMany()
                .HasForeignKey(i => i.RepositoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GitHubRepositoryIssueEvent>(e =>
        {
            e.HasKey(v => v.Id);
            e.Property(v => v.EventType).HasMaxLength(30);
            e.Property(v => v.Source).HasMaxLength(30);
            e.HasIndex(v => new { v.RepositoryId, v.IssueNumber, v.EventType, v.OccurredUtc }).IsUnique();
            e.Property(v => v.OccurredUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubRepositoryIssue>()
                .WithMany()
                .HasForeignKey(v => new { v.RepositoryId, v.IssueNumber })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GitHubRepositoryStatisticsSyncState>(e =>
        {
            e.HasKey(s => s.RepositoryId);
            e.Property(s => s.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(s => s.Stage).HasMaxLength(64);
            e.Property(s => s.ScanKind).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.LastError).HasMaxLength(1000);
            e.Property(s => s.LeaseOwner).HasMaxLength(200);
            e.Property(s => s.CredentialKind).HasConversion<string?>().HasMaxLength(24);
            e.HasIndex(s => new { s.Status, s.NextRetryUtc, s.LeaseUntilUtc });
            e.Property(s => s.ScanStartedUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.ScanSinceUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.ScanThroughUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.ResumeAnchorUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.WatermarkUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.LastFullScanUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.LastSuccessUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.LastAttemptUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.LastErrorUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.NextRetryUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.LeaseUntilUtc).HasConversion(NullableUnixMillisConverter);
            e.Property(s => s.QueuedAtUtc).HasConversion(UnixMillisConverter);
            e.Property(s => s.CreatedUtc).HasConversion(UnixMillisConverter);
            e.Property(s => s.UpdatedUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubRepositoryCatalogEntry>()
                .WithMany()
                .HasForeignKey(s => s.RepositoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GitHubRepositoryStatisticsSnapshot>(e =>
        {
            e.HasKey(s => s.RepositoryId);
            e.Property(s => s.TrendState).HasConversion<string>().HasMaxLength(32);
            e.Property(s => s.ComputedUtc).HasConversion(UnixMillisConverter);
            e.Property(s => s.DataThroughUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubRepositoryCatalogEntry>()
                .WithMany()
                .HasForeignKey(s => s.RepositoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GitHubRepositoryStatisticsMonthlyPoint>(e =>
        {
            e.HasKey(p => new { p.RepositoryId, p.MonthKey });
            e.Property(p => p.MonthKey).HasMaxLength(7);
            e.Property(p => p.MonthStartUtc).HasConversion(UnixMillisConverter);
            e.Property(p => p.MonthEndUtc).HasConversion(UnixMillisConverter);
            e.HasOne<GitHubRepositoryCatalogEntry>()
                .WithMany()
                .HasForeignKey(p => p.RepositoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GitHubRepositoryStatisticsBacklogPoint>(e =>
        {
            e.HasKey(p => new { p.RepositoryId, p.DateKey });
            e.Property(p => p.DateKey).HasMaxLength(10);
            e.HasOne<GitHubRepositoryCatalogEntry>()
                .WithMany()
                .HasForeignKey(p => p.RepositoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
