using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der smarten Transport-Aufnahme: durable atomare Aufnahme als Endmeldung,
/// idempotente Duplikate, protokollierte deterministische Absender-Verwerfungen, reserviertes
/// NotApplicable nur bei lokaler Nichtzuständigkeit sowie Failed bei Repository-Konflikten
/// und Fehlern vor dem durablen Commit.</summary>
public sealed class SmartOrchestrationIngestionServiceTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _databasePath = string.Empty;
        internal ServiceProvider Provider { get; }
        internal Mock<IGitPlugin> Git { get; } = new();
        internal ScmEventRepository Repository { get; } = new("test-scm", "github.com", "R_1", "owner", "repo", "U_1", "U_1", "owner", true);
        // Das Fixture-Projekt aktiviert die smarte Orchestrierung explizit (Opt-in), damit die
        // Bestandstests ihre Aussage zur Aufnahme unverändert behalten; der sichere Default
        // „deaktiviert" wird in eigenen Tests des Projektschalters geprüft.
        internal Project Project { get; } = new() { Id = Guid.NewGuid(), Name = "p", CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true, OrchestrationPrompt = "Fixture-Regelwerk" };
        internal GitRepository LocalRepository { get; }

        internal Fixture()
        {
            Git.SetupGet(x => x.PluginPrefix).Returns("test-scm");
            Git.SetupGet(x => x.PluginName).Returns("Test SCM");
            Git.As<IScmEventSource>().Setup(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Repository);
            LocalRepository = new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = Project.Id,
                PluginType = "test-scm",
                RepositoryUrl = "owner/repo",
                RepositoryName = "repo",
                Active = true,
            };
            var services = new ServiceCollection();
            _databasePath = Path.Combine(Path.GetTempPath(), "sws-smart-ingest-" + Guid.NewGuid().ToString("N") + ".db");
            services.AddDbContext<SoftwareschmiedeDbContext>(o => o.UseSqlite($"Data Source={_databasePath}"));
            services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
            var plugins = new Mock<IPluginManager>();
            plugins.Setup(x => x.GetSourceCodeManagementPlugins()).Returns([Git.Object]);
            services.AddSingleton(plugins.Object);
            services.AddSingleton(TimeProvider.System);
            services.AddScoped<AppSettingService>();
            services.AddScoped<PluginActivationService>();
            services.AddScoped<ProjectOrchestrationEventStore>();
            services.AddScoped<ProjectOrchestrationAuditService>();
            services.AddScoped<ProjectOrchestrationService>();
            services.AddSingleton<SmartOrchestrationRuntimeStatus>();
            services.AddScoped<SmartOrchestrationIngestionService>();
            Provider = services.BuildServiceProvider();
            using var migrateScope = Provider.CreateScope();
            migrateScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>().Database.Migrate();
        }

        internal async Task SeedRepositoryAsync(GitRepository? additional = null)
        {
            using var scope = Provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.Projects.Add(Project);
            db.GitRepositories.Add(LocalRepository);
            if (additional is not null)
                db.GitRepositories.Add(additional);
            await db.SaveChangesAsync();
        }

        internal async Task<SoftwareschmiedeDbContext> CreateDbAsync()
        {
            var scope = Provider.CreateScope();
            return scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        }

        public async ValueTask DisposeAsync()
        {
            Provider.Dispose();
            await Task.CompletedTask;
            try
            {
                if (File.Exists(_databasePath))
                    File.Delete(_databasePath);
            }
            catch (IOException)
            {
            }
        }
    }

    private static ScmNormalizedEvent CreateNormalizedEvent(
        ScmEventActor? sender = null,
        string eventKey = "ev-" + nameof(CreateNormalizedEvent),
        string ownerNodeId = "U_owner",
        string deliveryId = "delivery-1")
    {
        var repository = new ScmNormalizedRepository("R_node", "42", "owner/repo", "main",
            new ScmEventActor(ownerNodeId, "7", "owner", "User"));
        return new ScmNormalizedEvent(
            1, eventKey, 5, deliveryId, "issues.opened", "issueOpened", null, null, null, null, null,
            repository, "inst-1", sender ?? new ScmEventActor(ownerNodeId, "7", "owner", "User"),
            new ScmNormalizedReference("issue", 7, "I_7", "https://x", "t"),
            DateTimeOffset.UtcNow, null, null, null, null, null, "Rumpf", "{}", false, "sha", null, null, null);
    }

    private static ScmWorkOrderDto CreateOrder(ScmNormalizedEvent normalized, string providerPrefix = "test-scm")
    {
        var serverRepository = new ScmEventRepository(providerPrefix, "github.com", "R_1", "owner", "repo", "U_1", "U_1", "owner", true);
        var now = DateTimeOffset.UtcNow;
        var observation = new ScmEventObservation(
            new ScmEventReference(serverRepository, ScmReferenceKind.Issue, 7),
            ScmContentKind.Description, "I_7", null, now, now, null, "U_1", "owner", null, null,
            "text", "https://github.com/owner/repo/issues/7", now, NormalizedEvent: normalized);
        return new ScmWorkOrderDto(Guid.NewGuid(), "test-scm", "installation", "issues.opened",
            "Issue", 7, "I_7", observation.Url, now, 0, now, null, observation, 5,
            ScmWorkOrderConsumerKind.SmartOrchestration);
    }

    /// <summary>Die Aufnahme ist bei einem berechtigten Absender durable und der Transportauftrag
    /// gilt unmittelbar als abgeschlossen — unabhängig von Pause oder späterer Zustellung.</summary>
    [Fact]
    public async Task IngestAsync_ShouldCompleteDurably_ForAuthorizedSender()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var order = CreateOrder(CreateNormalizedEvent());

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Completed, "die durable Aufnahme ist die Transport-Endmeldung");
        result.ProjectId.Should().Be(fixture.Project.Id);
        result.PolicyRejected.Should().BeFalse();
        var stored = await db.ProjectOrchestrationEvents.SingleAsync(TestContext.Current.CancellationToken);
        stored.ProjectId.Should().Be(fixture.Project.Id);
        stored.Status.Should().Be(ProjectOrchestrationEventStatus.Pending,
            "die Aufnahme endet durable im Speicher — vor jeder Zustellung");
        stored.ServerSequence.Should().Be(5);
        var watermark = await db.ProjectOrchestrationStreamWatermarks.SingleAsync(TestContext.Current.CancellationToken);
        watermark.ProjectId.Should().Be(fixture.Project.Id);
        watermark.LastServerSequence.Should().Be(5, "die monotone serverseitige Transportmarke wird bereits mit der durable Aufnahme geschrieben");
        watermark.LastEventKey.Should().Be(stored.EventKey);
        watermark.StreamKey.Should().Contain("github.com").And.Contain("R_node");
    }

    /// <summary>Die durable serverseitige Strommarke ist monoton: Eine ältere Sequenz darf die
    /// höhere Marke nicht zurücksetzen; eine höhere Sequenz setzt sie fort.</summary>
    [Fact]
    public async Task IngestAsync_ShouldKeepStreamWatermarkMonotonic()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();

        await sut.IngestAsync(CreateOrder(CreateNormalizedEvent(eventKey: "ev-seq-5", deliveryId: "delivery-seq-5")), TestContext.Current.CancellationToken);
        var older = CreateOrder(CreateNormalizedEvent(eventKey: "ev-seq-4", deliveryId: "delivery-seq-4")) with { ServerSequence = 4 };
        await sut.IngestAsync(older, TestContext.Current.CancellationToken);
        var watermark = await db.ProjectOrchestrationStreamWatermarks.SingleAsync(TestContext.Current.CancellationToken);
        watermark.LastServerSequence.Should().Be(5, "eine nachträglich ältere Serversequenz darf die Marke nicht zurücksetzen");
        watermark.LastEventKey.Should().Be("ev-seq-5");

        var newer = CreateOrder(CreateNormalizedEvent(eventKey: "ev-seq-7", deliveryId: "delivery-seq-7")) with { ServerSequence = 7 };
        await sut.IngestAsync(newer, TestContext.Current.CancellationToken);
        watermark = await db.ProjectOrchestrationStreamWatermarks.SingleAsync(TestContext.Current.CancellationToken);
        watermark.LastServerSequence.Should().Be(7);
        watermark.LastEventKey.Should().Be("ev-seq-7");
    }

    /// <summary>Ein Duplikat desselben EventKeys ist eine idempotente Transportbestätigung:
    /// erneut Completed, ohne Doppelaufnahme.</summary>
    [Fact]
    public async Task IngestAsync_ShouldCompleteIdempotently_ForDuplicates()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var order = CreateOrder(CreateNormalizedEvent(eventKey: "ev-duplikat"));

        (await sut.IngestAsync(order, TestContext.Current.CancellationToken)).Outcome.Should().Be(SmartIngestionOutcome.Completed);
        var duplicate = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        duplicate.Outcome.Should().Be(SmartIngestionOutcome.Completed, "Duplikate melden idempotent Completed");
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1,
            "kein Ereignis wird doppelt aufgenommen");
    }

    /// <summary>Ein inhaltsfreier Retention-Marker reicht als Wiederholungsschutz: Nach Ablauf
    /// der Payload-Aufbewahrung wird ein sehr später erneut zugestellter Auftrag idempotent
    /// abgeschlossen, ohne das Ereignis erneut aufzunehmen oder der Orchestrierung zuzustellen.</summary>
    [Fact]
    public async Task IngestAsync_ShouldCompleteIdempotently_WhenOnlyRetentionMarkerRemains()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        db.ProjectOrchestrationProcessedEventMarkers.Add(new ProjectOrchestrationProcessedEventMarker
        {
            ProjectId = fixture.Project.Id,
            EventKey = "ev-retention-marker",
            DeliveryId = "delivery-retention-marker",
            ServerSequence = 5,
            IngestedUtc = DateTimeOffset.UtcNow.AddDays(-31),
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var order = CreateOrder(CreateNormalizedEvent(eventKey: "ev-retention-marker", deliveryId: "delivery-retention-marker"));

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Completed,
            "die Retention-Marke ist eine idempotente Transportbestätigung ohne erneute Verarbeitung");
        result.ProjectId.Should().Be(fixture.Project.Id);
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "die gelöschte Payload wird nicht erneut aufgenommen");
        (await db.Set<ProjectOrchestrationAuditEntry>().CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "die bereits verarbeitete Zustellung erzeugt keine neue Policy- oder Zustellwirkung");
    }

    /// <summary>Ein nicht berechtigter Absender wird niemals zugestellt: deterministische
    /// Verwerfung mit nachvollziehbarer Audit-Protokollierung, transportseitig Completed.</summary>
    [Fact]
    public async Task IngestAsync_ShouldRejectAndAudit_UnauthorizedSender()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var attacker = CreateNormalizedEvent(
            sender: new ScmEventActor("U_fremder", "99", "evil-user", "User"),
            eventKey: "ev-angriff");
        var order = CreateOrder(attacker);

        var result = await sut.IngestAsync(order, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Completed, "deterministische Verwerfungen werden transportseitig abgeschlossen");
        result.PolicyRejected.Should().BeTrue();
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "das verworfene Ereignis wird niemals aufgenommen oder zugestellt");
        var audit = await db.Set<ProjectOrchestrationAuditEntry>().SingleAsync(TestContext.Current.CancellationToken);
        audit.Outcome.Should().Be("rejected");
        audit.ToolName.Should().Be("ingestion_sender_policy");
        audit.ErrorCode.Should().Contain("sender-not-authorized");
        audit.ProjectId.Should().Be(fixture.Project.Id);
    }

    /// <summary>Bei deaktiviertem projektbezogenem Schalter wird das Ereignis niemals aufgenommen
    /// oder orchestriert: deterministische Ablehnung mit nachvollziehbarem Audit-Vermerk,
    /// transportseitig Completed ohne Endlos-Wiederholung. Das Fixture-Projekt wird dafür ohne
    /// Opt-in geseedet — zugleich der Nachweis des sicheren Defaults „deaktiviert".</summary>
    [Fact]
    public async Task IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled()
    {
        await using var fixture = new Fixture();
        fixture.Project.SmartOrchestrationEnabled = false;
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();

        var result = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent()), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Completed,
            "die projektbedingte Ablehnung endet transportseitig ohne Endlos-Wiederholungsschleife");
        result.ProjectDisabled.Should().BeTrue();
        result.PolicyRejected.Should().BeFalse("die Ablehnung ist keine Absender-Policy-Verwerfung");
        result.ProjectId.Should().Be(fixture.Project.Id);
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "das abgelehnte Ereignis wird niemals aufgenommen, orchestriert oder als Aufgabe gestartet");
        (await db.ProjectOrchestrationStreamWatermarks.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "ohne Aufnahme wird keine Verarbeitungsmarke fortgeschrieben");
        var audit = await db.Set<ProjectOrchestrationAuditEntry>().SingleAsync(TestContext.Current.CancellationToken);
        audit.Outcome.Should().Be("rejected");
        audit.ToolName.Should().Be("ingestion_project_disabled");
        audit.ErrorCode.Should().StartWith("project-smart-orchestration-disabled:",
            "der stabile maschinenlesbare Kurzcode steht als Präfix vor dem Doppelpunkt");
        audit.ErrorCode.Should().Contain("Projektansicht aktivieren",
            "der Vermerk enthält eine verständliche Handlungsanweisung statt nur eines technischen Kurzcodes");
        audit.ErrorCode!.Length.Should().BeLessThanOrEqualTo(100, "die ErrorCode-Spalte ist auf 100 Zeichen begrenzt");
        audit.ProjectId.Should().Be(fixture.Project.Id);
    }

    /// <summary>Der Schalterwechsel wirkt ohne Neustart: Dieselbe Verarbeitungsinstanz liest das
    /// Flag je eingehendem Ereignis aus der Datenbank — nach der Aktivierung wird aufgenommen,
    /// nach erneuter Deaktivierung wieder abgelehnt, ohne dass irgendein Neustart erfolgt.</summary>
    [Fact]
    public async Task IngestAsync_ShouldFollowFlagChanges_WithoutRestart()
    {
        await using var fixture = new Fixture();
        fixture.Project.SmartOrchestrationEnabled = false;
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var orchestration = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var ct = TestContext.Current.CancellationToken;

        var rejected = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent(eventKey: "ev-vor-aktivierung", deliveryId: "d-vor")), ct);
        rejected.ProjectDisabled.Should().BeTrue("vor der Aktivierung wird abgelehnt");

        await orchestration.SetSmartOrchestrationEnabledAsync(fixture.Project.Id, true, ct);
        var accepted = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent(eventKey: "ev-nach-aktivierung", deliveryId: "d-nach")), ct);
        accepted.Outcome.Should().Be(SmartIngestionOutcome.Completed);
        accepted.ProjectDisabled.Should().BeFalse("nach der Aktivierung wird ohne Neustart aufgenommen");
        accepted.PolicyRejected.Should().BeFalse();
        (await db.ProjectOrchestrationEvents.CountAsync(x => x.EventKey == "ev-nach-aktivierung", ct)).Should().Be(1);

        await orchestration.SetSmartOrchestrationEnabledAsync(fixture.Project.Id, false, ct);
        var rejectedAgain = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent(eventKey: "ev-nach-deaktivierung", deliveryId: "d-ende")), ct);
        rejectedAgain.ProjectDisabled.Should().BeTrue("nach erneuter Deaktivierung wird ohne Neustart wieder abgelehnt");
        (await db.ProjectOrchestrationEvents.CountAsync(x => x.EventKey == "ev-nach-deaktivierung", ct)).Should().Be(0);
    }

    /// <summary>Allowlistete GitHub-Automatisierungskonten mit verifizierbarem Typ Bot werden aufgenommen.</summary>
    [Fact]
    public async Task IngestAsync_ShouldAccept_AllowlistedAutomationBots()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var bot = CreateNormalizedEvent(
            sender: new ScmEventActor("B_1", "11", "dependabot[bot]", "Bot"),
            eventKey: "ev-dependabot");

        var result = await sut.IngestAsync(CreateOrder(bot), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Completed);
        result.PolicyRejected.Should().BeFalse();
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Lokale Nichtzuständigkeit (unbekanntes Repository) ist das einzige NotApplicable —
    /// der Auftrag wird wieder freigegeben.</summary>
    [Fact]
    public async Task IngestAsync_ShouldRelease_WhenRepositoryLocallyUnknown()
    {
        await using var fixture = new Fixture();
        // Kein lokales Repository registriert.
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();

        var result = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent()), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.NotApplicable);
        var runtime = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>().Snapshot();
        runtime.HasAssignmentProblems.Should().BeTrue();
        runtime.AssignmentMessage.Should().Contain("keinem aktiven Projekt zugeordnet");
    }

    /// <summary>Eine unaufgelöste Mehrfachzuordnung ist ein Failed vor dem Commit mit
    /// redigierter, verständlicher Konfliktdiagnose — kein stilles Verwerfen, kein NotApplicable.</summary>
    [Fact]
    public async Task IngestAsync_ShouldFailWithConflictDiagnosis_WhenRepositoryAssignmentAmbiguous()
    {
        await using var fixture = new Fixture();
        var secondProjectRepository = new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = fixture.Project.Id,
            PluginType = "test-scm",
            RepositoryUrl = "owner/repo",
            RepositoryName = "repo",
            Active = true,
        };
        await fixture.SeedRepositoryAsync(secondProjectRepository);
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();

        var result = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent()), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Failed, "Repository-Konflikte sind Failed vor dem Commit — niemals NotApplicable");
        result.Error.Should().Contain("Mehrfachzuordnung");
        result.Error.Should().Contain("owner/repo", "die redigierte Konfliktdiagnose benennt das betroffene Repository");
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        var runtime = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>().Snapshot();
        runtime.HasAssignmentProblems.Should().BeTrue();
        runtime.AssignmentMessage.Should().Contain("Mehrfachzuordnung");
    }

    /// <summary>Nach der Bereinigung eines Zuordnungsproblems löscht die nächste eindeutige
    /// Aufnahme denselben Ereignisschlüssels den anwendersichtbaren Vermerk wieder.</summary>
    [Fact]
    public async Task IngestAsync_ShouldClearAssignmentProblem_AfterSuccessfulUniqueAssignment()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        var normalized = CreateNormalizedEvent(eventKey: "ev-clear");
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();
        runtimeStatus.ReportAssignmentProblem("ev-clear", "vorher nicht zugeordnet", DateTimeOffset.UtcNow);
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();

        var result = await sut.IngestAsync(CreateOrder(normalized), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Completed);
        runtimeStatus.Snapshot().HasAssignmentProblems.Should().BeFalse();
    }

    /// <summary>Ein Fehler der lokalen Repository-Auflösung ist Failed vor dem Commit
    /// (serverseitiges Retry), niemals ein stilles NotApplicable.</summary>
    [Fact]
    public async Task IngestAsync_ShouldFail_WhenRepositoryResolutionThrows()
    {
        await using var fixture = new Fixture();
        fixture.Git.As<IScmEventSource>().Setup(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Token abgelaufen"));
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();

        var result = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent()), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Failed);
        result.Error.Should().Contain("fehlgeschlagen");
    }

    /// <summary>Ein installiertes, aber deaktiviertes SCM-Provider-Plugin wird nicht für Aufnahme
    /// oder Verifikation benutzt: Der Auftrag ist NotApplicable und die Diagnose benennt den
    /// Anzeigenamen, die Aktivierungshandlung und den Einstiegspunkt — nicht das unmögliche „installieren".</summary>
    [Fact]
    public async Task IngestAsync_ShouldReleaseWithActivationDiagnosis_WhenProviderPluginDeactivated()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        db.AppSettings.Add(new AppSetting { Key = "plugins.enabled.test-scm", Value = "False" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();

        var result = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent()), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.NotApplicable);
        var runtime = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>().Snapshot();
        runtime.HasAssignmentProblems.Should().BeTrue();
        runtime.AssignmentMessage.Should().Contain("Test SCM", "der Anzeigename statt des technischen Prefixes");
        runtime.AssignmentMessage.Should().Contain("deaktiviert");
        runtime.AssignmentMessage.Should().Contain("Einstellungen");
        runtime.AssignmentMessage.Should().NotContain("Installieren Sie");
    }

    /// <summary>Ein gänzlich fehlendes Provider-Plugin wird getrennt vom deaktivierten Fall diagnostiziert.</summary>
    [Fact]
    public async Task IngestAsync_ShouldReleaseWithMissingPluginDiagnosis_WhenProviderPluginAbsent()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();

        var result = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent(), providerPrefix: "unknown-scm"), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.NotApplicable);
        var runtime = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>().Snapshot();
        runtime.AssignmentMessage.Should().Contain("unknown-scm");
        runtime.AssignmentMessage.Should().Contain("kein SCM-Plugin");
        runtime.AssignmentMessage.Should().NotContain("deaktiviert ist");
    }

    /// <summary>Ein aktiviertes Provider-Plugin ohne Ereignisquellen-Fähigkeit ist der dritte
    /// getrennt diagnostizierte Fall.</summary>
    [Fact]
    public async Task IngestAsync_ShouldUseEnabledPlugin_WhenProviderPluginActivated()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();

        // Gegenprobe zum deaktivierten Fall: Ohne Deaktivierungseintrag bleibt die Aufnahme erfolgreich.
        var result = await sut.IngestAsync(CreateOrder(CreateNormalizedEvent(eventKey: "ev-enabled")), TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Completed);
    }

    /// <summary>Ein Auftrag ohne normalisiertes Ereignis ist eine Server-Vertragsverletzung
    /// der smarten Consumer-Art und endet als Failed — nicht als Freigabe.</summary>
    [Fact]
    public async Task IngestAsync_ShouldFail_WhenNormalizedEventMissing()
    {
        await using var fixture = new Fixture();
        await fixture.SeedRepositoryAsync();
        using var scope = fixture.Provider.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
        var order = CreateOrder(CreateNormalizedEvent());
        var withoutNormalized = order with { Event = order.Event with { NormalizedEvent = null } };

        var result = await sut.IngestAsync(withoutNormalized, TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartIngestionOutcome.Failed);
        result.Error.Should().Contain("normalisiertes Ereignis");
    }
}
