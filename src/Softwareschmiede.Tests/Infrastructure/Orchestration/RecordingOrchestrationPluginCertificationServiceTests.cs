using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Vertragstests des steuerbaren Aufzeichnungs-Zertifizierungsdienstes des
/// Orchestrierungs-Testmodus: beide Katalogoptionen, gesteuerte Erfolgs-/Fehlschlag-Ergebnisse
/// mit geheimnisfreiem Grund und Prüfpunkt-ID, feste Verzögerungen, cancellation-echte manuell
/// gehaltene Proben sowie die eindeutigen Aufzeichnungsmarker; fehlerhafte Steuerdateien sind
/// sichtbare Testsetup-Fehler statt stiller Zufallsereignisse.</summary>
public sealed class RecordingOrchestrationPluginCertificationServiceTests : IDisposable
{
    private readonly string _recordingPath = Path.Combine(Path.GetTempPath(), "sws-rec-cert-" + Guid.NewGuid().ToString("N") + ".log");
    private readonly string _controlPath = Path.Combine(Path.GetTempPath(), "sws-rec-control-" + Guid.NewGuid().ToString("N") + ".json");

    /// <summary>Entfernt die temporären Aufzeichnungs-/Steuerdateien.</summary>
    public void Dispose()
    {
        foreach (var path in new[] { _recordingPath, _controlPath })
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }
    }

    private RecordingOrchestrationPluginCertificationService CreateSut()
        => new(_recordingPath, _controlPath);

    private void WriteControl(string json) => File.WriteAllText(_controlPath, json);

    /// <summary>Der Testmodus-Katalog ist zweielementig: Copilot unverändert plus Devin ohne Versionszwang.</summary>
    [Fact]
    public void RecordingCertification_Catalog_ContainsBothPlugins()
    {
        var plugins = CreateSut().GetCertifiedPlugins();
        plugins.Select(x => x.PluginId).Should().BeEquivalentTo("github-copilot-cli", "devin-acp");
        plugins.Single(x => x.PluginId == "devin-acp").DisplayName.Should().Be("Devin ACP");
    }

    /// <summary>Ohne Steuerdatei erfolgt die neutrale Vorgabe: sofortiger Erfolg mit start/end-Markern.</summary>
    [Fact]
    public async Task RecordingCertification_DefaultSucceeds_AndLogsMarkers()
    {
        var result = await CreateSut().ValidateAsync("devin-acp", TestContext.Current.CancellationToken);
        result.IsCertified.Should().BeTrue();
        var recording = File.ReadAllText(_recordingPath);
        recording.Should().Contain("certification-start plugin=devin-acp");
        recording.Should().Contain("certification-end plugin=devin-acp result=success");
    }

    /// <summary>Gesteuerte Fehlschläge liefern den geheimnisfreien Grund samt Prüfpunkt-ID.</summary>
    [Fact]
    public async Task RecordingCertification_ControlledFailure_ReturnsReasonAndCheckId()
    {
        WriteControl("{\"certification\":{\"devin-acp\":{\"result\":\"failure\",\"reason\":\"Keine native Devin-Executable gefunden.\",\"checkId\":\"native-executable\"}}}");
        var result = await CreateSut().ValidateAsync("devin-acp", TestContext.Current.CancellationToken);
        result.IsCertified.Should().BeFalse();
        result.Reason.Should().Be("Keine native Devin-Executable gefunden.");
        result.CheckId.Should().Be("native-executable");
        File.ReadAllText(_recordingPath).Should().Contain("certification-end plugin=devin-acp result=failure checkId=native-executable");
    }

    /// <summary>Unbekannte Plugin-IDs bleiben auch im Testmodus fail-closed abgelehnt.</summary>
    [Fact]
    public async Task RecordingCertification_UnknownPlugin_FailsClosed()
    {
        var result = await CreateSut().ValidateAsync("unbekannt", TestContext.Current.CancellationToken);
        result.IsCertified.Should().BeFalse();
        result.CheckId.Should().Be("unknown-plugin");
    }

    /// <summary>Eine manuell gehaltene Probe wartet nachweisbar bis zur Freigabe und endet
    /// erst dann mit dem gesteuerten Ergebnis.</summary>
    [Fact]
    public async Task RecordingCertification_ManualHold_WaitsForRelease()
    {
        WriteControl("{\"certification\":{\"devin-acp\":{\"result\":\"success\",\"manualHold\":true,\"release\":false}}}");
        var sut = CreateSut();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = sut.ValidateAsync("devin-acp", cts.Token);

        await OrchestrationSessionHarness.WaitForAsync(
            () => File.Exists(_recordingPath) && File.ReadAllText(_recordingPath).Contains("certification-start plugin=devin-acp", StringComparison.Ordinal),
            "Start der manuell gehaltenen Probe");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        probe.IsCompleted.Should().BeFalse("die Probe wird manuell gehalten");
        File.ReadAllText(_recordingPath).Should().NotContain("certification-end", "ohne Freigabe endet die Probe nicht");

        WriteControl("{\"certification\":{\"devin-acp\":{\"result\":\"success\",\"manualHold\":true,\"release\":true}}}");
        var result = await probe.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        result.IsCertified.Should().BeTrue();
        File.ReadAllText(_recordingPath).Should().Contain("certification-end plugin=devin-acp result=success");
    }

    /// <summary>Der Abbruch einer manuell gehaltenen Probe ist cancellation-echt: kontrolliertes
    /// Ende mit Abbruchmarker, ohne Ergebnisübernahme und ohne certification-end.</summary>
    [Fact]
    public async Task RecordingCertification_ManualHold_CancellationEndsProbeWithoutResult()
    {
        WriteControl("{\"certification\":{\"devin-acp\":{\"result\":\"success\",\"manualHold\":true,\"release\":false}}}");
        var sut = CreateSut();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = sut.ValidateAsync("devin-acp", cts.Token);

        await OrchestrationSessionHarness.WaitForAsync(
            () => File.Exists(_recordingPath) && File.ReadAllText(_recordingPath).Contains("certification-start plugin=devin-acp", StringComparison.Ordinal),
            "Start der gehaltenen Probe");
        await cts.CancelAsync();
        await FluentActions.Awaiting(() => probe).Should().ThrowAsync<OperationCanceledException>();

        var recording = File.ReadAllText(_recordingPath);
        recording.Should().Contain("certification-cancelled plugin=devin-acp");
        recording.Should().NotContain("certification-end", "ein Abbruch übernimmt kein Ergebnis und wird nicht gecacht");
    }

    /// <summary>Eine feste Verzögerung verzögert das Ergebnis messbar, aber deterministisch.</summary>
    [Fact]
    public async Task RecordingCertification_FixedDelay_DelaysResult()
    {
        WriteControl("{\"certification\":{\"github-copilot-cli\":{\"result\":\"success\",\"delayMilliseconds\":400}}}");
        var started = DateTime.UtcNow;
        var result = await CreateSut().ValidateAsync("github-copilot-cli", TestContext.Current.CancellationToken);
        result.IsCertified.Should().BeTrue();
        (DateTime.UtcNow - started).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(350));
    }

    /// <summary>Eine fehlerhafte Steuerdatei ist ein sichtbarer Testsetup-Fehler: Ablehnung mit
    /// verständlichem Grund und Kontrollmarker statt stiller Zufallsausgabe.</summary>
    [Fact]
    public async Task RecordingCertification_MalformedControlFile_FailsVisibly()
    {
        WriteControl("{ keine gueltige json ");
        var result = await CreateSut().ValidateAsync("devin-acp", TestContext.Current.CancellationToken);
        result.IsCertified.Should().BeFalse();
        result.CheckId.Should().Be("control-file");
        result.Reason.Should().Contain("Teststeuerdatei");
        File.ReadAllText(_recordingPath).Should().Contain("certification-control-error plugin=devin-acp");
    }

    /// <summary>Die Steuerdatei wird bei jeder Probe erneut gelesen: Ein Umschalten wirkt ohne
    /// neue Dienstinstanz.</summary>
    [Fact]
    public async Task RecordingCertification_ControlIsReReadAtEveryProbe()
    {
        var sut = CreateSut();
        WriteControl("{\"certification\":{\"devin-acp\":{\"result\":\"failure\",\"reason\":\"gesteuerter Fehlschlag\",\"checkId\":\"x\"}}}");
        (await sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken)).IsCertified.Should().BeFalse();
        WriteControl("{\"certification\":{\"devin-acp\":{\"result\":\"success\"}}}");
        (await sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken)).IsCertified.Should().BeTrue(
            "die zweite Probe liest die Steuerdatei erneut");
    }
}
