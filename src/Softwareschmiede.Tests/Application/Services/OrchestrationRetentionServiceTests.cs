using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Tests.Helpers;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der automatischen v1-Retention der smarten Orchestrierung: 90 Tage Audit,
/// 30 Tage abgeschlossene Ereignisse/Rohpayloads und 7 Tage verwaiste COPILOT_HOME-Reste —
/// niemals jedoch aktiv oder durable referenzierte Sessions.</summary>
public sealed class OrchestrationRetentionServiceTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-orchestration-retention-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly string _sessionRoot = Path.Combine(Path.GetTempPath(), "sws-orchestration-retention-root-" + Guid.NewGuid().ToString("N"));

    /// <summary>Räumt die Testdatenbank und das isolierte Session-Wurzelverzeichnis auf.</summary>
    public void Dispose()
    {
        try { if (File.Exists(_databasePath)) File.Delete(_databasePath); } catch (IOException) { }
        try { if (Directory.Exists(_sessionRoot)) Directory.Delete(_sessionRoot, recursive: true); } catch (IOException) { }
    }

    private (OrchestrationRetentionService Service, TestTimeProvider Time, ServiceProvider Provider) CreateSut()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SoftwareschmiedeDbContext>(options => options.UseSqlite($"Data Source={_databasePath}"));
        services.AddScoped<ProjectOrchestrationEventStore>();
        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>().Database.Migrate();
        }

        var manager = new ProjectOrchestrationSessionManager(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Mock.Of<IOrchestrationMcpServer>(),
            new Softwareschmiede.Tests.Infrastructure.Orchestration.FixedOrchestrationAgentBackendFactory(Mock.Of<IOrchestrationAgentBackend>()),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            _sessionRoot);
        var time = new TestTimeProvider { Now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero) };
        return (new OrchestrationRetentionService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            manager,
            time,
            NullLogger<OrchestrationRetentionService>.Instance,
            _sessionRoot), time, provider);
    }

    private static async Task<Guid> AddProjectAsync(SoftwareschmiedeDbContext db, string? sessionId = null)
    {
        var project = new Project
        {
            Id = Guid.NewGuid(),
            Name = "Retentionprojekt",
            CreatedAt = DateTimeOffset.UtcNow,
            OrchestrationSessionId = sessionId,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return project.Id;
    }

    /// <summary>Audit-Einträge werden nach 90 Tagen, abgeschlossene Ereignisse samt Rohpayload
    /// nach 30 Tagen entfernt; jüngere und unverarbeitete Einträge bleiben vollständig erhalten.</summary>
    [Fact]
    public async Task RunOnce_EnforcesAuditAndCompletedEventRetention()
    {
        var (sut, time, provider) = CreateSut();
        Guid projectId;
        Guid oldCompletedId = Guid.NewGuid();
        Guid youngCompletedId = Guid.NewGuid();
        Guid pendingId = Guid.NewGuid();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            projectId = await AddProjectAsync(db);
            db.ProjectOrchestrationEvents.AddRange(
                new ProjectOrchestrationEvent
                {
                    Id = oldCompletedId,
                    ProjectId = projectId,
                    LocalSequence = 1,
                    EventKey = "old-completed",
                    EventType = "issues.opened",
                    Kind = "IssueCreated",
                    NormalizedPayload = "{}",
                    RawPayload = "raw",
                    OccurredUtc = time.Now.AddDays(-31),
                    IngestedUtc = time.Now.AddDays(-31),
                    Status = ProjectOrchestrationEventStatus.Completed,
                    CompletedUtc = time.Now.AddDays(-31),
                },
                new ProjectOrchestrationEvent
                {
                    Id = youngCompletedId,
                    ProjectId = projectId,
                    LocalSequence = 2,
                    EventKey = "young-completed",
                    EventType = "issues.opened",
                    Kind = "IssueCreated",
                    NormalizedPayload = "{}",
                    OccurredUtc = time.Now.AddDays(-29),
                    IngestedUtc = time.Now.AddDays(-29),
                    Status = ProjectOrchestrationEventStatus.Completed,
                    CompletedUtc = time.Now.AddDays(-29),
                },
                new ProjectOrchestrationEvent
                {
                    Id = pendingId,
                    ProjectId = projectId,
                    LocalSequence = 3,
                    EventKey = "pending",
                    EventType = "issues.opened",
                    Kind = "IssueCreated",
                    NormalizedPayload = "{}",
                    OccurredUtc = time.Now.AddDays(-60),
                    IngestedUtc = time.Now.AddDays(-60),
                    Status = ProjectOrchestrationEventStatus.Pending,
                });
            db.ProjectOrchestrationAuditEntries.AddRange(
                new ProjectOrchestrationAuditEntry
                {
                    ProjectId = projectId,
                    CanonicalRepositoryAddress = "github/repository",
                    ToolName = "submit_result",
                    Outcome = "Success",
                    TimestampUtc = time.Now.AddDays(-91),
                    CorrelationId = "old",
                },
                new ProjectOrchestrationAuditEntry
                {
                    ProjectId = projectId,
                    CanonicalRepositoryAddress = "github/repository",
                    ToolName = "submit_result",
                    Outcome = "Success",
                    TimestampUtc = time.Now.AddDays(-89),
                    CorrelationId = "young",
                });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        using var verifyScope = provider.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var remainingEvents = await verifyDb.ProjectOrchestrationEvents.AsNoTracking().Select(x => x.Id).ToListAsync(TestContext.Current.CancellationToken);
        remainingEvents.Should().BeEquivalentTo([youngCompletedId, pendingId],
            "nur abgeschlossene Ereignisse nach Ablauf von 30 Tagen werden physikalisch gelöscht");
        var auditCorrelationIds = await verifyDb.ProjectOrchestrationAuditEntries.AsNoTracking().Select(x => x.CorrelationId).ToListAsync(TestContext.Current.CancellationToken);
        auditCorrelationIds.Should().Equal(new[] { "young" }, "Auditdaten werden nach 90 Tagen entfernt");
    }

    /// <summary>Verwaiste COPILOT_HOME-Reste werden erst sieben Tage nach dem letzten Schreibzugriff
    /// entfernt. Projekte mit persistierter SessionId bleiben auch dann geschützt, wenn gerade kein
    /// Host-Prozess läuft; junge Reste bleiben ebenfalls erhalten.</summary>
    [Fact]
    public async Task RunOnce_DeletesOnlyOrphanedCopilotHomeOlderThanSevenDays()
    {
        var (sut, time, provider) = CreateSut();
        Guid protectedProjectId;
        Guid orphanedProjectId;
        Guid youngProjectId;
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            protectedProjectId = await AddProjectAsync(db, "durable-session");
            orphanedProjectId = await AddProjectAsync(db);
            youngProjectId = await AddProjectAsync(db);
        }

        var protectedDirectory = CreateSessionDirectory(protectedProjectId, time.Now.AddDays(-10));
        var orphanedDirectory = CreateSessionDirectory(orphanedProjectId, time.Now.AddDays(-8));
        var youngDirectory = CreateSessionDirectory(youngProjectId, time.Now.AddDays(-6));
        var unknownProjectDirectory = CreateSessionDirectory(Guid.NewGuid(), time.Now.AddDays(-30));

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        Directory.Exists(protectedDirectory).Should().BeTrue("eine durable SessionId ist eine aktive Referenz und schützt das Sessionverzeichnis");
        Directory.Exists(youngDirectory).Should().BeTrue("die 7-Tage-Frist ist noch nicht abgelaufen");
        Directory.Exists(orphanedDirectory).Should().BeFalse("verwaiste Reste werden nach 7 Tagen gelöscht");
        Directory.Exists(unknownProjectDirectory).Should().BeFalse("auch Reste gelöschter/unbekannter Projekte sind verwaist");
    }

    private string CreateSessionDirectory(Guid projectId, DateTimeOffset lastWriteUtc)
    {
        var directory = Path.Combine(_sessionRoot, projectId.ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "session-state.json"), "{}");
        SetLastWriteTimeRecursive(directory, lastWriteUtc.UtcDateTime);
        return directory;
    }

    private static void SetLastWriteTimeRecursive(string directory, DateTime utc)
    {
        Directory.SetLastWriteTimeUtc(directory, utc);
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, utc);
        }

        foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories))
        {
            Directory.SetLastWriteTimeUtc(child, utc);
        }
    }
}
