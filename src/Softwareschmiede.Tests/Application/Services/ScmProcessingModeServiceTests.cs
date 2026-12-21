using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;
using Softwareschmiede.Tests.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des fail-closed Aktivierungs-Gatings des globalen Verarbeitungsmodus.</summary>
public sealed class ScmProcessingModeServiceTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-mode-" + Guid.NewGuid().ToString("N") + ".db");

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

    private static ScmProcessingModeService CreateSut(
        SoftwareschmiedeDbContext db,
        IGitHubAppAdminService admin,
        IOrchestrationPluginCertificationService certification,
        ISmartOrchestrationPullProbe? pullProbe = null)
        => new(
            db,
            new AppSettingService(db, NullLogger<AppSettingService>.Instance),
            admin,
            certification,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), pullProbe ?? new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());

    private static GitHubAppAdminConnectionsStatus CompleteStatus()
        => new(1, 1, 0, true,
        [
            new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
        ]);

    private static GitHubAppAdminMigrationDiagnostics SuccessfulMigration(bool canDeliver = true, string[]? missing = null)
        => new(
        [
            new GitHubAppAdminConnectionMigrationDiagnostics(
                Guid.NewGuid(), "app", 12, true, "app", null, false,
                [new GitHubAppAdminMigrationEventTypeState("issues", canDeliver, true, true, canDeliver, missing ?? [])]),
        ], []);

    /// <summary>Die SQLite-Migration erzeugt die neue Watermark-Tabelle und Projektspalte und
    /// versieht Bestandsinstallationen explizit mit dem klassischen Modus.</summary>
    [Fact]
    public async Task Migration_ShouldCreateProcessingModeSchema_AndClassicDefaultSetting()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);

        (await settings.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring,
                "die Migration schreibt den produktiven Modus explizit, damit kein interner Altschalter später führend wird");
        (await db.ProjectOrchestrationStreamWatermarks.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        var project = new Project { Id = Guid.NewGuid(), Name = "Migration", CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        project.OrchestrationTransitionState.Should().Be(ProjectOrchestrationTransitionState.None);
    }

    /// <summary>Das Gating sammelt alle billigen Verweigerungsgründe statt nach dem ersten
    /// abzubrechen: unvollständige App, fehlende Migration und Repository-Konflikt erscheinen
    /// gemeinsam in der verständlichen Rückmeldung. Steht die Verweigerung durch diese billigen
    /// Vorprüfungen bereits fest, wird die teure Plugin-Kompatibilitätsprobe fail-closed
    /// übersprungen — die Anwenderin wartet nicht minutenlang auf ein ohnehin verweigertes
    /// Ergebnis; der Probe-Grund erscheint in dieser Konstellation bewusst nicht.</summary>
    [Fact]
    public async Task ValidateSmartActivation_CollectsAllRefusalReasons()
    {
        using var db = CreateContext();
        var project = new Project { Id = Guid.NewGuid(), Name = "p", CreatedAt = DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        db.GitRepositories.Add(new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            PluginType = "github",
            RepositoryUrl = "owner/repo",
            RepositoryName = "repo",
            Active = true,
            UniquenessConflict = true,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 0, 1, false, [])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(Guid.NewGuid(), "app", 12, true, "app", null, true,
                    [new GitHubAppAdminMigrationEventTypeState("issues", false, false, false, false, ["Berechtigung issues", "Webhook issues"])]),
            ], [])));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Plugin nicht zertifiziert"));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync("unknown", TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        result.Reasons.Should().HaveCountGreaterThanOrEqualTo(3, "alle zutreffenden billigen Gründe müssen gleichzeitig angezeigt werden");
        result.Reasons.Should().Contain(x => x.Contains("nicht vollständig eingerichtet"));
        result.Reasons.Should().Contain(x => x.Contains("noch nicht für alle erweiterten Ereignisse migriert"));
        result.Reasons.Should().Contain(x => x.Contains("Repository-Mehrfachzuordnungen"));
        result.Reasons.Should().NotContain("Plugin nicht zertifiziert",
            "die teure Probe wird bei bereits feststehender Verweigerung fail-closed übersprungen");
        certification.Verify(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "die teure Plugin-Kompatibilitätsprobe darf nicht starten, solange billige Gate-Vorprüfungen die Aktivierung bereits verweigern");
    }

    /// <summary>Erst wenn sämtliche billigen Vorprüfungen passieren, wird die teure Probe
    /// ausgeführt; ihr Verweigerungsgrund erscheint dann als eigener Gate-Grund.</summary>
    [Fact]
    public async Task ValidateSmartActivation_RunsProbeOnlyAfterCheapChecksPass()
    {
        using var db = CreateContext();
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Plugin nicht zertifiziert"));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync("unknown", TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        result.Reasons.Should().Contain("Plugin nicht zertifiziert",
            "bei passierenden billigen Vorprüfungen läuft die Probe und ihr Grund wird gemeldet");
        certification.Verify(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>Das gate-eigene Zusatz-Abbruchtoken wirkt bereits während der billigen
    /// Gate-Vorprüfungen — nicht erst im Probelauf: Alle Gate-Prüfschritte (Status, Migration,
    /// Zertifizierung) erhalten ein Token, das live mit dem gate-eigenen Token verknüpft ist.
    /// Die Prüfung erfolgt jeweils im laufenden Schritt selbst (das verknüpfte Token wird nach
    /// der Gate-Phase entsorgt und kann daher nicht nachträglich befragt werden).</summary>
    [Fact]
    public async Task ChangeMode_GateCancellationToken_IsObservedDuringCheapGateChecksAndProbe()
    {
        // Szene A — billige Vorprüfungen: Der Abbruch wird mitten in der Statusprüfung ausgelöst;
        // beide billigen Schritte müssen ihn über ihr jeweils übergebenes Token unmittelbar sehen.
        var dbCheap = CreateContext();
        var statusTokenObserved = false;
        var migrationTokenObserved = false;
        using var gateCancellationCheap = new CancellationTokenSource();
        var adminCheap = new Mock<IGitHubAppAdminService>();
        adminCheap.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>()))
            .Callback<CancellationToken>(ct =>
            {
                gateCancellationCheap.Cancel();
                statusTokenObserved = ct.IsCancellationRequested;
            })
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        adminCheap.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>()))
            .Callback<CancellationToken>(ct => migrationTokenObserved = ct.IsCancellationRequested)
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certificationCheap = new Mock<IOrchestrationPluginCertificationService>();
        var sutCheap = CreateSut(dbCheap, adminCheap.Object, certificationCheap.Object);

        await FluentActions.Awaiting(() => sutCheap.ChangeModeAsync(ScmProcessingMode.SmartOrchestration,
                AppSettingService.DefaultOrchestrationPluginId, ct: CancellationToken.None,
                gateCancellationToken: gateCancellationCheap.Token))
            .Should().ThrowAsync<OperationCanceledException>(
                "der während der billigen Vorprüfungen ausgelöste Abbruch durchbricht die Gate-Phase");

        statusTokenObserved.Should().BeTrue(
            "die billige Status-Vorprüfung erhält ein mit dem gate-eigenen Token verknüpftes Abbruchtoken");
        migrationTokenObserved.Should().BeTrue(
            "die billige Migrations-Vorprüfung erhält ein mit dem gate-eigenen Token verknüpftes Abbruchtoken");
        certificationCheap.Verify(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "der während der Vorprüfungen ausgelöste Abbruch erreicht die teure Probe gar nicht erst");
        dbCheap.Dispose();

        // Szene B — Probelauf: Der Abbruch wird mitten in der Probe ausgelöst und muss über das
        // der Probe übergebene Token unmittelbar wirken.
        using var dbProbe = CreateContext();
        var probeTokenObserved = false;
        using var gateCancellationProbe = new CancellationTokenSource();
        var adminProbe = new Mock<IGitHubAppAdminService>();
        adminProbe.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        adminProbe.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certificationProbe = new Mock<IOrchestrationPluginCertificationService>();
        certificationProbe.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string?, CancellationToken>((_, ct) =>
            {
                gateCancellationProbe.Cancel();
                probeTokenObserved = ct.IsCancellationRequested;
            })
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sutProbe = CreateSut(dbProbe, adminProbe.Object, certificationProbe.Object);

        await FluentActions.Awaiting(() => sutProbe.ChangeModeAsync(ScmProcessingMode.SmartOrchestration,
                AppSettingService.DefaultOrchestrationPluginId, ct: CancellationToken.None,
                gateCancellationToken: gateCancellationProbe.Token))
            .Should().ThrowAsync<OperationCanceledException>(
                "der während der Probe ausgelöste Abbruch durchbricht die Gate-Phase auch dann, wenn die Probe selbst erfolgreich zurückkehrt");

        probeTokenObserved.Should().BeTrue(
            "die teure Probe erhält ein mit dem gate-eigenen Token verknüpftes Abbruchtoken");
    }

    /// <summary>Ein während der Probe ausgelöster Abbruch bleibt auch dann wirksam, wenn die
    /// Probe selbst erfolgreich zurückkehrt ohne das Abbruchtoken kooperativ zu beobachten:
    /// Der Fachdienst prüft das Token defense-in-depth unmittelbar am Ende der Gate-Phase und
    /// darf nicht in den Schreibpfad übergehen.</summary>
    [Fact]
    public async Task ChangeMode_GateCancellationBeforeGateSuccess_AbortsEvenWhenProbeReturnsSuccessfully()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        using var gateCancellation = new CancellationTokenSource();
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                // Der Abbruchklick liegt noch vor dem verbindlichen Gate-Erfolg — die Probe
                // kehrt hier bewusst erfolgreich zurück, ohne das Token selbst zu beobachten.
                gateCancellation.Cancel();
                return new OrchestrationPluginCertificationResult(true, null);
            });
        var sut = CreateSut(db, admin.Object, certification.Object);

        await FluentActions.Awaiting(() => sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration,
                AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken,
                gateCancellationToken: gateCancellation.Token))
            .Should().ThrowAsync<OperationCanceledException>(
                "ein vor dem Gate-Erfolg angeforderter Abbruch darf nicht in den atomaren Schreibpfad übergehen");

        (await settings.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring,
                "der abgebrochene Aktivierungsversuch verändert den wirksamen Modus nicht");
    }

    /// <summary>Plugin-/Zertifizierungsfehler werden an der Gate-Grenze zentral redigiert, bevor sie in UI- oder Reporttexte gelangen.</summary>
    [Fact]
    public async Task ValidateSmartActivation_RedactsSecretMaterialInCertificationRefusalReason()
    {
        using var db = CreateContext();
        const string bearer = "gate-bearer-token-12345678901234567890";
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Zertifizierung fehlgeschlagen: Bearer " + bearer + " password=gate-password-secret"));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync("unknown", TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        result.Reasons.Should().NotBeEmpty();
        result.Reasons.Should().NotContain(x => x.Contains(bearer, StringComparison.Ordinal));
        result.Reasons.Should().NotContain(x => x.Contains("gate-password-secret", StringComparison.Ordinal));
        result.Reasons.Should().Contain(x => x.Contains("[redacted-secret]", StringComparison.Ordinal));
    }

    /// <summary>Ein lediglich noch nicht beobachtetes CanDeliver ist kein Verweigerungsgrund,
    /// wenn Berechtigung und Webhook vollständig registriert sind. Erst dann ist das Gating bei
    /// vollständiger App, sauberer Migration, konfliktfreien Repositories und zertifizierter CLI erfolgreich.</summary>
    [Fact]
    public async Task ValidateSmartActivation_AllowsUnobservedDelivery_WhenNoRequirementsMissing()
    {
        using var db = CreateContext();
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration(canDeliver: false)));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        result.Allowed.Should().BeTrue(string.Join(" | ", result.Reasons));
        result.Reasons.Should().BeEmpty();
    }

    /// <summary>Die strukturierte Prüfpunkt-ID einer fehlgeschlagenen Plugin-Zertifizierung wird
    /// geheimnisfrei als eigenes Diagnosefeld durch Gate und Moduswechsel-Ergebnis transportiert,
    /// ohne in die primären Anwendergründe gemischt zu werden; nicht-zertifizierungsbedingte
    /// Gate-Gründe führen keine Diagnose.</summary>
    [Fact]
    public async Task ChangeMode_CertificationFailure_CarriesCheckIdAsSeparateDiagnostics()
    {
        using var db = CreateContext();
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(false, "Verständlicher Zertifizierungsgrund", CheckId: "mcp-contract-toolset-conformant"));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var gate = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        gate.Allowed.Should().BeFalse();
        gate.CertificationCheckId.Should().Be("mcp-contract-toolset-conformant");
        gate.Reasons.Should().NotContain(x => x.Contains("mcp-contract-toolset-conformant", StringComparison.Ordinal),
            "die technische Prüfpunkt-ID wird nicht in die primären Anwendergründe gemischt");

        var change = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration,
            AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        change.Succeeded.Should().BeFalse();
        change.CertificationCheckId.Should().Be("mcp-contract-toolset-conformant");
        change.Reasons.Should().NotContain(x => x.Contains("mcp-contract-toolset-conformant", StringComparison.Ordinal));

        // Ohne Zertifizierungsbezug (hier: Zertifizierung erfolgreich, aber Server unerreichbar)
        // bleibt die Diagnose leer.
        var failingAdmin = new Mock<IGitHubAppAdminService>();
        failingAdmin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Error(GitHubAppAdminErrorKind.ServerUnavailable, "Status-Server nicht erreichbar"));
        failingAdmin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Error(GitHubAppAdminErrorKind.ServerUnavailable, "Diagnose nicht erreichbar"));
        var okCertification = new Mock<IOrchestrationPluginCertificationService>();
        okCertification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sutWithoutCertificationFailure = CreateSut(db, failingAdmin.Object, okCertification.Object);

        var gateWithoutCertificationFailure = await sutWithoutCertificationFailure.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        gateWithoutCertificationFailure.Allowed.Should().BeFalse();
        gateWithoutCertificationFailure.CertificationCheckId.Should().BeNull("bei anderen Gate-Gründen bleibt die Diagnose leer");
    }

    /// <summary>Der Happy Path der smarten Aktivierung persistiert Modus und zertifizierte
    /// Plugin-ID erst nach dem vollständig erfolgreichen Gating.</summary>
    [Fact]
    public async Task ChangeMode_ClassicToSmart_PersistsModeAndPlugin_AfterSuccessfulGate()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(AppSettingService.DefaultOrchestrationPluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sut = CreateSut(db, admin.Object, certification.Object);

        var result = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration,
            AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Reasons));
        result.PreviousMode.Should().Be(ScmProcessingMode.ClassicMonitoring);
        result.EffectiveMode.Should().Be(ScmProcessingMode.SmartOrchestration);
        result.ControlledCompletionStarted.Should().BeFalse();
        (await settings.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.SmartOrchestration);
        (await settings.GetScmOrchestrationPluginIdAsync(TestContext.Current.CancellationToken))
            .Should().Be(AppSettingService.DefaultOrchestrationPluginId);
        (await settings.GetScmClassicResumeWatermarkUtcAsync(TestContext.Current.CancellationToken))
            .Should().BeNull("der Resume-Watermark entsteht ausschließlich beim Rückwechsel in die klassische Überwachung");
    }

    /// <summary>Der Rückwechsel smart→klassisch persistiert Modus und Resume-Watermark gemeinsam
    /// und leitet erst danach den kontrollierten Orchestrierungsabschluss ein. Der Watermark liegt
    /// am Übergangszeitpunkt, damit klassische Quellen nicht in die Vollhistorie zurückfallen.</summary>
    [Fact]
    public async Task ChangeMode_SmartToClassic_PersistsResumeWatermarkAndStartsControlledCompletion()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var turnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (context.Prompt.Contains("ev-moduswechsel", StringComparison.Ordinal))
                await turnGate.Task;
        };
        await harness.IngestEventAsync("ev-moduswechsel");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(x => x.Prompt.Contains("ev-moduswechsel", StringComparison.Ordinal)),
            "Beginn des noch offenen Orchestrierungs-Turns");
        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        var admin = new Mock<IGitHubAppAdminService>();
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        var sut = new ScmProcessingModeService(
            db,
            settings,
            admin.Object,
            certification.Object,
            harness.Manager,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());

        var beforeUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var result = await sut.ChangeModeAsync(ScmProcessingMode.ClassicMonitoring,
            AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);
        var afterUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Reasons));
        result.PreviousMode.Should().Be(ScmProcessingMode.SmartOrchestration);
        result.EffectiveMode.Should().Be(ScmProcessingMode.ClassicMonitoring);
        result.ControlledCompletionStarted.Should().BeTrue();
        (await settings.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring);
        var watermarkUtcMs = await settings.GetScmClassicResumeWatermarkUtcAsync(TestContext.Current.CancellationToken);
        watermarkUtcMs.Should().NotBeNull("klassische timestamp-/pull-basierte Quellen benötigen die explizite Untergrenze");
        watermarkUtcMs!.Value.Should().BeInRange(beforeUtcMs, afterUtcMs);
        var transition = await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
            .GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        turnGate.TrySetResult();
        transition.Should().Be(ProjectOrchestrationTransitionState.Completing,
            "der kontrollierte Abschluss wird persistent sichtbar eingeleitet, solange noch zugestellte Verarbeitung offen ist");
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var verifyScope = harness.Provider.CreateScope();
                return await verifyScope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                    .GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken) == ProjectOrchestrationTransitionState.None;
            },
            "kontrolliertes Ende nach dem Ende des offenen Turns");
    }
}
