using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der Override-Durchreiche des im selben Speichervorgang editierten
/// Devin-ExecutablePath (F2/Usability-1): Die Probe muss den noch ungespeicherten Zielwert prüfen,
/// eine reine Pfadänderung im wirksamen smarten Devin-Modus erzwingt das Gate, und ein Dienst ohne
/// Override-Fähigkeit führt fail-closed zur Verweigerung statt zur stillen Prüfung des alten Pfads.</summary>
public sealed class ScmProcessingModeDevinExecutableOverrideTests : IDisposable
{
    private const string DevinPluginId = "devin-acp";
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-mode-override-" + Guid.NewGuid().ToString("N") + ".db");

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

    private sealed class OverrideCapableCertification : IOrchestrationPluginCertificationService, IOrchestrationPluginCertificationDevinOverride
    {
        public int ValidateAsyncCallCount;
        public string? LastOverride;
        public int OverrideCallCount;
        public bool Certified = true;

        public IReadOnlyList<OrchestrationPluginOption> GetCertifiedPlugins() => [];

        public Task<OrchestrationPluginCertificationResult> ValidateAsync(string? pluginId, CancellationToken ct = default)
        {
            ValidateAsyncCallCount++;
            return Task.FromResult(new OrchestrationPluginCertificationResult(Certified, Certified ? null : "nicht zertifiziert"));
        }

        public void CancelActiveProbe()
        {
        }

        public Task<OrchestrationPluginCertificationResult> ValidateDevinWithExecutableOverrideAsync(string executablePathOverride, CancellationToken ct = default)
        {
            OverrideCallCount++;
            LastOverride = executablePathOverride;
            return Task.FromResult(new OrchestrationPluginCertificationResult(Certified, Certified ? null : "nicht zertifiziert"));
        }
    }

