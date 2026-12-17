using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Tests der Devin-Zertifizierungsinfrastruktur: fail-closed Verhalten der Aktivierungsprobe,
/// In-flight-Deduplizierung und Cache der Probe sowie die Katalog-/Validate-Anbindung des
/// Zertifizierungsdienstes. Der reale CLI-/Modelllauf ist bewusst opt-in und gehört zur OS-interface-Lane.</summary>
public sealed class DevinOrchestrationCertificationTests
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    /// <summary>Ohne auffindbare native devin.exe endet die Aktivierungsprobe sofort fail-closed am Prüfpunkt native-executable — ohne jeden Prozessstart.</summary>
    [Fact]
    public async Task ActivationCertifier_FailsClosed_WhenNativeExecutableMissing()
    {
        var missing = Path.Combine(Path.GetTempPath(), "sws-cert-test-" + Guid.NewGuid().ToString("N"), "devin.exe");
        var certifier = new DevinOrchestrationCertifier(new DevinOrchestrationCertificationOptions
        {
            ExecutablePath = missing,
        });

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.PluginId.Should().Be("devin-acp");
        report.FailedChecks.Should().ContainSingle(check => check.Id == "native-executable");
        report.Checks.Should().NotContain(check => check.Id == "credential-source-present",
            "ohne native Executable darf die Probe gar nicht erst in spätere Schritte laufen");
    }

    /// <summary>Ohne lesbare reale Credential-Quelle endet die Probe fail-closed am Prüfpunkt credential-source-present; der Probe-Root wird aufgeräumt.</summary>
    [Fact]
    public async Task ActivationCertifier_FailsClosedAndCleansUp_WhenCredentialSourceMissing()
    {
        var root = Path.Combine(Path.GetTempPath(), "sws-devin-cert-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // IsNativeDevin prüft Dateiname und MZ-Header; die Credential-Prüfung scheitert vor jedem Prozessstart.
            var fakeExe = Path.Combine(root, "devin.exe");
            await File.WriteAllBytesAsync(fakeExe, [(byte)'M', (byte)'Z', 0, 0], TestContext.Current.CancellationToken);
            var emptyAppData = Path.Combine(root, "empty-appdata");
            Directory.CreateDirectory(emptyAppData);
            var sessionRoot = Path.Combine(root, "probe-session");
            var certifier = new DevinOrchestrationCertifier(new DevinOrchestrationCertificationOptions
            {
                ExecutablePath = fakeExe,
                SessionRoot = sessionRoot,
                CredentialProvider = new DevinCredentialProvider(key => string.Equals(key, "APPDATA", StringComparison.OrdinalIgnoreCase) ? emptyAppData : null),
            });

            var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

            report.Succeeded.Should().BeFalse();
            report.Checks.Should().Contain(check => check.Id == "native-executable" && check.Passed);
            report.FailedChecks.Should().ContainSingle(check => check.Id == "credential-source-present");
            Directory.Exists(sessionRoot).Should().BeFalse("der Probe-Root wird nach dem Lauf standardmäßig vollständig aufgeräumt");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
        }
    }

    /// <summary>Die fail-closed-Verhaltensprüfung erzwingt einen fehlgeschlagenen Gesamtreport selbst dann, wenn alle realen Prüfpunkte bestanden wären.</summary>
    [Fact]
    public async Task ActivationCertifier_ForceFailedCheck_MarksReportFailed()
    {
        var missing = Path.Combine(Path.GetTempPath(), "sws-cert-test-" + Guid.NewGuid().ToString("N"), "devin.exe");
        var certifier = new DevinOrchestrationCertifier(new DevinOrchestrationCertificationOptions
        {
            ExecutablePath = missing,
            ForceFailedCheck = true,
        });

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "simulated-deviation");
    }

    /// <summary>Gleichzeitige Aufrufer teilen sich genau einen Probelauf; ein erfolgreicher Report wird 15 Minuten wiederverwendet.</summary>
    [Fact]
    public async Task ActivationProbe_DeduplicatesInFlightAndCachesSuccess()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var runs = 0;
        var probe = new DevinOrchestrationActivationProbe(async ct =>
        {
            Interlocked.Increment(ref runs);
            await Task.Delay(200, ct);
            return CreateReport(succeeded: true);
        }, time);

        var first = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        var second = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        var results = await Task.WhenAll(first, second);

        runs.Should().Be(1, "parallele Aufrufer müssen denselben in-flight Lauf teilen");
        results[0].Succeeded.Should().BeTrue();

        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(1, "ein erfolgreicher Report ist 15 Minuten gecacht");

        time.Advance(TimeSpan.FromMinutes(15));
        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(2, "nach Ablauf des Erfolgscache läuft die Probe erneut");
    }

    /// <summary>Ein fehlgeschlagener Report wird nur 30 Sekunden negativ gecacht.</summary>
    [Fact]
    public async Task ActivationProbe_NegativeCacheExpiresAfter30Seconds()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var runs = 0;
        var probe = new DevinOrchestrationActivationProbe(ct =>
        {
            Interlocked.Increment(ref runs);
            return Task.FromResult(CreateReport(succeeded: false));
        }, time);

        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(1, "ein fehlgeschlagener Report ist 30 Sekunden negativ gecacht");

        time.Advance(TimeSpan.FromSeconds(30));
        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(2, "nach Ablauf des Negativcache läuft die Probe erneut");
    }

    /// <summary>Der produktive Katalog enthält genau die beiden zertifizierten Optionen: Copilot versionsfest, Devin kompatibilitätsbasiert ohne Versionslabel.</summary>
    [Fact]
    public void CertificationService_Catalog_ContainsCopilotAndDevin()
    {
        var service = new OrchestrationPluginCertificationService(NullLogger<OrchestrationPluginCertificationService>.Instance);

        var plugins = service.GetCertifiedPlugins();

        plugins.Should().HaveCount(2);
        var copilot = plugins.Should().ContainSingle(x => x.PluginId == "github-copilot-cli").Subject;
        copilot.IsVersionPinned.Should().BeTrue();
        copilot.CertifiedVersion.Should().NotBeNullOrWhiteSpace();
        var devin = plugins.Should().ContainSingle(x => x.PluginId == "devin-acp").Subject;
        devin.IsVersionPinned.Should().BeFalse("Devin ist kompatibilitätsbasiert zertifiziert und trägt kein Versionslabel");
        devin.DisplayName.Should().Be(OrchestrationPluginDisplayNames.Devin);
    }

    /// <summary>Die Registry ist für das kompatibilitätsbasierte Devin-Plugin versionsoffen, aber nicht
    /// weniger fail-closed: Ein erfolgreicher Report wird bei beliebiger beobachteter Version übernommen,
    /// während fehlgeschlagene oder fremde Reports eine bestehende Freigabe entfernen bzw. gar nicht erst entstehen lassen.</summary>
    [Fact]
    public void CertificationRegistry_CompatibilityBasedDevin_AcceptsAnyVersionOnlyWhenSuccessful()
    {
        var plugin = new DevinOrchestrationPlugin();
        var registry = new OrchestrationPluginCertificationRegistry();

        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeFalse("ohne Report ist das Plugin niemals freigegeben");

        var successful = new OrchestrationCertificationReport(
            plugin.PluginId, "Devin", "irgendeine-beobachtete-version",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            [new OrchestrationCertificationCheck("check", true, "ok")]);
        registry.TryMarkCertified(plugin, successful).Should().BeTrue(
            "die kompatibilitätsbasierte Zertifizierung prüft keinen Versionsgleichstand");
        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeTrue();

        var otherVersion = successful with { AgentVersion = "vollstaendig-andere-version" };
        registry.TryMarkCertified(plugin, otherVersion).Should().BeTrue(
            "auch ein erfolgreicher Report einer abweichenden Version bleibt kompatibilitätsbasiert gültig");
        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeTrue();

        var foreignPluginId = successful with { PluginId = "fremdes-plugin" };
        registry.TryMarkCertified(plugin, foreignPluginId).Should().BeFalse(
            "ein Report mit abweichender Plugin-ID hebt die Freigabe fail-closed auf");
        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeFalse();

        registry.TryMarkCertified(plugin, successful).Should().BeTrue();
        var failed = successful with { Checks = [new OrchestrationCertificationCheck("check", false, "abweichung")] };
        registry.TryMarkCertified(plugin, failed).Should().BeFalse(
            "ein fehlgeschlagener Report entfernt eine bestehende Freigabe");
        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeFalse();
    }

    /// <summary>Eine technisch scheiternde Aktivierungsprobe liefert den stabilen Gate-Grund
    /// activation-probe-error ohne Zertifizierung; der Grundtext ist geheimnisfrei verständlich.</summary>
    [Fact]
    public async Task CertificationService_ValidateAsync_Devin_ProbeException_GateReasonActivationProbeError()
    {
        var throwingProbe = new DevinOrchestrationActivationProbe(
            ct => throw new InvalidOperationException("simulierter technischer Probefehler"),
            null);
        var service = new OrchestrationPluginCertificationService(NullLogger<OrchestrationPluginCertificationService>.Instance, throwingProbe);

        var result = await service.ValidateAsync("devin-acp", TestContext.Current.CancellationToken);

        result.IsCertified.Should().BeFalse();
        result.FailureCode.Should().Be("activation-probe-error");
        result.Reason.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>Unbekannte Plugin-IDs werden fail-closed mit stabilem Fehlercode abgelehnt.</summary>
    [Fact]
    public async Task CertificationService_ValidateAsync_RejectsUnknownPlugin()
    {
        var service = new OrchestrationPluginCertificationService(NullLogger<OrchestrationPluginCertificationService>.Instance);

        var result = await service.ValidateAsync("nicht-im-katalog", TestContext.Current.CancellationToken);

        result.IsCertified.Should().BeFalse();
        result.FailureCode.Should().Be("unknown-plugin");
        result.Reason.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>Die Devin-Validierung ist an die Aktivierungsprobe angebunden: Ein erfolgreicher Report zertifiziert; ein Fehlschlag liefert Prüfpunkt-ID und Fehlercode des leitenden Fehlschlags.</summary>
    [Fact]
    public async Task CertificationService_ValidateAsync_Devin_UsesActivationProbe()
    {
        var runs = 0;
        var successProbe = new DevinOrchestrationActivationProbe(
            ct => { Interlocked.Increment(ref runs); return Task.FromResult(CreateReport(succeeded: true)); },
            null);
        var successService = new OrchestrationPluginCertificationService(NullLogger<OrchestrationPluginCertificationService>.Instance, successProbe);

        var success = await successService.ValidateAsync("devin-acp", TestContext.Current.CancellationToken);

        runs.Should().Be(1);
        success.IsCertified.Should().BeTrue();
        success.Reason.Should().BeNull();

        var failingReport = new OrchestrationCertificationReport(
            "devin-acp",
            "Devin",
            "1.2.3",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            [
                new OrchestrationCertificationCheck("native-executable", true, "ok"),
                new OrchestrationCertificationCheck("mcp-contract-tool-call-noninteractive", false, "kein Vertragsaufruf beobachtet"),
            ]);
        var failureProbe = new DevinOrchestrationActivationProbe(ct => Task.FromResult(failingReport), null);
        var failureService = new OrchestrationPluginCertificationService(NullLogger<OrchestrationPluginCertificationService>.Instance, failureProbe);

        var failure = await failureService.ValidateAsync("devin-acp", TestContext.Current.CancellationToken);

        failure.IsCertified.Should().BeFalse();
        failure.CheckId.Should().Be("mcp-contract-tool-call-noninteractive");
        failure.FailureCode.Should().Be("activation-probe-failed");
        failure.ObservedVersion.Should().Be("1.2.3");
        failure.Reason.Should().Contain("mcp-contract-tool-call-noninteractive").And.Contain("kein Vertragsaufruf beobachtet");
    }

    /// <summary>Realer Aktivierungs-Zertifizierungslauf gegen die installierte, angemeldete Devin CLI. Er wird nur mit
    /// `SWS_RUN_REAL_DEVIN_ORCHESTRATION_CERTIFICATION=1` ausgeführt, damit die reguläre Suite keinen Modellverbrauch erzeugt.</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task RealDevinCli_ActivationCertification_Succeeds()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_REAL_DEVIN_ORCHESTRATION_CERTIFICATION"), "1", StringComparison.Ordinal),
            "Realer Devin-Zertifizierungslauf ist wegen Modell-/CLI-Abhängigkeit explizit aktivierbar.");

        var certifier = new DevinOrchestrationCertifier();
        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);
        await WriteReportAsync(report, "SWS_DEVIN_ACTIVATION_CERTIFICATION_REPORT");

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
    }

    /// <summary>Realer Freigabe-Zertifizierungslauf mit den modell-/semantikabhängigen Prüfpunkten (Profilmarker, Vertragstoolfolge, Foreign-Canary, forbidden-tool-blocked, Inventar-Stichprobe).</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task RealDevinCli_ReleaseCertification_Succeeds()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_REAL_DEVIN_ORCHESTRATION_CERTIFICATION"), "1", StringComparison.Ordinal),
            "Realer Devin-Zertifizierungslauf ist wegen Modell-/CLI-Abhängigkeit explizit aktivierbar.");

        var certifier = new DevinOrchestrationCertifier();
        var report = await certifier.CertifyReleaseAsync(TestContext.Current.CancellationToken);
        await WriteReportAsync(report, "SWS_DEVIN_RELEASE_CERTIFICATION_REPORT");

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
    }

    private static async Task WriteReportAsync(global::Softwareschmiede.Infrastructure.Orchestration.OrchestrationCertificationReport report, string variableName)
    {
        var outputPath = Environment.GetEnvironmentVariable(variableName);
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            await File.WriteAllTextAsync(outputPath, JsonSerializer.Serialize(report, ReportJsonOptions), TestContext.Current.CancellationToken);
        }
    }

    private static global::Softwareschmiede.Infrastructure.Orchestration.OrchestrationCertificationReport CreateReport(bool succeeded)
        => new(
            "devin-acp",
            "Devin",
            "1.0.0-test",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            [new OrchestrationCertificationCheck("probe", succeeded, "gesteuertes Testergebnis")]);
}
