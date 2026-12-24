using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;
using Softwareschmiede.Tests.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Fokussierte Tests der Phasenrückmeldung und der Abbruchfestigkeit des
/// Verarbeitungsmoduswechsels: Die PluginSwitchTermination-Meldung wird ausschließlich nach
/// verbindlich bestandenem Gate und nur im tatsächlichen Pluginwechsel-Pfad emittiert; beim
/// Rückwechsel smart→klassisch darf ein Aufrufer-Abbruch nach dem atomaren Persistieren den Beginn
/// des kontrollierten Abschlusses nicht mehr verhindern.</summary>
public sealed class ScmProcessingModeChangePhaseTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-phase-" + Guid.NewGuid().ToString("N") + ".db");

    /// <summary>Entfernt die SQLite-Testdatenbank.</summary>
    public void Dispose()
    {
        try { if (File.Exists(_databasePath)) File.Delete(_databasePath); }
        catch (IOException) { }
    }

    private SoftwareschmiedeDbContext CreateContext()
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_databasePath}");
        db.Database.Migrate();
        return db;
    }

    private static Mock<IGitHubAppAdminService> PassingAdmin()
    {
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 1, 0, true,
            [
                new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
            ])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(
                    Guid.NewGuid(), "app", 12, true, "app", null, false,
                    [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
            ], [])));
        return admin;
    }

    private sealed class RecordingProgress : IProgress<ScmProcessingModeChangePhase>
    {
        public List<ScmProcessingModeChangePhase> Phases { get; } = [];

        public void Report(ScmProcessingModeChangePhase value)
        {
            lock (Phases)
                Phases.Add(value);
        }
    }

    /// <summary>Bei fehlgeschlagenem Gate im Pluginwechsel-Szenario wird keine einzige
    /// Terminationsphase gemeldet — die UI darf die abbruchbare Probefase niemals vor dem
    /// verbindlichen Gate-Erfolg verlassen. Da die billigen Vorprüfungen hier bestehen, startet
    /// die Probe tatsächlich; ihr Start wird ehrlich als eigene Phase gemeldet.</summary>
    [Fact]
    public async Task ChangeMode_PluginSwitchGateFailure_ReportsNoTerminationPhase()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await settings.SetScmOrchestrationPluginIdAsync(AppSettingService.DefaultOrchestrationPluginId, TestContext.Current.CancellationToken);
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync("devin-acp", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Probe fehlgeschlagen"));
        var sut = new ScmProcessingModeService(
            db,
            settings,
            PassingAdmin().Object,
            certification.Object,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var progress = new RecordingProgress();

        var result = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration, "devin-acp", progress, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeFalse();
        progress.Phases.Should().Equal([ScmProcessingModeChangePhase.CertificationProbeStarted],
            "die tatsächlich gestartete Probe meldet ihren Start, aber vor dem verbindlichen Gate-Erfolg darf keine Terminationsphase gemeldet werden");
    }

    /// <summary>Die klassische Smart-Erstaktivierung (kein Pluginwechsel im aktiven smarten Modus)
    /// meldet selbst bei bestandenem Gate keine Terminationsphase — sie ist allein dem
    /// Pluginwechsel-Pfad vorbehalten.</summary>
    [Fact]
    public async Task ChangeMode_ClassicToSmartWithoutSwitch_ReportsNoTerminationPhase()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sut = new ScmProcessingModeService(
            db,
            settings,
            PassingAdmin().Object,
            certification.Object,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var progress = new RecordingProgress();

        var result = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration,
            AppSettingService.DefaultOrchestrationPluginId, progress, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Reasons));
        progress.Phases.Should().Equal([ScmProcessingModeChangePhase.CertificationProbeStarted],
            "ohne Pluginwechsel im aktiven smarten Modus gibt es keine Terminationsphase — wohl aber den ehrlichen Start der tatsächlich gelaufenen Probe");
    }

    /// <summary>Im echten Pluginwechsel-Pfad (aktiver smarter Modus, andere Plugin-Auswahl) wird
    /// die Terminationsphase genau einmal gemeldet — nach dem bestandenem Gate und vor der
    /// koordinierten Beendigung. Der Wechsel läuft über den echten Manager des Harness.</summary>
    [Fact]
    public async Task ChangeMode_RealPluginSwitch_ReportsTerminationPhaseExactlyOnce()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync("devin-acp", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sut = new ScmProcessingModeService(
            db,
            settings,
            PassingAdmin().Object,
            certification.Object,
            harness.Manager,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());
        var progress = new RecordingProgress();

        var result = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration, "devin-acp", progress, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Reasons));
        progress.Phases.Should().Equal(
            [ScmProcessingModeChangePhase.CertificationProbeStarted, ScmProcessingModeChangePhase.PluginSwitchTermination],
            "die Terminationsphase wird genau einmal nach dem Gate und nur im Pluginwechsel-Pfad gemeldet; ihr geht die ehrliche Probestart-Meldung voraus");
        (await settings.GetScmOrchestrationPluginIdAsync(TestContext.Current.CancellationToken))
            .Should().Be("devin-acp");
    }

    /// <summary>F2-Härtung: Wird das Aufrufertoken genau nach dem atomaren Persistieren von Modus
    /// und Watermark abgebrochen, wird der kontrollierte Abschluss dennoch eingeleitet — der
    /// persistierte klassische Modus bleibt nicht ohne zugehörigen Abschluss zurück.</summary>
    [Fact]
    public async Task ChangeMode_SmartToClassic_CancellationAfterPersist_StillBeginsControlledCompletion()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var turnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (context.Prompt.Contains("ev-abbruchfenster", StringComparison.Ordinal))
                await turnGate.Task;
        };
        await harness.IngestEventAsync("ev-abbruchfenster");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(x => x.Prompt.Contains("ev-abbruchfenster", StringComparison.Ordinal)),
            "Beginn des noch offenen Orchestrierungs-Turns");
        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        // Der Abbruch wird deterministisch exakt im Fenster ausgelöst: Ein SaveChanges-Interceptor
        // auf dem schreibenden Einstellungs-Context cancelt das Token unmittelbar nach dem Commit
        // des Resume-Watermarks — also nach dem atomaren Persistieren und vor dem Beginn des
        // kontrollierten Abschlusses.
        using var cancellation = new CancellationTokenSource();
        using var writeDb = TestDbContextFactory.CreateSqlite(
            $"Data Source={harness.DatabasePath}",
            new CancelAfterWatermarkSaveInterceptor(cancellation, AppSettingService.ScmClassicResumeWatermarkUtcKey));
        var settings = new AppSettingService(writeDb, NullLogger<AppSettingService>.Instance);
        var sut = new ScmProcessingModeService(
            db,
            settings,
            new Mock<IGitHubAppAdminService>().Object,
            new Mock<IOrchestrationPluginCertificationService>().Object,
            harness.Manager,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());

        ScmProcessingModeChangeResult result;
        try
        {
            result = await sut.ChangeModeAsync(ScmProcessingMode.ClassicMonitoring,
                AppSettingService.DefaultOrchestrationPluginId, phaseProgress: null, cancellation.Token);
        }
        finally
        {
            turnGate.TrySetResult();
        }

        cancellation.IsCancellationRequested.Should().BeTrue(
            "der Abbruch muss nachweislich im Fenster nach dem Persistieren ausgelöst worden sein");
        result.Succeeded.Should().BeTrue(
            "der Abbruch nach dem Commit verhindert den Moduswechsel nicht mehr — er ist bereits persistiert");
        result.ControlledCompletionStarted.Should().BeTrue(
            "der kontrollierte Abschluss wird trotz des Abbruchs nach dem Persistieren eingeleitet");
        var transition = await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
            .GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        transition.Should().Be(ProjectOrchestrationTransitionState.Completing,
            "der Abschlusszustand ist persistent sichtbar — kein Halb-Übergang trotz Abbruch");
    }

    /// <summary>Cancelt das übergebene Token nachweislich erst nach dem erfolgreichen Commit
    /// jenes SaveChanges, das den gesuchten Einstellungsschlüssel enthält — also exakt im Fenster
    /// zwischen atomarem Persistieren und dem nächsten Konsistenzschritt des Aufrufers.</summary>
    private sealed class CancelAfterWatermarkSaveInterceptor(
        CancellationTokenSource cancellation,
        string watermarkKey) : SaveChangesInterceptor
    {
        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            CancelWhenWatermarkWritten(eventData);
            return base.SavedChanges(eventData, result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            CancelWhenWatermarkWritten(eventData);
            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }

        private void CancelWhenWatermarkWritten(SaveChangesCompletedEventData eventData)
        {
            var written = eventData.Context?.ChangeTracker
                .Entries<Softwareschmiede.Domain.Entities.AppSetting>()
                .Any(entry => entry.Entity.Key == watermarkKey) == true;
            if (written)
                cancellation.Cancel();
        }
    }
}