    private sealed class TestCredentialStore : ICredentialStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public string? GetCredential(string target) => _values.GetValueOrDefault(target);
        public void SetCredential(string target, string value) => _values[target] = value;
        public void DeleteCredential(string target) => _values.Remove(target);
    }

    private static Mock<IGitHubAppAdminService> CreatePassingAdmin()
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
                new GitHubAppAdminConnectionMigrationDiagnostics(Guid.NewGuid(), "app", 12, true, "app", null, false,
                    [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
            ], [])));
        return admin;
    }

    private static ScmProcessingModeService CreateSut(
        SoftwareschmiedeDbContext db,
        IGitHubAppAdminService admin,
        IOrchestrationPluginCertificationService certification,
        ICredentialStore? credentialStore = null,
        ProjectOrchestrationSessionManager? sessionManager = null)
        => new(
            db,
            new AppSettingService(db, NullLogger<AppSettingService>.Instance),
            admin,
            certification,
            sessionManager: sessionManager!,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe(),
            credentialStore);

    /// <summary>Der Override erreicht die Probe: Bei einem nicht-leeren Zielwert ruft der Dienst
    /// die override-fähige Prüfung mit exakt diesem Wert auf — niemals die persistierte Prüfung.</summary>
    [Fact]
    public async Task ValidateSmartActivation_WithOverride_RoutesToOverrideAwareProbe()
    {
        using var db = CreateContext();
        var certification = new OverrideCapableCertification();
        var sut = CreateSut(db, CreatePassingAdmin().Object, certification);

        var result = await sut.ValidateSmartActivationAsync(DevinPluginId, TestContext.Current.CancellationToken, devinExecutablePathOverride: @"C:\devin\devin.exe");

        result.Allowed.Should().BeTrue("fehlgeschlagene Gründe: " + string.Join(" | ", result.Reasons));
        certification.OverrideCallCount.Should().Be(1, "die override-fähige Prüfung muss genau einmal laufen");
        certification.LastOverride.Should().Be(@"C:\devin\devin.exe", "die Probe muss exakt den noch ungespeicherten Zielwert prüfen");
        certification.ValidateAsyncCallCount.Should().Be(0, "die persistierte Prüfung darf bei einem Override niemals herangezogen werden");
    }

    /// <summary>Die leere Zeichenfolge ist ein echter Override (automatische Auflösung) und kein
    /// „kein Override": Sie muss als solche bei der Probe ankommen.</summary>
    [Fact]
    public async Task ValidateSmartActivation_WithEmptyOverride_RoutesEmptyStringToProbe()
    {
        using var db = CreateContext();
        var certification = new OverrideCapableCertification();
        var sut = CreateSut(db, CreatePassingAdmin().Object, certification);

        await sut.ValidateSmartActivationAsync(DevinPluginId, TestContext.Current.CancellationToken, devinExecutablePathOverride: string.Empty);

        certification.OverrideCallCount.Should().Be(1);
        certification.LastOverride.Should().Be(string.Empty,
            "die automatische Auflösung ist ein eigener Zielwert — die persistierte Konfiguration darf nicht wieder einfließen");
    }

    /// <summary>Kann der Zertifizierungsdienst den Override nicht entgegennehmen, wird fail-closed
    /// verweigert statt still gegen den alten persistierten Pfad zu prüfen.</summary>
    [Fact]
    public async Task ValidateSmartActivation_WithOverride_UnsupportedService_FailsClosed()
    {
        using var db = CreateContext();
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        var sut = CreateSut(db, CreatePassingAdmin().Object, certification.Object);

        var result = await sut.ValidateSmartActivationAsync(DevinPluginId, TestContext.Current.CancellationToken, devinExecutablePathOverride: @"C:\devin\devin.exe");

        result.Allowed.Should().BeFalse("ohne Override-Fähigkeit ist jede Prüfung die falsche Installation — fail-closed");
        result.Reasons.Should().ContainSingle(x => x.Contains("noch ungespeicherten Pfad"));
        certification.Verify(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "die stille Prüfung des persistierten Pfads wäre genau der gemeldete Fehler");
    }

    /// <summary>Die Phasenmeldung des Probestarts erfolgt erst unmittelbar vor der Probe —
    /// bei einer bereits durch die billigen Vorprüfungen feststehenden Verweigerung wird sie
    /// niemals gemeldet.</summary>
    [Fact]
    public async Task ValidateSmartActivation_ReportsProbeStartOnlyWhenProbeActuallyStarts()
    {
        using var db = CreateContext();
        var certification = new OverrideCapableCertification();
        var sut = CreateSut(db, CreatePassingAdmin().Object, certification);
        var phases = new List<ScmProcessingModeChangePhase>();
        var progress = new SynchronousProgress(phases.Add);

        await sut.ValidateSmartActivationAsync(DevinPluginId, TestContext.Current.CancellationToken, probePhaseProgress: progress);

        phases.Should().Contain(ScmProcessingModeChangePhase.CertificationProbeStarted,
            "bei durchlaufender Probe muss der tatsächliche Probestart gemeldet werden");

        // Frühe Verweigerung: unvollständige GitHub-App — die Probe startet gar nicht.
        var failingAdmin = new Mock<IGitHubAppAdminService>();
        failingAdmin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 0, 1, false, [])));
        failingAdmin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(Guid.NewGuid(), "app", 12, true, "app", null, true,
                    [new GitHubAppAdminMigrationEventTypeState("issues", false, false, false, false, ["Berechtigung issues"])]),
            ], [])));
        var phasesDenied = new List<ScmProcessingModeChangePhase>();
        var deniedSut = CreateSut(db, failingAdmin.Object, certification);
        var deniedResult = await deniedSut.ValidateSmartActivationAsync(DevinPluginId, TestContext.Current.CancellationToken, probePhaseProgress: new SynchronousProgress(phasesDenied.Add));

        deniedResult.Allowed.Should().BeFalse();
        phasesDenied.Should().BeEmpty(
            "bei früher Verweigerung wird die Probe aus Zeitersparnis nicht gestartet — kein Probestart darf gemeldet werden");
    }

    /// <summary>Reine Pfadänderung im wirksamen smarten Devin-Modus: Modus und Plugin bleiben
    /// unverändert, dennoch muss das Gate erneut laufen, weil die künftig wirksame Installation
    /// nicht die zuletzt geprüfte ist.</summary>
    [Fact]
    public async Task ChangeMode_SameModeSamePlugin_ChangedDevinPath_RequiresGate()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await settings.SetScmOrchestrationPluginIdAsync(DevinPluginId, TestContext.Current.CancellationToken);
        var credentials = new TestCredentialStore();
        credentials.SetCredential("Softwareschmiede.Devin.ExecutablePath", @"C:\alt\devin.exe");
        var certification = new OverrideCapableCertification();
        var services = new ServiceCollection();
        services.AddDbContext<SoftwareschmiedeDbContext>(options => options.UseSqlite("Data Source=" + _databasePath));
        services.AddScoped<AppSettingService>();
        using var provider = services.BuildServiceProvider();
        var sessionRoot = Path.Combine(Path.GetTempPath(), "sws-mode-override-manager-" + Guid.NewGuid().ToString("N"));
        await using var manager = new ProjectOrchestrationSessionManager(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Mock.Of<IOrchestrationMcpServer>(),
            Mock.Of<IOrchestrationAgentBackendFactory>(),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            sessionRoot);
        var sut = CreateSut(db, CreatePassingAdmin().Object, certification, credentials, manager);

        var result = await sut.ChangeModeAsync(
            ScmProcessingMode.SmartOrchestration,
            DevinPluginId,
            ct: TestContext.Current.CancellationToken,
            devinExecutablePathOverride: @"C:\neu\devin.exe");

        certification.OverrideCallCount.Should().Be(1,
            "die reine Pfadänderung muss das Gate mit dem neuen Zielpfad erzwingen");
        certification.LastOverride.Should().Be(@"C:\neu\devin.exe");
        result.Succeeded.Should().BeTrue("fehlgeschlagene Gründe: " + string.Join(" | ", result.Reasons));
        credentials.GetCredential("Softwareschmiede.Devin.ExecutablePath").Should().Be(@"C:\neu\devin.exe",
            "die neue Startkonfiguration muss vor dem Wiederanstoß wirksam persistiert sein");
    }

    /// <summary>Ist der persistierte Pfad wegen eines fehlenden CredentialStore nicht lesbar,
    /// wird er niemals still als leer angenommen: Die fail-closed als Änderung behandelte
    /// Konstellation kann den Zielpfad aber ohne Store ohnehin niemals atomar persistieren —
    /// die Verweigerung erfolgt daher bereits vor dem kostspieligen Probestart statt erst nach
    /// der bis zu dreiminütigen Probe am unvermeidlichen Persistierungsfehlschlag.</summary>
    [Fact]
    public async Task ChangeMode_SameModeSamePlugin_UnreadablePersistedDevinPath_RefusesBeforeProbeFailClosed()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await settings.SetScmOrchestrationPluginIdAsync(DevinPluginId, TestContext.Current.CancellationToken);
        var certification = new OverrideCapableCertification { Certified = false };
        var sut = CreateSut(db, CreatePassingAdmin().Object, certification, credentialStore: null);

        var result = await sut.ChangeModeAsync(
            ScmProcessingMode.SmartOrchestration,
            DevinPluginId,
            ct: TestContext.Current.CancellationToken,
            devinExecutablePathOverride: string.Empty);

        certification.OverrideCallCount.Should().Be(0,
            "die unausweichlich scheiternde Persistierung wird bereits vor dem Probestart verweigert — die teure Probe läuft nicht umsonst");
        certification.ValidateAsyncCallCount.Should().Be(0);
        result.Succeeded.Should().BeFalse();
        result.Reasons.Should().ContainSingle(x => x.Contains("Zugangsdatenspeicher"),
            "der Verweigerungsgrund benennt verständlich die fehlende Persistenzmöglichkeit");
    }

    /// <summary>Unveränderter Pfad im wirksamen smarten Devin-Modus: Formularwert und persistierter
    /// Stand sind identisch — keine Pfadänderung, kein Gate, keine Probe.</summary>
    [Fact]
    public async Task ChangeMode_SameModeSamePlugin_UnchangedDevinPath_SkipsGate()
    {
        using var db = CreateContext();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        await settings.SetScmOrchestrationPluginIdAsync(DevinPluginId, TestContext.Current.CancellationToken);
        var credentials = new TestCredentialStore();
        credentials.SetCredential("Softwareschmiede.Devin.ExecutablePath", @"C:\alt\devin.exe");
        var certification = new OverrideCapableCertification();
        var sut = CreateSut(db, CreatePassingAdmin().Object, certification, credentials);

        var result = await sut.ChangeModeAsync(
            ScmProcessingMode.SmartOrchestration,
            DevinPluginId,
            ct: TestContext.Current.CancellationToken,
            devinExecutablePathOverride: @"C:\alt\devin.exe");

        result.Succeeded.Should().BeTrue("fehlgeschlagene Gründe: " + string.Join(" | ", result.Reasons));
        certification.OverrideCallCount.Should().Be(0, "ohne Änderung des wirksamen Pfads läuft keine Probe");
        certification.ValidateAsyncCallCount.Should().Be(0);
    }

    /// <summary>Synchrone Progress-Testimplementierung: Die Phasenmeldungen des Fachdienstes
    /// erfolgen synchron im Übergangspfad; die Testaufzeichnung muss dieselbe Reihenfolge treffen.</summary>
    private sealed class SynchronousProgress(Action<ScmProcessingModeChangePhase> onReport) : IProgress<ScmProcessingModeChangePhase>
    {
        public void Report(ScmProcessingModeChangePhase value) => onReport(value);
    }
}
