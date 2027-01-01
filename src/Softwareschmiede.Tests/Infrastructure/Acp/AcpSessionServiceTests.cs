using FluentAssertions;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Tests.Infrastructure.Testing;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Integrationstests des ACP-Startpfads gegen den echten, deterministischen ACP-Testserver.</summary>
public sealed class AcpSessionServiceTests
{
    /// <summary>Der Start muss initialize und session/new ausführen und Agenteninformationen übernehmen.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_ExecutesInitializeAndSessionNew()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec(), transcriptSink: transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            result.Session.SessionId.Should().Be("acp-test-session-1");
            result.Session.AgentName.Should().Be("Devin CLI");
            result.Session.AgentVersion.Should().Be("3000.11.0");
            result.Session.ProtocolVersion.Should().Be(1);
            transcript.GetRecording().Entries.Should().Contain(e => e.MethodOrType == "initialize");
            transcript.GetRecording().Entries.Should().Contain(e => e.MethodOrType == "session/new");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Ein vom Plugin angeforderter Session-Modus muss unmittelbar nach dem Session-Setup
    /// protokollseitig aktiviert werden, bevor erste Prompts Berechtigungsabfragen auslösen können.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_RequestedSessionMode_SendsSessionSetModeAfterSessionNew()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var spec = CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_MODES"] = "1",
        })
        with
        { RequestedSessionModeId = "bypass" };

        var result = await service.StartAsync(Guid.NewGuid(), spec, transcriptSink: transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            var methods = transcript.GetRecording().Entries
                .Where(e => e.Direction == "out")
                .Select(e => e.MethodOrType)
                .ToArray();
            methods.Should().ContainInOrder("initialize", "session/new", "session/set_mode");
            transcript.GetRecording().Entries.Should().Contain(e =>
                e.Direction == "out"
                && e.MethodOrType == "session/set_mode"
                && e.Payload.Contains("\"modeId\":\"bypass\"", StringComparison.Ordinal));
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>session/load und ältere Agenten können die Modusliste im Setup-Ergebnis weglassen.
    /// Ein explizit vom Plugin angeforderter Modus wird dann trotzdem protokollseitig versucht; ein
    /// Agent ohne Mode-Unterstützung kann die Anfrage weiterhin sauber ablehnen.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_RequestedSessionModeWithoutAdvertisedModes_StillSendsSessionSetMode()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var spec = CreateSpec() with { RequestedSessionModeId = "bypass" };

        var result = await service.StartAsync(Guid.NewGuid(), spec, transcriptSink: transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            transcript.GetRecording().Entries.Should().Contain(e =>
                e.Direction == "out"
                && e.MethodOrType == "session/set_mode"
                && e.Payload.Contains("\"modeId\":\"bypass\"", StringComparison.Ordinal));
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Ein explizit angeforderter, aber nicht angebotener Modus darf nicht stillschweigend
    /// in einem anderen Autonomiegrad weiterlaufen.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_UnsupportedRequestedSessionMode_FailsWithDiagnostics()
    {
        var service = new AcpSessionService();
        var spec = CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_MODES"] = "1",
            // Der Testserver advertisiert produktiv inzwischen auch 'plan'; die Negativbedingung
            // dieses Tests muss daher explizit eine Menge ohne den angeforderten Modus steuern.
            ["ACP_TEST_AVAILABLE_MODES"] = "accept-edits,smart,ask,bypass",
        })
        with
        { RequestedSessionModeId = "plan" };

        var act = async () => await service.StartAsync(Guid.NewGuid(), spec, ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("[Acp-Diagnose]");
        assertion.Which.Message.Should().Contain("plan");
        assertion.Which.Message.Should().Contain("bypass");
    }

    /// <summary>Bei Capability und bekannter Session-ID muss session/load statt session/new verwendet werden.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_UsesSessionLoad_WhenCapabilityAndSessionIdPresent()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");

        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec(), "vorige-session", transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            result.Session.SessionId.Should().Be("vorige-session");
            transcript.GetRecording().Entries.Should().Contain(e => e.MethodOrType == "session/load");
            transcript.GetRecording().Entries.Should().NotContain(e => e.MethodOrType == "session/new");
            transcript.GetRecording().Entries.Where(e => e.Direction == "in" && e.MethodOrType == "response")
                .Should().NotContain(e => e.Payload.Contains("sessionId", StringComparison.Ordinal),
                    "ACP v1 sieht in der LoadSessionResponse keine sessionId vor");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Schlägt session/load mit einer veralteten ID fehl, muss der Handshake kontrolliert
    /// auf session/new zurückfallen statt den Start dauerhaft zu blockieren — persistierte IDs
    /// überleben Anwendungsneustarts und können remote längst gelöscht sein.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_SessionLoadFailure_FallsBackToSessionNew()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var spec = CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_LOAD_FAILURE"] = "1",
        });

        var result = await service.StartAsync(Guid.NewGuid(), spec, "veraltete-session", transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            result.Session.SessionId.Should().Be("acp-test-session-1");
            var methods = transcript.GetRecording().Entries
                .Where(e => e.Direction == "out")
                .Select(e => e.MethodOrType)
                .ToArray();
            methods.Should().ContainInOrder("session/load", "session/new");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Ein Protokoll-/Handshakefehler muss mit dem geforderten ACP-Diagnosemarker scheitern.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_HandshakeError_FailsWithAcpDiagnostics()
    {
        var service = new AcpSessionService();
        var act = async () => await service.StartAsync(Guid.NewGuid(), CreateSpec("handshake-error"), ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("[Acp-Diagnose]");
    }

    /// <summary>Ohne loadSession-Capability muss trotz bekannter Session-ID session/new verwendet werden.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_NoLoadCapability_FallsBackToSessionNew()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_LOAD_CAPABILITY"] = "false",
        }), "vorige-session", transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            transcript.GetRecording().Entries.Should().Contain(e => e.MethodOrType == "session/new");
            transcript.GetRecording().Entries.Should().NotContain(e => e.MethodOrType == "session/load");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Ohne bekannte Session-ID ist session/new auch bei vorhandener loadSession-Capability der einzig gültige Pfad.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_NoPreviousSessionId_FallsBackToSessionNew()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec(), previousSessionId: null, transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            transcript.GetRecording().Entries.Should().Contain(e => e.MethodOrType == "session/new");
            transcript.GetRecording().Entries.Should().NotContain(e => e.MethodOrType == "session/load");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Deklarierte authMethods allein dürfen keinen vorsorglichen authenticate-Handshake auslösen.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_AuthMethods_DoesNotAuthenticateBeforeSessionNew()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_AUTH"] = "1",
        }), transcriptSink: transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            var entries = transcript.GetRecording().Entries;
            entries.Where(e => e.Direction == "out").Should().NotContain(e => e.MethodOrType == "authenticate");
            entries.Where(e => e.Direction == "out").Select(e => e.MethodOrType).Should().ContainInOrder("initialize", "session/new");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Ein auth_required-Fehler von session/new muss zu authenticate und genau einem erneuten session/new führen.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_AuthRequired_AuthenticatesAndRetriesSessionNew()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec("auth-required"), transcriptSink: transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            result.Session.SessionId.Should().Be("acp-test-session-1");
            var methods = transcript.GetRecording().Entries
                .Where(e => e.Direction == "out")
                .Select(e => e.MethodOrType)
                .ToArray();
            methods.Should().ContainInOrder("initialize", "session/new", "authenticate", "session/new");
            methods.Count(method => method == "session/new").Should().Be(2);
            methods.Count(method => method == "authenticate").Should().Be(1);
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Eine langsame interaktive Anmeldung darf nicht am kurzen Timeout der technischen Handshake-Schritte scheitern.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_SlowAuthentication_IsNotLimitedByHandshakeTimeout()
    {
        var service = new AcpSessionService(null, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6));
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Test");
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec("auth-required", new Dictionary<string, string?>
        {
            ["ACP_TEST_AUTH_DELAY_MS"] = "2500",
        }), transcriptSink: transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            result.Session.SessionId.Should().Be("acp-test-session-1");
            transcript.GetRecording().Entries.Where(e => e.Direction == "out").Select(e => e.MethodOrType)
                .Should().ContainInOrder("initialize", "session/new", "authenticate", "session/new");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Eine nicht abgeschlossene interaktive Anmeldung muss nach dem eigenen Auth-Timeout diagnostiziert scheitern.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_AuthenticationTimeout_FailsWithDiagnostics()
    {
        var service = new AcpSessionService(null, null, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(500));
        var act = async () => await service.StartAsync(Guid.NewGuid(), CreateSpec("auth-required", new Dictionary<string, string?>
        {
            ["ACP_TEST_AUTH_DELAY_MS"] = "1500",
        }), ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("[Acp-Diagnose]");
        assertion.Which.Message.Should().Contain("authenticate");
        assertion.Which.Message.Should().Contain("Zeitlimit");
        assertion.Which.Message.Should().Contain("interaktive Anmeldung");
    }

    /// <summary>Eine nicht unterstützte Protokollversion muss den Start diagnostiziert ablehnen.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_ProtocolVersionMismatch_FailsWithDiagnostics()
    {
        var service = new AcpSessionService();
        var act = async () => await service.StartAsync(Guid.NewGuid(), CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_PROTOCOL_VERSION"] = "999",
        }), ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("[Acp-Diagnose]");
        assertion.Which.Message.Should().Contain("Nicht unterstützte ACP-Protokollversion 999");
    }

    /// <summary>Ein Prozessende während des Handshakes muss als diagnostizierter Startfehler statt als Hänger sichtbar werden.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_ProcessExitsDuringHandshake_FailsWithDiagnostics()
    {
        var service = new AcpSessionService();
        var act = async () => await service.StartAsync(Guid.NewGuid(), CreateSpec("exit"), ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("[Acp-Diagnose]");
        assertion.Which.Message.Should().Contain("Agentenprozess");
    }

    /// <summary>stderr des Agenten muss in der Startdiagnose enthalten sein.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_Stderr_IsIncludedInDiagnostics()
    {
        var service = new AcpSessionService();
        var act = async () => await service.StartAsync(Guid.NewGuid(), CreateSpec("stderr-exit"), ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("[Acp-Diagnose]");
        assertion.Which.Message.Should().Contain("ACP_TEST_STDERR_DETAIL");
    }

    /// <summary>Regression: Der erste Frame auf dem stdin-Wire des Agenten darf keine UTF-8-BOM tragen.
    /// Encoding.UTF8 als StandardInputEncoding schreibt seine Preamble in die Pipe, sobald der
    /// StandardInput-StreamWriter angefasst wird — strikte NDJSON-Parser (Devin CLI, Rust) verwerfen
    /// den initialize-Frame dann als Parse-Error und der Handshake läuft ins Timeout. Der Testserver
    /// prüft im Strict-Modus die ersten Bytes roh und beendet sich bei einer BOM mit Exitcode 5,
    /// sodass der Start hier fehlschlagen müsste.</summary>
    [OsInterfaceFact]
    public async Task StartAsync_WritesNoUtf8BomToAgentStdin()
    {
        var service = new AcpSessionService();
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_STRICT_BOM"] = "1",
        }), ct: TestContext.Current.CancellationToken);

        try
        {
            result.Session.SessionId.Should().Be("acp-test-session-1");
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Reale Prozessabnahme des Auto-Response-Pfads: Gegen den echten stdin/stdout-ACP-Testserver
    /// muss eine unbeaufsichtigte exit_plan_mode-Berechtigung ohne UI-Subscriber mit selected/allow_once
    /// beantwortet werden, der Turn zu Ende laufen und die Entscheidung im geordneten Eventlog auditiert sein.</summary>
    [OsInterfaceFact]
    public async Task SendPrompt_UnattendedExitPlanModePermission_AutoGrantsAllowOnceAgainstRealServer()
    {
        var service = new AcpSessionService();
        var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Permission-Auto-Response");
        var result = await service.StartAsync(Guid.NewGuid(), CreateSpec("permission"), transcriptSink: transcript, ct: TestContext.Current.CancellationToken);

        try
        {
            var session = result.Session;
            await session.SendPromptAsync("Bitte exit_plan_mode abschließen", TestContext.Current.CancellationToken)
                .TurnCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            session.PendingInteractions.Should().BeEmpty();
            transcript.GetRecording().Entries.Should().Contain(e =>
                e.Direction == "out"
                && e.MethodOrType == "session/request_permission.response"
                && e.Payload.Contains("\"outcome\":\"selected\"", StringComparison.Ordinal)
                && e.Payload.Contains("\"optionId\":\"allow_once\"", StringComparison.Ordinal));
            var audit = session.EventLog.Should().Contain(e =>
                e.Kind == AcpSessionEventKind.Notice
                && e.Text!.Contains("automatisch erteilt", StringComparison.Ordinal)
                && e.Text.Contains("exit_plan_mode", StringComparison.Ordinal)
                && e.Text.Contains("Einmal erlauben", StringComparison.Ordinal)).Subject;
            audit.TimestampUtc.Should().NotBe(default);
        }
        finally
        {
            KillAndDispose(result);
        }
    }

    /// <summary>Ende-zu-Ende-Beweis der vertragsseitigen Busy-Ablehnung gegen den echten Testserver:
    /// Ein zweiter direkter session/prompt-Versuch während eines in-flight Busy-Turns wird vor dem ersten
    /// Transportbyte abgelehnt — der Server sieht den abgelehnten Prompt niemals (Beobachtungskanal
    /// ACP_TEST_PROMPT_LOG), das lokale Echo und die Pending-Verwaltung bleiben konsistent, und nach dem
    /// Turn-Ende ist ein erneuter Prompt wieder zulässig.</summary>
    [OsInterfaceFact]
    public async Task SendPrompt_WhileBusyTurnInFlight_RejectedBeforeTransport_ServerNeverSeesIt()
    {
        var promptLogPath = Path.Combine(Path.GetTempPath(), $"acp-promptlog-{Guid.NewGuid():N}.txt");
        var service = new AcpSessionService();
        var spec = CreateSpec(extraEnvironment: new Dictionary<string, string?>
        {
            ["ACP_TEST_PROMPT_LOG"] = promptLogPath,
        });

        var result = await service.StartAsync(Guid.NewGuid(), spec, ct: TestContext.Current.CancellationToken);

        try
        {
            var session = result.Session;
            var first = session.SendPromptAsync("ACP_TEST_BUSY: Integrationstest", TestContext.Current.CancellationToken);
            await first.Handover.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            session.IsTurnInFlight.Should().BeTrue("der Busy-Turn des Testservers hält den Turn ~2,5s offen");

            var act = () => session.SendPromptAsync("DarfDenServerNieErreichen", TestContext.Current.CancellationToken);

            act.Should().Throw<InvalidOperationException>()
                .WithMessage("*vorherigen Prompt*", "die Ablehnung muss synchron vor jedem Transport erfolgen");

            await first.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            var logLines = File.ReadAllLines(promptLogPath);
            logLines.Should().ContainSingle(l => l.Contains("ACP_TEST_BUSY: Integrationstest", StringComparison.Ordinal),
                "der erste Prompt muss den Server genau einmal erreicht haben");
            logLines.Should().NotContain(l => l.Contains("DarfDenServerNieErreichen", StringComparison.Ordinal),
                "die vor dem Transport abgelehnte Überlappung darf niemals als session/prompt-Frame beim Server ankommen");

            session.EventLog.Count(e => e.Kind == AcpSessionEventKind.UserMessage && e.Text == "DarfDenServerNieErreichen")
                .Should().Be(0, "die Ablehnung erfolgt vor dem lokalen Echo — _pendingUserEcho bleibt konsistent");
            session.PendingInteractions.Should().BeEmpty();
            session.IsTurnInFlight.Should().BeFalse("nach dem Turn-Ende ist kein Turn mehr in-flight");

            var second = session.SendPromptAsync("NachrichtNachTurnEnde", TestContext.Current.CancellationToken);
            await second.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            File.ReadAllLines(promptLogPath).Should().Contain(l => l.Contains("NachrichtNachTurnEnde", StringComparison.Ordinal),
                "nach dem Turn-Ende muss ein erneuter Prompt den Server wieder erreichen");
        }
        finally
        {
            KillAndDispose(result);
            try
            {
                if (File.Exists(promptLogPath))
                    File.Delete(promptLogPath);
            }
            catch (Exception)
            {
                // Temporärer Beobachtungskanal — ein verbleibender Rest ist unkritisch.
            }
        }
    }

    /// <summary>Eine fehlende Executable muss vor dem Prozessstart mit ACP-Diagnosemarker scheitern.</summary>
    [Fact]
    public async Task ExecutableNotFound_ThrowsWithAcpMarker()
    {
        var service = new AcpSessionService();
        var spec = CreateSpec() with { FileName = Path.Combine(Path.GetTempPath(), "definitely-missing-acp-agent.exe") };
        var act = async () => await service.StartAsync(Guid.NewGuid(), spec, ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("[Acp-Diagnose]");
        assertion.Which.Message.Should().Contain("nicht startbar");
    }

    private static AcpSessionSpec CreateSpec(string scenario = "no-permission", IReadOnlyDictionary<string, string?>? extraEnvironment = null)
    {
        var environment = new Dictionary<string, string?> { ["ACP_TEST_SCENARIO"] = scenario };
        if (extraEnvironment is not null)
        {
            foreach (var entry in extraEnvironment)
                environment[entry.Key] = entry.Value;
        }
        return new()
        {
            FileName = LocateTestServer(),
            Arguments = string.Empty,
            WorkingDirectory = Path.GetTempPath(),
            PluginName = "ACP-Testserver",
            EnvironmentVariables = environment,
        };
    }

    private static string LocateTestServer()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Softwareschmiede.slnx")))
            directory = directory.Parent;
        directory.Should().NotBeNull("der Test muss innerhalb des Repository-Ausgabepfads laufen");
        var path = Path.Combine(directory!.FullName, "src", "Softwareschmiede.AcpTestServer", "bin", "Debug", "net11.0",
            OperatingSystem.IsWindows() ? "Softwareschmiede.AcpTestServer.exe" : "Softwareschmiede.AcpTestServer");
        File.Exists(path).Should().BeTrue("der ACP-Testserver muss vor den Integrationstests gebaut worden sein: {0}", path);
        return path;
    }

    private static void KillAndDispose(AcpSessionStartResult result)
    {
        try
        {
            if (!result.Process.HasExited)
                result.Process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
        }
        finally
        {
            result.Session.Dispose();
        }
    }
}
