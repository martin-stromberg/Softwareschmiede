using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Vertragstests der atomar aktualisierbaren Orchestrierungs-Teststeuerdatei und der
/// davon gesteuerten Aufzeichnungs-Primitiven: atomare Updates ohne halb geschriebene Stände,
/// Validierung unbekannter Aufzählungswerte, Ack-Modi immediate/delayed/manual inklusive
/// cancellation-echtem in-flight Hold, einmalig verbrauchbare Fault-Controls über geteilte
/// Backend-Instanzen hinweg, deterministische Zertifizierungsergebnisse sowie der
/// cancellation-echte manuelle Zertifizierungs-Hold mit Marker <c>certification-cancelled</c>.</summary>
public sealed class RecordingOrchestrationTestControlTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sws-orch-control-" + Guid.NewGuid().ToString("N"));
    private string ControlPath => Path.Combine(_root, "control.json");
    private string RecordingPath => Path.Combine(_root, "recording.log");

    /// <summary>Räumt das temporäre Testverzeichnis auf.</summary>
    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private RecordingOrchestrationAgentBackend CreateBackend(string pluginId = "devin-acp", RecordingOrchestrationAgentBackend.RecordingOrchestrationTestControlState? state = null)
        => new(RecordingPath, pluginId, sharedSync: new object(), ControlPath, state);

    private static OrchestrationAgentProcessLaunch CreateLaunch()
        => new(Guid.NewGuid(), "systemprompt", "key-" + Guid.NewGuid().ToString("N"), Path.Combine(Path.GetTempPath(), "unused-root"));

    private async Task<IOrchestrationAgentSession> StartSessionAsync(RecordingOrchestrationAgentBackend backend)
    {
        var session = await backend.StartAsync(CreateLaunch(), TestContext.Current.CancellationToken);
        await session.StartNewSessionAsync(TestContext.Current.CancellationToken);
        return session;
    }

    private static async Task WaitForAsync(Func<bool> condition, string description, int timeoutMilliseconds = 10000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Die Bedingung '{description}' trat nicht innerhalb von {timeoutMilliseconds} ms ein.");
            await Task.Delay(25);
        }
    }

    // ---- Atomare Updates und Validierung der Steuerdatei -------------------------------

    /// <summary>Atomar geschriebene Stände werden vollständig und valide gelesen — parallele
    /// Leser sehen während wiederholter Ersetzungen niemals eine halb geschriebene Datei.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_WriteAtomic_ReadersNeverObservePartialFile()
    {
        Directory.CreateDirectory(_root);
        var initial = new RecordingOrchestrationTestControl();
        initial.Certification["devin-acp"] = new RecordingOrchestrationTestControl.CertificationControl { Result = "success" };
        RecordingOrchestrationTestControl.WriteAtomic(ControlPath, initial);

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var readFailures = new List<string>();
        var reader = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    // Produktionslesart: share-tolerant, wie sie RecordingOrchestrationTestControl.Load
                    // selbst verwendet. Jeder gelesene Stand muss vollständig deserialisierbar und
                    // valide sein — niemals halb geschrieben oder vorübergehend unzugänglich.
                    string json;
                    using (var stream = new FileStream(ControlPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var streamReader = new StreamReader(stream))
                    {
                        json = streamReader.ReadToEnd();
                    }
                    if (string.IsNullOrWhiteSpace(json))
                        lock (readFailures) readFailures.Add("leerer Dateistand");
                    RecordingOrchestrationTestControl.Load(ControlPath);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lock (readFailures) readFailures.Add(ex.GetType().Name + ": " + ex.Message);
                }
                await Task.Delay(1);
            }
        }, TestContext.Current.CancellationToken);

        for (var i = 0; i < 60; i++)
        {
            var next = new RecordingOrchestrationTestControl();
            next.Certification["devin-acp"] = new RecordingOrchestrationTestControl.CertificationControl
            {
                Result = i % 2 == 0 ? "success" : "failure",
                Reason = "Runde " + i,
                DelayMilliseconds = i,
            };
            RecordingOrchestrationTestControl.WriteAtomic(ControlPath, next);
        }

        stop.Cancel();
        await reader;
        readFailures.Should().BeEmpty("atomare Ersetzungen dürfen niemals halb geschriebene oder unleserliche Stände zeigen");

        var final = RecordingOrchestrationTestControl.Load(ControlPath);
        final.Certification["devin-acp"].DelayMilliseconds.Should().Be(59);
    }

    /// <summary>Der atomare Schreibvorgang hinterlässt keine temporären Restdateien.</summary>
    [Fact]
    public void RecordingOrchestrationTestControl_WriteAtomic_LeavesNoTempFiles()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomic(ControlPath, new RecordingOrchestrationTestControl());
        File.Exists(ControlPath).Should().BeTrue();
        Directory.GetFiles(_root, "*.tmp-*").Should().BeEmpty();
    }

    /// <summary>Unbekannte Aufzählungswerte und negative Verzögerungen sind fail-closed
    /// Testsetup-Fehler mit verständlicher Benennung statt stiller Ignorierung.</summary>
    [Theory]
    [InlineData("{\"certification\":{\"devin-acp\":{\"result\":\"maybe\"}}}", "unbekanntes Zertifizierungsergebnis")]
    [InlineData("{\"certification\":{\"devin-acp\":{\"delayMilliseconds\":-5}}}", "negative Zertifizierungsverzögerung")]
    [InlineData("{\"backend\":{\"devin-acp\":{\"ackMode\":\"sometimes\"}}}", "unbekannter Ack-Modus")]
    [InlineData("{\"backend\":{\"devin-acp\":{\"ackDelayMilliseconds\":-1}}}", "negative Ack-Verzögerung")]
    [InlineData("{\"backend\":{\"devin-acp\":{\"faults\":[\"explode\"]}}}", "unbekanntes Fault-Control")]
    public void RecordingOrchestrationTestControl_Validation_RejectsUnknownValues(string json, string expectedMessagePart)
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath, json);
        var act = () => RecordingOrchestrationTestControl.Load(ControlPath);
        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("Teststeuerdatei").And.Contain(expectedMessagePart);
    }

    /// <summary>Ein syntaktisch defekter Dateistand bleibt ebenfalls ein benannter Testsetup-Fehler.</summary>
    [Fact]
    public void RecordingOrchestrationTestControl_Load_InvalidJson_FailsClosed()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(ControlPath, "{ nicht-json");
        var act = () => RecordingOrchestrationTestControl.Load(ControlPath);
        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("fehlerhaft");
    }

    /// <summary>Bekannte Werte aller drei Ack-Modi und aller drei Fault-Controls werden akzeptiert.</summary>
    [Fact]
    public void RecordingOrchestrationTestControl_Validation_AcceptsKnownValues()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"ackMode\":\"manual\",\"ackDelayMilliseconds\":250,\"faults\":[\"communication-error\",\"process-exit\",\"load-failure\"]}}}");
        var control = RecordingOrchestrationTestControl.Load(ControlPath).BackendForPlugin("devin-acp");
        control.AckMode.Should().Be("manual");
        control.Faults.Should().BeEquivalentTo("communication-error", "process-exit", "load-failure");
    }

    // ---- Ack-Modi des aufzeichnenden Backends -------------------------------------------

    /// <summary>Ack-Modus delayed: Die Quittierung wartet nachweisbar die gesteuerte Verzögerung
    /// und schreibt den Marker prompt-ack-waiting; der Turn endet danach regulär quittiert.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_AckDelayed_WaitsAndCompletes()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"ackMode\":\"delayed\",\"ackDelayMilliseconds\":600}}}");
        var backend = CreateBackend();
        await using var session = await StartSessionAsync(backend);

        var started = DateTime.UtcNow;
        await session.SendPromptAndWaitTurnEndAsync("prüfe delayed", TestContext.Current.CancellationToken);
        var elapsed = DateTime.UtcNow - started;

        elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(550), "der delayed-Ack muss die gesteuerte Verzögerung ehrlich abwarten");
        File.ReadAllText(RecordingPath).Should().Contain("prompt-ack-waiting");
        session.DrainUpdates().Should().HaveCount(1, "nach der Verzögerung wird die Agentenmeldung regulär quittiert");
    }

    /// <summary>Ack-Modus manual: Der Turn bleibt quittierungsoffen gehalten, bis die atomar
    /// aktualisierte Steuerdatei die Freigabe trägt; erst dann endet er quittiert.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_AckManual_HoldsUntilRelease()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"ackMode\":\"manual\",\"release\":false}}}");
        var backend = CreateBackend();
        await using var session = await StartSessionAsync(backend);

        var promptTask = session.SendPromptAndWaitTurnEndAsync("prüfe manual", TestContext.Current.CancellationToken);
        await WaitForAsync(
            () => File.Exists(RecordingPath) && File.ReadAllText(RecordingPath).Contains("prompt-ack-waiting", StringComparison.Ordinal),
            "den Hold-Marker des manuellen Ack-Modus");
        promptTask.IsCompleted.Should().BeFalse("der Turn bleibt ohne Freigabe quittierungsoffen gehalten");

        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"ackMode\":\"manual\",\"release\":true}}}");
        await promptTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        session.DrainUpdates().Should().HaveCount(1, "nach der Freigabe endet der Turn regulär quittiert");
    }

    /// <summary>Ack-Modus manual mit Cancellation: Der Turn-Abbruch beendet den in-flight Hold
    /// kontrolliert ohne Quittierung — es wird niemals eine Agentenmeldung erzeugt.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_AckManual_CancellationEndsHoldWithoutAck()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"ackMode\":\"manual\",\"release\":false}}}");
        var backend = CreateBackend();
        await using var session = await StartSessionAsync(backend);

        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var promptTask = session.SendPromptAndWaitTurnEndAsync("prüfe cancel", turnCts.Token);
        await WaitForAsync(
            () => File.Exists(RecordingPath) && File.ReadAllText(RecordingPath).Contains("prompt-ack-waiting", StringComparison.Ordinal),
            "den Hold-Marker vor dem Abbruch");

        turnCts.Cancel();
        var act = async () => await promptTask;
        await act.Should().ThrowAsync<OperationCanceledException>("der manuelle Hold ist cancellation-echt");
        session.DrainUpdates().Should().BeEmpty("ein abgebrochener Turn erzeugt niemals eine Quittierung/Agentenmeldung");

        // Nach dem Abbruch bleibt die Session für quittierende Turns nutzbar — der Hold war turnbezogen.
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"ackMode\":\"immediate\"}}}");
        await session.SendPromptAndWaitTurnEndAsync("nach dem Abbruch", TestContext.Current.CancellationToken);
        session.DrainUpdates().Should().HaveCount(1);
    }

    /// <summary>Ohne Steuerdatei gilt die neutrale Vorgabe immediate: keine Hold-Marker, zügige Quittierung.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_AckImmediate_IsDefaultWithoutControl()
    {
        var backend = CreateBackend();
        await using var session = await StartSessionAsync(backend);
        await session.SendPromptAndWaitTurnEndAsync("prüfe immediate", TestContext.Current.CancellationToken);
        File.ReadAllText(RecordingPath).Should().NotContain("prompt-ack-waiting");
        session.DrainUpdates().Should().HaveCount(1);
    }

    // ---- Einmalige Fault-Controls --------------------------------------------------------

    /// <summary>communication-error wirkt genau einmal am Prompt-Auslösepunkt: Der erste Prompt
    /// scheitert mit Marker fault-injected, der zweite durchläuft trotz weiterhin armiertem
    /// Dateieintrag regulär — der Verbrauch liegt im geteilten prozessinternen Zustand.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_FaultCommunicationError_ConsumedExactlyOnce()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"faults\":[\"communication-error\"]}}}");
        var backend = CreateBackend();
        await using var session = await StartSessionAsync(backend);

        var first = async () => await session.SendPromptAndWaitTurnEndAsync("erster", TestContext.Current.CancellationToken);
        await first.Should().ThrowAsync<InvalidOperationException>().Where(ex => ex.Message.Contains("communication-error"));
        File.ReadAllText(RecordingPath).Should().Contain("fault-injected type=communication-error plugin=devin-acp");

        await session.SendPromptAndWaitTurnEndAsync("zweiter", TestContext.Current.CancellationToken);
        session.DrainUpdates().Should().HaveCount(1, "das einmalige Fault wirkt nicht ein zweites Mal");
        File.ReadAllText(RecordingPath).Split("fault-injected type=communication-error", StringSplitOptions.None).Should().HaveCount(2, "genau ein Marker für genau eine Injektion");
    }

    /// <summary>process-exit wirkt einmalig und tötet die Session dauerhaft: Die injizierende
    /// Operation scheitert, jede weitere Interaktion derselben Session scheitert ebenfalls —
    /// aber eine neue Session desselben Backends ist unberührt.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_FaultProcessExit_KillsSessionOnceAndPermanently()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"faults\":[\"process-exit\"]}}}");
        var backend = CreateBackend();
        var session = await StartSessionAsync(backend);

        var first = async () => await session.SendPromptAndWaitTurnEndAsync("erster", TestContext.Current.CancellationToken);
        await first.Should().ThrowAsync<InvalidOperationException>().Where(ex => ex.Message.Contains("process-exit"));

        var again = async () => await session.SendPromptAndWaitTurnEndAsync("zweiter", TestContext.Current.CancellationToken);
        await again.Should().ThrowAsync<InvalidOperationException>("der simulierte Prozess ist dauerhaft tot");
        File.ReadAllText(RecordingPath).Split("fault-injected type=process-exit", StringSplitOptions.None).Should().HaveCount(2, "die Injektion selbst wird trotz dauerhaftem Prozessende nur einmal aufgezeichnet");
        await session.DisposeAsync();

        await using var freshSession = await StartSessionAsync(backend);
        await freshSession.SendPromptAndWaitTurnEndAsync("neue session", TestContext.Current.CancellationToken);
        freshSession.DrainUpdates().Should().HaveCount(1, "das einmalig verbrauchte Fault trifft keine neue Session");
    }

    /// <summary>load-failure wirkt genau einmal als OrchestrationSessionLoadException am
    /// Lade-Auslösepunkt; der unmittelbare Wiederholungsload (der verbindliche Recovery-Versuch)
    /// gelingt regulär.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_FaultLoadFailure_ConsumedExactlyOnce()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"faults\":[\"load-failure\"]}}}");
        var backend = CreateBackend();
        var session = await backend.StartAsync(CreateLaunch(), TestContext.Current.CancellationToken);

        var first = async () => await session.LoadSessionAsync("known-session", TestContext.Current.CancellationToken);
        await first.Should().ThrowAsync<OrchestrationSessionLoadException>();
        File.ReadAllText(RecordingPath).Should().Contain("fault-injected type=load-failure plugin=devin-acp");

        await session.LoadSessionAsync("known-session", TestContext.Current.CancellationToken);
        session.SessionId.Should().Be("known-session", "der Wiederholungsload nach einmaligem Verbrauch gelingt regulär");
        await session.DisposeAsync();
    }

    /// <summary>Die Verbrauchsverfolgung gilt über geteilte Backend-Instanzen hinweg (Factory-
    /// Semantik): Ein Fault, das eine erste Backend-Instanz ausgelöst hat, wirkt in einer zweiten
    /// Instanz mit demselben geteilten Zustand nicht erneut.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_FaultConsumption_SharedAcrossBackendInstances()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"backend\":{\"devin-acp\":{\"faults\":[\"communication-error\"]}}}");
        var sharedState = new RecordingOrchestrationAgentBackend.RecordingOrchestrationTestControlState();
        var first = CreateBackend(state: sharedState);
        var second = CreateBackend(state: sharedState);

        var firstSession = await StartSessionAsync(first);
        var fail = async () => await firstSession.SendPromptAndWaitTurnEndAsync("erster", TestContext.Current.CancellationToken);
        await fail.Should().ThrowAsync<InvalidOperationException>();
        await firstSession.DisposeAsync();

        await using var secondSession = await StartSessionAsync(second);
        await secondSession.SendPromptAndWaitTurnEndAsync("zweiter", TestContext.Current.CancellationToken);
        secondSession.DrainUpdates().Should().HaveCount(1, "der geteilte Verbrauchszustand verhindert eine zweite Injektion über Instanzgrenzen hinweg");
    }

    /// <summary>Parallel ausgelöste Kandidaten verbrauchen dasselbe Fault garantiert nur einmal —
    /// die atomare Verbrauchsoperation duldet keine doppelte Injektion unter Parallelität.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_FaultConsumption_IsAtomicUnderParallelism()
    {
        var state = new RecordingOrchestrationAgentBackend.RecordingOrchestrationTestControlState();
        var winners = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => state.TryConsumeFault("devin-acp", "communication-error"))));
        winners.Count(w => w).Should().Be(1);
    }

    // ---- Deterministische Zertifizierungsergebnisse über die Steuerdatei ------------------

    /// <summary>Die atomar aktualisierte Steuerdatei schaltet Zertifizierungsergebnisse
    /// deterministisch um: Derselbe laufende Dienst liest jeden Stand frisch — Erfolg,
    /// gesteuerter Fehlschlag mit Prüfpunkt und wieder Erfolg ohne neue Dienstinstanz.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_Certification_SwitchesDeterministically()
    {
        Directory.CreateDirectory(_root);
        var sut = new RecordingOrchestrationPluginCertificationService(RecordingPath, ControlPath);

        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"success\"}}}");
        (await sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken)).IsCertified.Should().BeTrue();

        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"failure\",\"reason\":\"gesteuerter Fehlschlag\",\"checkId\":\"controlled-check\"}}}");
        var failure = await sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken);
        failure.IsCertified.Should().BeFalse();
        failure.CheckId.Should().Be("controlled-check");
        failure.Reason.Should().Contain("gesteuerter Fehlschlag");

        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"success\"}}}");
        (await sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken)).IsCertified.Should().BeTrue();
    }

    // ---- Task 101: cancellation-echter manueller Zertifizierungs-Hold ---------------------

    /// <summary>Der manuelle Zertifizierungs-Hold ist cancellation-echt: CancelActiveProbe löst
    /// den probe-eigenen Token der geteilten Probe aus, die Probe endet kontrolliert ohne
    /// Ergebnis, schreibt certification-cancelled plugin=&lt;id&gt; und niemals ein certification-end.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_ManualCertificationHold_CancelActiveProbe_EndsWithoutResult()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"success\",\"manualHold\":true,\"release\":false}}}");
        var sut = new RecordingOrchestrationPluginCertificationService(RecordingPath, ControlPath);

        var probe = sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken);
        await WaitForAsync(
            () => File.Exists(RecordingPath) && File.ReadAllText(RecordingPath).Contains("certification-start plugin=devin-acp", StringComparison.Ordinal),
            "den Start der gehaltenen Probe");
        probe.IsCompleted.Should().BeFalse("die manuell gehaltene Probe wartet ohne Freigabe");

        sut.CancelActiveProbe();
        var act = async () => await probe;
        await act.Should().ThrowAsync<OperationCanceledException>("die explizite Probe-Kündigung endet die Probe kontrolliert ohne Ergebnis");

        var recording = File.ReadAllText(RecordingPath);
        recording.Should().Contain("certification-cancelled plugin=devin-acp");
        recording.Should().NotContain("certification-end", "ein Abbruch erzeugt niemals ein Ergebnis — weder positiv noch negativ");
    }

    /// <summary>Auch der Abbruch über den Aufrufer-Token endet die gehaltene Probe kontrolliert
    /// mit certification-cancelled und ohne certification-end; eine frische Probe danach läuft
    /// regulär zum gesteuerten Ergebnis.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_ManualCertificationHold_CallerCancellation_EndsWithoutResult()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"success\",\"manualHold\":true,\"release\":false}}}");
        var sut = new RecordingOrchestrationPluginCertificationService(RecordingPath, ControlPath);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = sut.ValidateAsync("devin-acp", cts.Token);
        await WaitForAsync(
            () => File.Exists(RecordingPath) && File.ReadAllText(RecordingPath).Contains("certification-start plugin=devin-acp", StringComparison.Ordinal),
            "den Start der gehaltenen Probe");

        cts.Cancel();
        var act = async () => await probe;
        await act.Should().ThrowAsync<OperationCanceledException>();
        File.ReadAllText(RecordingPath).Should().Contain("certification-cancelled plugin=devin-acp");

        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"success\",\"manualHold\":false}}}");
        (await sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken)).IsCertified.Should().BeTrue(
            "ein Abbruch wird weder positiv noch negativ zwischengespeichert — die nächste Probe läuft frisch");
    }

    /// <summary>Die manuell gehaltene Probe liest die Steuerdatei zyklisch neu: Schreibt der Test
    /// die Freigabe, endet die Probe mit dem dann aktuellen gesteuerten Ergebnis.</summary>
    [Fact]
    public async Task RecordingOrchestrationTestControl_ManualCertificationHold_ReleaseCompletesWithControlledResult()
    {
        Directory.CreateDirectory(_root);
        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"failure\",\"reason\":\"noch gehalten\",\"manualHold\":true,\"release\":false}}}");
        var sut = new RecordingOrchestrationPluginCertificationService(RecordingPath, ControlPath);

        var probe = sut.ValidateAsync("devin-acp", TestContext.Current.CancellationToken);
        await WaitForAsync(
            () => File.Exists(RecordingPath) && File.ReadAllText(RecordingPath).Contains("certification-start plugin=devin-acp", StringComparison.Ordinal),
            "den Start der gehaltenen Probe");

        RecordingOrchestrationTestControl.WriteAtomicText(ControlPath,
            "{\"certification\":{\"devin-acp\":{\"result\":\"success\",\"manualHold\":true,\"release\":true}}}");
        var result = await probe.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        result.IsCertified.Should().BeTrue("das Ergebnis folgt dem Stand bei Freigabe, nicht dem Startstand");
        File.ReadAllText(RecordingPath).Should().Contain("certification-end plugin=devin-acp result=success");
    }
}
