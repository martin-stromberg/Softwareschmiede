using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.IntegrationTests.Infrastructure;

/// <summary>Prüft Persistenzgenauigkeit, Monotonie und Laufende-Stabilität von <c>WorkItem.LastActivityUtc</c>
/// gegen eine echte SQLite-Datenbank.</summary>
public sealed class WorkItemLastActivityPersistenceTests
{
    /// <summary>Ein verspäteter älterer Schreiber ersetzt einen bereits persistierten neueren Wert nicht;
    /// die Aktualisierung bleibt auf die DbContext-Unix-ms-Genauigkeit normiert.</summary>
    [Fact]
    public async Task TryAdvanceLastActivityUtc_LateOlderWriter_DoesNotMoveValueBackwards()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        var workItemId = await SeedWorkItemAsync(db);
        await using var context = db.CreateNewContext();
        var service = CreateWorkItemService(context);
        var newerWithSubMsTicks = DateTimeOffset.FromUnixTimeMilliseconds(1_767_000_000_123).AddTicks(9_999);
        var older = DateTimeOffset.FromUnixTimeMilliseconds(1_767_000_000_100);

        (await service.TryAdvanceLastActivityUtcAsync(workItemId, newerWithSubMsTicks, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await service.TryAdvanceLastActivityUtcAsync(workItemId, older, TestContext.Current.CancellationToken)).Should().BeFalse();

        await using var verificationContext = db.CreateNewContext();
        var persisted = await verificationContext.WorkItems.FindAsync([workItemId], TestContext.Current.CancellationToken);
        persisted!.LastActivityUtc.Should().Be(DateTimeOffset.FromUnixTimeMilliseconds(1_767_000_000_123));
    }

    /// <summary>Konkurrierende Schreiber aus unabhängigen DbContexts konvergieren atomar auf dem höchsten
    /// bekannten Unix-ms-Wert — unabhängig von ihrer tatsächlichen Commit-Reihenfolge.</summary>
    [Fact]
    public async Task TryAdvanceLastActivityUtc_ConcurrentWriters_KeepsAtomicMaximum()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        var workItemId = await SeedWorkItemAsync(db);
        var baseMs = 1_767_000_500_000;
        var values = Enumerable.Range(0, 12)
            .Select(index => DateTimeOffset.FromUnixTimeMilliseconds(baseMs + index))
            .ToArray();

        await Task.WhenAll(values.Select(async value =>
        {
            await using var context = db.CreateNewContext();
            var service = CreateWorkItemService(context);
            await service.TryAdvanceLastActivityUtcAsync(workItemId, value, TestContext.Current.CancellationToken);
        }));

        // Verspäteter Nachzügler mit einem älteren Zeitstempel nach Abschluss aller parallelen Schreiber.
        await using (var lateContext = db.CreateNewContext())
        {
            var lateService = CreateWorkItemService(lateContext);
            (await lateService.TryAdvanceLastActivityUtcAsync(
                workItemId,
                DateTimeOffset.FromUnixTimeMilliseconds(baseMs),
                TestContext.Current.CancellationToken)).Should().BeFalse();
        }

        await using var verificationContext = db.CreateNewContext();
        var persisted = await verificationContext.WorkItems.FindAsync([workItemId], TestContext.Current.CancellationToken);
        persisted!.LastActivityUtc.Should().Be(DateTimeOffset.FromUnixTimeMilliseconds(baseMs + 11));
    }

    /// <summary>Das Beenden eines Laufs und reine Laufzeit-/Heartbeat-Nachführung verändern den historischen
    /// Aktivitätswert nicht.</summary>
    [Fact]
    public async Task RunLifecycleAndHeartbeat_DoNotResetOrAdvanceLastActivityUtc()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        var workItemId = await SeedWorkItemAsync(db);
        var activity = DateTimeOffset.FromUnixTimeMilliseconds(1_767_000_800_000);
        await using var context = db.CreateNewContext();
        var service = CreateWorkItemService(context);

        (await service.TryAdvanceLastActivityUtcAsync(workItemId, activity, TestContext.Current.CancellationToken)).Should().BeTrue();
        await service.SetActiveRunAsync(workItemId, "run-1", TestContext.Current.CancellationToken);
        await service.EnsureActiveRunAsync(workItemId, () => WorkItemRunStatus.WaitingForInput, TestContext.Current.CancellationToken);
        await service.EndActiveRunAsync(workItemId, TestContext.Current.CancellationToken);

        await using var verificationContext = db.CreateNewContext();
        var persisted = await verificationContext.WorkItems.FindAsync([workItemId], TestContext.Current.CancellationToken);
        persisted!.LastActivityUtc.Should().Be(activity);
    }


    /// <summary>Der produktive zentrale Recorder nutzt einen frischen DI-Scope, bestimmt den
    /// Übergabezeitpunkt erst beim Aufruf und persistiert ihn mit der Unix-ms-Genauigkeit des
    /// DbContext. Zugleich ist der Aufruf best-effort: Eine fehlende Aufgabe wird protokolliert,
    /// aber nicht zum Fehler der bereits bestätigten Übergabe.</summary>
    [Fact]
    public async Task WorkItemActivityRecorder_ConfirmedHandover_PersistsUnixMillisecondTimestampBestEffort()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        var workItemId = await SeedWorkItemAsync(db);
        var clock = new TestTimeProvider
        {
            Now = DateTimeOffset.FromUnixTimeMilliseconds(1_767_001_000_123).AddTicks(9_999),
        };
        var services = new ServiceCollection()
            .AddLogging()
            .AddDbContext<SoftwareschmiedeDbContext>(options => options.UseSqlite($"Data Source={db.DbFilePath}"))
            .AddScoped<TodoService>()
            .AddScoped<WorkItemService>()
            .AddSingleton<TimeProvider>(clock)
            .BuildServiceProvider();
        var recorder = new WorkItemActivityRecorder(
            services.GetRequiredService<IServiceScopeFactory>(),
            clock,
            NullLogger<WorkItemActivityRecorder>.Instance);

        await recorder.RecordPromptHandoverAsync(workItemId);
        // Best-effort-Grenze: Eine inzwischen fehlende/unbekannte Aufgabe macht die bereits
        // bestätigte Übergabe nicht rückwirkend zum Fehler.
        await recorder.RecordPromptHandoverAsync(Guid.NewGuid());

        await using var verificationContext = db.CreateNewContext();
        var persisted = await verificationContext.WorkItems.FindAsync([workItemId], TestContext.Current.CancellationToken);
        persisted!.LastActivityUtc.Should().Be(DateTimeOffset.FromUnixTimeMilliseconds(1_767_001_000_123));
    }

    private static WorkItemService CreateWorkItemService(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext context)
        => new(
            context,
            NullLogger<WorkItemService>.Instance,
            new TodoService(context, NullLogger<TodoService>.Instance));

    private static async Task<Guid> SeedWorkItemAsync(DatabaseFixture db)
    {
        var project = new Project
        {
            Id = Guid.NewGuid(),
            Name = "Aktivitätsprojekt",
            CreatedAt = DateTimeOffset.UtcNow,
            Status = ProjectStatus.Active,
        };
        var workItem = new WorkItem
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            Title = "Aktivitätsaufgabe",
            Status = WorkItemStatus.Started,
            ExecutionStatus = WorkItemExecutionStatus.NotStarted,
            CreatedAt = DateTimeOffset.UtcNow,
            Kind = WorkItemKind.Manual,
        };
        db.Context.Projects.Add(project);
        db.Context.WorkItems.Add(workItem);
        await db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return workItem.Id;
    }
}
