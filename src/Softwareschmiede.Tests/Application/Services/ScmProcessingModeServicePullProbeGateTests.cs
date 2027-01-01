using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der End-to-End-Abholfähigkeitsprobe im Aktivierungsgate (AK1 des Projekt-
/// Schritts „Zuverlässiger Abruf und ehrliche Aktivierung"): erfolgreiche Probe, permanente
/// Ablehnung (#586-Originalbefund), transiente Nichterreichbarkeit, fehlende Konfiguration
/// und das Überspringen der Probe bei bereits verweigernden Vorprüfungen.</summary>
public sealed class ScmProcessingModeServicePullProbeGateTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-mode-probe-" + Guid.NewGuid().ToString("N") + ".db");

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

    private static GitHubAppAdminConnectionsStatus CompleteStatus()
        => new(1, 1, 0, true,
        [
            new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
        ]);

    private static GitHubAppAdminMigrationDiagnostics SuccessfulMigration()
        => new(
        [
            new GitHubAppAdminConnectionMigrationDiagnostics(
                Guid.NewGuid(), "app", 12, true, "app", null, false,
                [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
        ], []);

    private static Mock<IGitHubAppAdminService> PassingAdmin()
    {
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(CompleteStatus()));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        return admin;
    }

    private static Mock<IOrchestrationPluginCertificationService> PassingCertification()
    {
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        return certification;
    }

    private static ScmProcessingModeService CreateSut(
        SoftwareschmiedeDbContext db,
        IGitHubAppAdminService admin,
        IOrchestrationPluginCertificationService certification,
        ISmartOrchestrationPullProbe pullProbe)
        => new(
            db,
            new AppSettingService(db, NullLogger<AppSettingService>.Instance),
            admin,
            certification,
            sessionManager: null!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(),
            pullProbe);

    /// <summary>AK1 — Happy Path: Bei erfolgreicher Probe und passierenden übrigen Prüfungen
    /// erzeugt die Abholfähigkeitsprobe keinen Verweigerungsgrund.</summary>
    [Fact]
    public async Task ValidateSmartActivation_SuccessfulPullProbe_AddsNoReason()
    {
        using var db = CreateContext();
        var admin = PassingAdmin();
        var certification = PassingCertification();
        var pullProbe = new FakeSmartOrchestrationPullProbe();
        var sut = CreateSut(db, admin.Object, certification.Object, pullProbe);

        var result = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        result.Allowed.Should().BeTrue(string.Join(" | ", result.Reasons));
        pullProbe.CallCount.Should().Be(1, "die Abholfähigkeitsprobe ist fester Bestandteil der Zertifizierung");
    }

    /// <summary>AK1 — Der #586-Originalbefund bei der Aktivierung: Der Server lehnt den
    /// Probe-Abruf dauerhaft ab (Consumer-Art-Konflikt des Tokens). Die Aktivierung wird
    /// verweigert — niemals „erfolgreich aktiviert" bei funktional totem Pull — mit konkreter
    /// Ursache und Handlungsanleitung; die teure Pluginprobe wird übersprungen.</summary>
    [Fact]
    public async Task ValidateSmartActivation_PermanentPullProbeFailure_DeniesWithCauseAndGuidance()
    {
        using var db = CreateContext();
        var admin = PassingAdmin();
        var certification = PassingCertification();
        var pullProbe = new FakeSmartOrchestrationPullProbe
        {
            Result = new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.PermanentFailure,
                "Der Status-Server hat die SCM-Arbeitsauftrags-Anfrage als ungültig abgelehnt. consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens."),
        };
        var sut = CreateSut(db, admin.Object, certification.Object, pullProbe);

        var result = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse("eine dauerhaft abgelehnte Abholfähigkeit darf niemals aktiviert werden");
        result.Reasons.Should().ContainSingle(x => x.Contains("dauerhaft abgelehnt", StringComparison.Ordinal)
            && x.Contains("consumerKind", StringComparison.Ordinal)
            && x.Contains("Handlungsempfehlung", StringComparison.Ordinal)
            && x.Contains("Smarte Orchestrierung", StringComparison.Ordinal),
            "der Grund benennt die konkrete Ursache samt Handlungsanleitung");
        certification.Verify(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "die teure Pluginprobe wird übersprungen, wenn die Verweigerung bereits feststeht");
    }

    /// <summary>AK1 — Der Server ist bei der Aktivierung nicht erreichbar: Die Probe ist nicht
    /// schlüssig, die Aktivierung wird mit von der permanenten Ablehnung unterscheidbarem,
    /// ehrlichem Grund verweigert (kein „Aktivieren auf Verdacht").</summary>
    [Fact]
    public async Task ValidateSmartActivation_TransientPullProbeFailure_DeniesWithDistinctReason()
    {
        using var db = CreateContext();
        var admin = PassingAdmin();
        var certification = PassingCertification();
        var pullProbe = new FakeSmartOrchestrationPullProbe
        {
            Result = new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.TransientFailure, "netzwerk"),
        };
        var sut = CreateSut(db, admin.Object, certification.Object, pullProbe);

        var result = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        result.Reasons.Should().ContainSingle(x => x.Contains("nicht nachgewiesen werden", StringComparison.Ordinal)
            && x.Contains("später erneut", StringComparison.Ordinal),
            "die transiente Variante ist von der permanenten Ablehnung unterscheidbar");
        result.Reasons.Should().NotContain(x => x.Contains("dauerhaft abgelehnt", StringComparison.Ordinal));
    }

    /// <summary>AK1 — Eine nicht vollständig konfigurierte Verbindung verweigert die Aktivierung
    /// mit konfigurativem Grund statt die Abholfähigkeit still anzunehmen.</summary>
    [Fact]
    public async Task ValidateSmartActivation_NotConfiguredPullProbe_DeniesWithConfigurationReason()
    {
        using var db = CreateContext();
        var admin = PassingAdmin();
        var certification = PassingCertification();
        var pullProbe = new FakeSmartOrchestrationPullProbe
        {
            Result = new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.NotConfigured, "Es ist kein Token für die smarte Orchestrierung hinterlegt."),
        };
        var sut = CreateSut(db, admin.Object, certification.Object, pullProbe);

        var result = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        result.Reasons.Should().ContainSingle(x => x.Contains("nicht vollständig konfiguriert", StringComparison.Ordinal)
            && x.Contains("kein Token für die smarte Orchestrierung", StringComparison.Ordinal)
            && x.Contains("Remote-Übersicht", StringComparison.Ordinal),
            "die Verweigerung beschreibt im Zwei-Token-Modell die fehlende Smart-Token-Hinterlegung samt Einrichtungspfad; der Schlusssatz verwirrt nicht mit irrelevanten Teilvoraussetzungen");
        result.Reasons.Should().NotContain(x => x.Contains("Haupt-Relay-Token", StringComparison.Ordinal),
            "der Schlusssatz benennt keine hier nicht fehlenden Voraussetzungen (M5)");
    }

    /// <summary>AK1 — Die Probe läuft nicht, wenn die billigen Vorprüfungen bereits verweigern:
    /// kein nutzloser Netzaufruf bei ohnehin verweigerter Aktivierung.</summary>
    [Fact]
    public async Task ValidateSmartActivation_PullProbeSkipped_WhenCheapChecksAlreadyDeny()
    {
        using var db = CreateContext();
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 0, 1, false, [])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(SuccessfulMigration()));
        var certification = PassingCertification();
        var pullProbe = new FakeSmartOrchestrationPullProbe();
        var sut = CreateSut(db, admin.Object, certification.Object, pullProbe);

        var result = await sut.ValidateSmartActivationAsync(AppSettingService.DefaultOrchestrationPluginId, ct: TestContext.Current.CancellationToken);

        result.Allowed.Should().BeFalse();
        pullProbe.CallCount.Should().Be(0, "bei bereits verweigernden Vorprüfungen startet die Probe nicht");
    }
}
