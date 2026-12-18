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
        }, time, inputKeyProvider: static () => "fixed-test-key");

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

    /// <summary>Ein abgebrochener in-flight Lauf wird niemals für neue Warter wiederverwendet:
    /// Befindet sich die Probe nach dem Auslösen ihres probe-eigenen Tokens noch im Abbruch-Teardown,
    /// startet ein neuer Aufrufer eine sauber getrennte neue Probe, statt kommentarlos in der
    /// OperationCanceledException des Alt-Laufs zu enden.</summary>
    [Fact]
    public async Task ActivationProbe_CancelledInFlightRun_IsNeverReusedForNewWaiters()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var runs = 0;
        var firstRunStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstRunTeardown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DevinOrchestrationActivationProbe(async ct =>
        {
            var runNumber = Interlocked.Increment(ref runs);
            if (runNumber == 1)
            {
                firstRunStarted.TrySetResult();
                try
                {
                    // Der erste Lauf hängt aktiv im Probelauf, bis der Abbruch ihn erreicht; danach
                    // verharrt er absichtlich noch im simulierten Abbruch-Teardown, damit der zweite
                    // Aufrufer den in-flight Lauf garantiert noch als nicht abgeschlossen vorfindet.
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    await releaseFirstRunTeardown.Task;
                    throw;
                }
            }
            return CreateReport(succeeded: true);
        }, time, inputKeyProvider: static () => "fixed-test-key");

        var firstWaiter = probe.GetOrRunAsync(CancellationToken.None);
        await firstRunStarted.Task;

        probe.CancelActiveProbe();

        // Der Alt-Lauf ist noch mitten im Abbruch-Teardown: Ein neuer Aufrufer darf ihn nicht
        // wiederverwenden und erhält eine eigene, nicht abgebrochene Probe mit echtem Ergebnis.
        var secondReport = await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(2, "der abgebrochene in-flight Lauf wird für neue Warter nicht wiederverwendet");
        secondReport.Succeeded.Should().BeTrue(
            "die neue Probe endet mit einem regulären Ergebnis statt in der OperationCanceledException des Alt-Laufs");

        releaseFirstRunTeardown.TrySetResult();
        await FluentActions.Awaiting(() => firstWaiter).Should().ThrowAsync<OperationCanceledException>(
            "der ursprüngliche Warter des abgebrochenen Laufs endet weiterhin ergebnislos im Abbruch");
    }

    /// <summary>Ein bereits abgebrochener Aufrufer erzeugt gar keinen neuen Probe-Lauf:
    /// Der Abbruch vor dem Probestart startet nicht erst einen Prozess, der sofort wieder
    /// abgerissen werden müsste.</summary>
    [Fact]
    public async Task ActivationProbe_PreCancelledCaller_DoesNotStartNewRun()
    {
        var runs = 0;
        var probe = new DevinOrchestrationActivationProbe(ct =>
        {
            Interlocked.Increment(ref runs);
            return Task.FromResult(CreateReport(succeeded: true));
        }, null, inputKeyProvider: static () => "fixed-test-key");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await FluentActions.Awaiting(() => probe.GetOrRunAsync(cancellation.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        runs.Should().Be(0, "ein vor dem Probestart abgebrochener Aufrufer darf keinen Probe-Lauf erzeugen");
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
        }, time, inputKeyProvider: static () => "fixed-test-key");

        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(1, "ein fehlgeschlagener Report ist 30 Sekunden negativ gecacht");

        time.Advance(TimeSpan.FromSeconds(30));
        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(2, "nach Ablauf des Negativcache läuft die Probe erneut");
    }

    /// <summary>Cache-Invalidierung über den Eingabeschlüssel: Ändert sich die effektive
    /// Executable-Konfiguration (hier über den injizierten Schlüssel simuliert), wird selbst ein
    /// gültiger gecachter Report niemals als Freigabe des geänderten Zustands wiederverwendet.</summary>
    [Fact]
    public async Task ActivationProbe_InputKeyChange_InvalidatesCacheImmediately()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var runs = 0;
        var currentKey = "schluessel-a";
        var probe = new DevinOrchestrationActivationProbe(
            ct =>
            {
                Interlocked.Increment(ref runs);
                return Task.FromResult(CreateReport(succeeded: true));
            },
            time,
            inputKeyProvider: () => currentKey);

        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(1, "bei unveränderten Eingaben ist der erfolgreiche Report gecacht");

        currentKey = "schluessel-b";
        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(2, "ein geänderter Eingabeschlüssel invalidiert den Cache sofort, lange vor Ablauf der 15 Minuten");

        await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        runs.Should().Be(2, "der neue Zustand ist anschließend wieder gecacht");
    }

    /// <summary>Die Hilfslogik für synchrone Dateisystem-IO begrenzt das Warten selbst hart: Auch eine
    /// gestartete, nicht abbrechbare synchrone Operation lässt den Aufrufer beim Schritt-/Budgettoken
    /// fail-closed zurückkehren. Die Hintergrundoperation wird anschließend kontrolliert freigegeben,
    /// damit kein dauerhaft blockierter Thread im Testprozess verbleibt.</summary>
    [Fact]
    public async Task CertifierBoundedSynchronousIo_HungOperation_WaitEndsWithStepToken()
    {
        var releaseBlockedIo = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stepTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var waitTask = DevinOrchestrationCertifier.RunBoundedSynchronousIoAsync(
            () => releaseBlockedIo.Task.GetAwaiter().GetResult(),
            stepTimeout.Token);
        var completed = await Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        completed.Should().Be(waitTask, "das Warten muss am Schritttoken enden, selbst wenn die synchrone IO weiterläuft");
        var act = async () => await waitTask;
        await act.Should().ThrowAsync<OperationCanceledException>();
        releaseBlockedIo.TrySetResult(true);
    }

    /// <summary>Cache-Race: Ein veralteter Lauf darf seinen Report nicht mehr schreiben, wenn inzwischen
    /// ein neuer Lauf derselben Probe-Eingaben aktiv ist — selbst wenn der InputKey wieder identisch ist.
    /// Entscheidend ist die Identität des In-flight-Laufs, nicht nur der Schlüsseltext.</summary>
    [Fact]
    public async Task ActivationProbe_StaleRunCompletion_DoesNotCacheOverNewerRunWithSameInputKey()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var currentKey = "schluessel-a";
        var firstReturnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdCanComplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = 0;
        var probe = new DevinOrchestrationActivationProbe(async ct =>
        {
            var runNumber = Interlocked.Increment(ref runs);
            if (runNumber == 1)
            {
                // Worst case wie blockierte IO: Der alte Lauf reagiert nicht sofort auf den Widerruf
                // seines Probe-Tokens und bleibt bis zur kontrollierten Testfreigabe vor dem Return stehen.
                await firstReturnGate.Task;
            }
            else if (runNumber == 3)
            {
                await thirdCanComplete.Task.WaitAsync(ct);
            }
            return CreateReport(succeeded: true) with { AgentVersion = "lauf-" + runNumber };
        }, time, inputKeyProvider: () => currentKey);

        var firstWaiter = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => runs == 1);
        currentKey = "schluessel-b";
        var secondWaiter = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => runs == 2);
        currentKey = "schluessel-a";

        // Der dritte Lauf ist bereits als aktueller In-flight-Lauf registriert, bevor der veraltete
        // erste Lauf überhaupt zurückkehrt. Ohne Identitätsprüfung würde Lauf 1 anschließend über den
        // wieder gleichen InputKey hinweg fälschlich cachen.
        var thirdWaiter = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => runs == 3);
        firstReturnGate.TrySetResult();
        await firstWaiter;

        var fourthWhileThirdRuns = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        fourthWhileThirdRuns.IsCompleted.Should().BeFalse(
            "der veraltete erste Lauf darf keinen Cache-Treffer erzeugen; ein neuer Aufrufer muss am aktuellen dritten Lauf hängen");
        thirdCanComplete.TrySetResult();

        var third = await thirdWaiter;
        third.AgentVersion.Should().Be("lauf-3");
        var fourth = await fourthWhileThirdRuns;
        fourth.AgentVersion.Should().Be("lauf-3");
        secondWaiter.IsCompleted.Should().BeTrue("der zweite Lauf ist abgeschlossen und für den gewechselten Schlüssel nicht mehr aktuell");

        var cachedOrFifth = await probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        cachedOrFifth.AgentVersion.Should().Be("lauf-3",
            "nur der aktuelle dritte Lauf darf für den wieder gleichen InputKey im Cache stehen — nicht der veraltete erste");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("Die erwartete Probe-Laufzeitbedingung trat nicht ein.");
            await Task.Delay(10);
        }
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
        failure.Reason.Should().Contain("erforderlichen internen Werkzeugaufruf nicht ausgeführt")
            .And.NotContain("mcp-contract-tool-call-noninteractive", "die technische Prüfpunkt-ID gehört nicht in die Anwendermeldung, sondern nur strukturiert ins Ergebnis")
            .And.NotContain("fail-closed", "das englische Sicherheitsfachwort gehört nicht in die primäre deutsche Anwendermeldung")
            .And.NotContain("kein Vertragsaufruf beobachtet", "interne Protokolljargon-Details gehören nicht in die Anwendermeldung");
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

    /// <summary>Die kontrollierte Anwendungsbeendigung der Probe: CancelActiveProbeAndWaitAsync löst den
    /// probe-eigenen Abbruch aus und wartet auf den tatsächlichen Probe-Abschluss inklusive Teardown —
    /// erst nach dem Ende des Laufs kehrt die Methode zurück, und sie wirft niemals.</summary>
    [Fact]
    public async Task ActivationProbe_CancelActiveProbeAndWait_WaitsForProbeCompletionIncludingTeardown()
    {
        var probeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var teardownFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DevinOrchestrationActivationProbe(async ct =>
        {
            probeStarted.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(10), ct);
                return CreateReport(succeeded: true);
            }
            finally
            {
                // Simulierter Teardown des Laufs (kontrolliertes Prozessende): Er braucht einen
                // sichtbaren Moment — genau diesen Abschluss muss das begrenzte Warten noch abdecken.
                await Task.Delay(150);
                teardownFinished.TrySetResult();
            }
        }, null, inputKeyProvider: static () => "fixed-test-key");

        var waiter = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await probeStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await probe.CancelActiveProbeAndWaitAsync(TimeSpan.FromSeconds(10));

        teardownFinished.Task.IsCompleted.Should().BeTrue(
            "das begrenzte Warten endet erst nach dem probe-eigenen Teardown, nicht bereits mit dem Abbruchsignal");
        waiter.IsCompleted.Should().BeTrue("der abgebrochene Warter ist ebenfalls abgeschlossen");
    }

    /// <summary>Das begrenzte Warten blockiert niemals unbegrenzt: Selbst eine Probe, die den Abbruch
    /// vollständig ignoriert und nie endet, lässt CancelActiveProbeAndWaitAsync nach der harten
    /// Wartefrist ausnahmefrei zurückkehren.</summary>
    [Fact]
    public async Task ActivationProbe_CancelActiveProbeAndWait_IsStrictlyBoundedWhenProbeNeverEnds()
    {
        var probeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverEnding = new TaskCompletionSource<OrchestrationCertificationReport>();
        var probe = new DevinOrchestrationActivationProbe(ct =>
        {
            probeStarted.TrySetResult();
            // Absichtlich nicht an den Abbruchtoken gekoppelt: Der worst-case-Lauf, den das
            // harte Zeitbudget des Herunterfahrens auffangen muss.
            return neverEnding.Task;
        }, null, inputKeyProvider: static () => "fixed-test-key");

        var waiter = probe.GetOrRunAsync(TestContext.Current.CancellationToken);
        await probeStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var waitTask = probe.CancelActiveProbeAndWaitAsync(TimeSpan.FromMilliseconds(200));
        var completed = await Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        completed.Should().Be(waitTask, "das Warten ist hart begrenzt, selbst wenn die Probe niemals endet");
        await waitTask; // darf niemals werfen
    }

    /// <summary>Ohne laufende Probe ist CancelActiveProbeAndWaitAsync eine sofortige, ausnahmefreie
    /// Leeroperation (Testmodus-/Registrierungsgleichwert).</summary>
    [Fact]
    public async Task ActivationProbe_CancelActiveProbeAndWait_WithoutActiveProbe_IsNoOp()
    {
        var probe = new DevinOrchestrationActivationProbe(
            ct => Task.FromResult(CreateReport(succeeded: true)),
            null,
            inputKeyProvider: static () => "fixed-test-key");

        await probe.CancelActiveProbeAndWaitAsync(TimeSpan.FromSeconds(1));
    }

    /// <summary>Der Zertifizierungs-Teardown ist unabhängig ausnahmesicher: Ein Fehler der ersten
    /// Session-Terminierung verhindert weder die zweite Terminierung noch die Probe-Root-Bereinigung,
    /// und der Fehler wird als eigener fail-closed Prüfpunkt in den Prüfpunkten festgehalten.</summary>
    [Fact]
    public async Task CertifierTeardown_FirstTerminationFailure_KeepsSecondTerminationAndCleanupAndAddsFailClosedCheck()
    {
        var secondTerminated = false;
        var cleanupRan = false;
        var checks = new List<OrchestrationCertificationCheck>();

        await DevinOrchestrationCertifier.ExecuteCertificationTeardownAsync(
            terminateFirstSession: () => throw new InvalidOperationException("simulierter Kill-/Nachweisfehler"),
            terminateSecondSession: () => { secondTerminated = true; return Task.CompletedTask; },
            cleanupProbeRoot: () => cleanupRan = true,
            checks);

        secondTerminated.Should().BeTrue("die zweite Terminierung ist vom Fehler der ersten unabhängig");
        cleanupRan.Should().BeTrue("die Probe-Root-Bereinigung wird unabhängig von jedem Terminierungsfehler erreicht");
        var teardownCheck = checks.Should().ContainSingle(check => check.Id == "process-tree-teardown").Subject;
        teardownCheck.Passed.Should().BeFalse("ein Teardown-Fehler ist ein eigener fail-closed Prüfpunkt");
        teardownCheck.Detail.Should().NotContain("simulierter Kill-/Nachweisfehler",
            "die Prüfpunkt-Detailzeile bleibt geheimnisfrei und enthält keine Nachrichteninhalte der Ausnahme");
    }

    /// <summary>Auch der Fehler der zweiten Terminierung verhindert die Bereinigung nicht, und beide
    /// unabhängigen Terminierungsfehler werden als eigene fail-closed Prüfpunkte sichtbar.</summary>
    [Fact]
    public async Task CertifierTeardown_BothTerminationsFailing_StillCleansUpAndReportsEachFailure()
    {
        var cleanupRan = false;
        var checks = new List<OrchestrationCertificationCheck>();

        await DevinOrchestrationCertifier.ExecuteCertificationTeardownAsync(
            terminateFirstSession: () => throw new InvalidOperationException("erster"),
            terminateSecondSession: () => throw new IOException("zweiter"),
            cleanupProbeRoot: () => cleanupRan = true,
            checks);

        cleanupRan.Should().BeTrue();
        checks.Count(check => check.Id == "process-tree-teardown" && !check.Passed).Should().Be(2,
            "jeder Terminierungsfehler ist einzeln sichtbar statt den Reportpfad zu ersetzen");
    }

    /// <summary>Der fehlerfreie Teardown erzeugt keinen zusätzlichen Prüfpunkt und verändert den
    /// bisherigen Reportinhalt nicht.</summary>
    [Fact]
    public async Task CertifierTeardown_CleanRun_AddsNoCheckAndCleansUp()
    {
        var cleanupRan = false;
        var checks = new List<OrchestrationCertificationCheck>();

        await DevinOrchestrationCertifier.ExecuteCertificationTeardownAsync(
            terminateFirstSession: () => Task.CompletedTask,
            terminateSecondSession: () => Task.CompletedTask,
            cleanupProbeRoot: () => cleanupRan = true,
            checks);

        cleanupRan.Should().BeTrue();
        checks.Should().BeEmpty("ein sauberer Teardown ist kein Prüfpunkt");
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
