using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Integrative Shell-Tests der pluginneutralen Orchestrierungs-ACP-Schicht gegen den
/// deterministischen ACP-Testserver: Authentifizierungs-Metafluss und Timeout, generische
/// session/new-MCP-Injektion, verbindliche Mode-Validierung sowie automatisierte
/// Berechtigungsentscheidungen mit geheimnisfreier Zählung und Audit.</summary>
public sealed class OrchestratedAcpSessionShellTests
{
    /// <summary>Prüft StartAsync AuthenticateSerializesMetaApiKeyExactly.</summary>
    [Fact]
    public async Task StartAsync_AuthenticateSerializesMetaApiKeyExactly()
    {
        using var directories = new TemporaryTestDirectories();
        var secret = "orchestration-shell-test-api-key-7f3a";
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var authSpec = new OrchestrationPluginAuthSpec(true, "test-auth", "api_key", "Testquelle");
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, new Dictionary<string, string>
            {
                ["ACP_TEST_SCENARIO"] = "auth-required",
                ["ACP_TEST_REQUEST_LOG"] = requestLog,
                ["ACP_TEST_EXPECTED_API_KEY"] = secret,
            }),
            authSpec,
            secret,
            CancellationToken.None);

        var frames = File.ReadAllText(requestLog);
        frames.Should().Contain("\"method\":\"authenticate\"");
        frames.Should().Contain("\"methodId\":\"test-auth\"");
        frames.Should().Contain("\"_meta\":{\"api_key\":\"[expected-api-key]\"}");
        frames.Should().NotContain(secret, "der Beobachtungskanal selbst darf das Secret nicht erneut persistieren");
    }

    /// <summary>Prüft StartAsync AuthenticateHonoursConfiguredTimeout.</summary>
    [Fact]
    public async Task StartAsync_AuthenticateHonoursConfiguredTimeout()
    {
        using var directories = new TemporaryTestDirectories();
        var secret = "orchestration-shell-timeout-key";
        var authSpec = new OrchestrationPluginAuthSpec(true, "test-auth", "api_key", "Testquelle");
        var act = async () => await new OrchestratedAcpSessionFactory(TimeSpan.FromMilliseconds(250)).StartAsync(
            CreateServerStart(directories.WorkingDirectory, new Dictionary<string, string>
            {
                ["ACP_TEST_SCENARIO"] = "auth-required",
                ["ACP_TEST_AUTH_DELAY_MS"] = "2000",
            }),
            authSpec,
            secret,
            CancellationToken.None);

        var failure = await act.Should().ThrowAsync<InvalidOperationException>();
        failure.Which.Message.Should().Contain("authenticate");
        failure.Which.Message.Should().Contain("Zeitlimit");
    }

    /// <summary>Prüft NewSessionAsync SessionNewInjectionUsesEnvironmentReferenceWithoutSecretMaterial.</summary>
    [Fact]
    public async Task NewSessionAsync_SessionNewInjectionUsesEnvironmentReferenceWithoutSecretMaterial()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, new Dictionary<string, string>
            {
                ["ACP_TEST_SCENARIO"] = "no-permission",
                ["ACP_TEST_REQUEST_LOG"] = requestLog,
            }),
            OrchestrationPluginAuthSpec.None,
            null,
            new OrchestratedAcpMcpServerInjection("contract-server", "http://127.0.0.1:43111/mcp", "SWS_TEST_CONTRACT_TOKEN"),
            CancellationToken.None);

        await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None);

        var frames = File.ReadAllText(requestLog);
        frames.Should().Contain("\"method\":\"session/new\"");
        frames.Should().Contain("\"name\":\"contract-server\"");
        frames.Should().Contain("\"transport\":\"http\"");
        frames.Should().Contain("\"url\":\"http://127.0.0.1:43111/mcp\"");
        frames.Should().Contain("\"Authorization\":\"Bearer ${SWS_TEST_CONTRACT_TOKEN}\"");
        frames.Should().NotContain("Bearer actual-secret", "die Nutzlast darf nur die Umgebungsvariablenreferenz transportieren");
    }

    /// <summary>Prüft NewSessionAsync ValidatesAdvertisedSmartModeBeforeSetMode.</summary>
    [Fact]
    public async Task NewSessionAsync_ValidatesAdvertisedSmartModeBeforeSetMode()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, ModeEnvironment(requestLog, "accept-edits,smart,ask")),
            CancellationToken.None);

        await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");

        var frames = File.ReadAllText(requestLog);
        var newIndex = frames.IndexOf("\"method\":\"session/new\"", StringComparison.Ordinal);
        var setModeIndex = frames.IndexOf("\"method\":\"session/set_mode\"", StringComparison.Ordinal);
        newIndex.Should().BeGreaterThanOrEqualTo(0);
        setModeIndex.Should().BeGreaterThan(newIndex);
        frames.Should().Contain("\"modeId\":\"smart\"");
    }

    /// <summary>Prüft NewSessionAsync MissingSmartModeFailsClosedAndNeverSendsSetMode.</summary>
    [Fact]
    public async Task NewSessionAsync_MissingSmartModeFailsClosedAndNeverSendsSetMode()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, ModeEnvironment(requestLog, "accept-edits,bypass")),
            CancellationToken.None);

        var act = async () => await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*smart*availableModes*");
        File.ReadAllText(requestLog).Should().NotContain("\"method\":\"session/set_mode\"");
    }

    /// <summary>Prüft LoadSessionAsync ValidatesAndSetsSmartModeBeforeFirstFollowingPrompt.</summary>
    [Fact]
    public async Task LoadSessionAsync_ValidatesAndSetsSmartModeBeforeFirstFollowingPrompt()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_LOAD_MODES"] = "1";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        await session.LoadSessionAsync("persisted-session", directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");
        await session.PromptAsync("persisted-session", "erster fachlicher Prompt", CancellationToken.None);

        var frames = File.ReadAllText(requestLog);
        var loadIndex = frames.IndexOf("\"method\":\"session/load\"", StringComparison.Ordinal);
        var setModeIndex = frames.IndexOf("\"method\":\"session/set_mode\"", StringComparison.Ordinal);
        var promptIndex = frames.IndexOf("\"method\":\"session/prompt\"", StringComparison.Ordinal);
        loadIndex.Should().BeGreaterThanOrEqualTo(0);
        setModeIndex.Should().BeGreaterThan(loadIndex);
        promptIndex.Should().BeGreaterThan(setModeIndex, "kein fachlicher Prompt darf vor erfolgreichem smart-set_mode gesendet werden");
    }

    /// <summary>Prüft, dass eine abweichende current_mode_update-Bestätigung fail-closed verworfen wird.</summary>
    [Fact]
    public async Task NewSessionAsync_ModeUpdateDeviationFailsClosed()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_MODE_UPDATE_OVERRIDE"] = "accept-edits";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var act = async () => await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*current_mode_update*accept-edits*smart*");
        File.ReadAllText(requestLog).Should().NotContain("\"method\":\"session/prompt\"");
    }

    /// <summary>Prüft, dass session/load ohne erneut advertisierte Modi fail-closed verworfen wird.</summary>
    [Fact]
    public async Task LoadSessionAsync_WithoutAdvertisedModesFailsClosedAndNeverSendsSetMode()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        // ACP_TEST_LOAD_MODES bleibt bewusst aus: Der Testserver simuliert einen Agenten, der die
        // optionale Mode-Struktur in LoadSessionResponse nicht erneut liefert.
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var act = async () => await session.LoadSessionAsync("persisted-session", directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*session/load*smart*");
        File.ReadAllText(requestLog).Should().NotContain("\"method\":\"session/set_mode\"");
    }

    /// <summary>Prüft, dass eine abweichende Endmodus-Bestätigung nach session/load fail-closed
    /// verworfen wird und nie ein fachlicher Prompt in eine Session ohne smart-Nachweis gelangt.</summary>
    [Fact]
    public async Task OrchestratedAcpSession_SetModeAfterLoad_DeviationFailsClosedBeforeAnyPrompt()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_LOAD_MODES"] = "1";
        environment["ACP_TEST_MODE_UPDATE_OVERRIDE"] = "accept-edits";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var act = async () => await session.LoadSessionAsync("persisted-session", directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*accept-edits*smart*");
        var frames = File.ReadAllText(requestLog);
        frames.Should().Contain("\"method\":\"session/set_mode\"", "die Etablierung des Endmodus muss nach dem Load verbindlich versucht werden");
        frames.Should().NotContain("\"method\":\"session/prompt\"");
    }

    /// <summary>Prüft, dass eine Fehlerantwort des Agenten auf session/set_mode nach session/load
    /// fail-closed eskaliert, statt die Session ohne Endmodus-Nachweis fortzusetzen.</summary>
    [Fact]
    public async Task OrchestratedAcpSession_SetModeAfterLoad_ErrorResponseFailsClosedBeforeAnyPrompt()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_LOAD_MODES"] = "1";
        environment["ACP_TEST_SET_MODE_ERROR"] = "1";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var act = async () => await session.LoadSessionAsync("persisted-session", directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");

        await act.Should().ThrowAsync<Exception>();
        File.ReadAllText(requestLog).Should().NotContain("\"method\":\"session/prompt\"");
    }

    /// <summary>Prüft, dass ein hängendes session/set_mode nach session/load über das
    /// Abbrechen des Aufruf-Kontextes fail-closed endet und keine Session fortgesetzt wird.</summary>
    [Fact]
    public async Task OrchestratedAcpSession_SetModeAfterLoad_TimeoutFailsClosedBeforeAnyPrompt()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_LOAD_MODES"] = "1";
        environment["ACP_TEST_SET_MODE_DELAY_MS"] = "5000";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        var act = async () => await session.LoadSessionAsync("persisted-session", directories.WorkingDirectory, timeout.Token, requiredSessionModeId: "smart");

        await act.Should().ThrowAsync<OperationCanceledException>();
        File.ReadAllText(requestLog).Should().NotContain("\"method\":\"session/prompt\"");
    }

    /// <summary>Prüft, dass der Copilot-/pluginneutrale Pfad ohne verbindlichen Modus unverändert
    /// kein session/set_mode sendet: Ohne angeforderten Modus ist keine Etablierung nötig.</summary>
    [Fact]
    public async Task OrchestratedAcpSession_SetModeAfterLoad_ModelessPluginPathSendsNoSetMode()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_LOAD_MODES"] = "1";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var newResult = await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None);
        var sessionId = newResult.GetProperty("sessionId").GetString()!;
        await session.LoadSessionAsync(sessionId, directories.WorkingDirectory, CancellationToken.None);
        await session.PromptAsync(sessionId, "fachlicher Prompt ohne verbindlichen Modus", CancellationToken.None);

        var frames = File.ReadAllText(requestLog);
        frames.Should().NotContain("\"method\":\"session/set_mode\"", "der moduslose Pfad (Copilot) bleibt unverändert ohne set_mode");
        frames.Should().Contain("\"method\":\"session/prompt\"");
    }

    /// <summary>Regressionstest (a): Ein stale Default-mode_update aus der Setup-Phase (vor dem
    /// verbindlichen set_mode) darf nach erfolgreichem set_mode keine falsche fail-closed-Abweisung
    /// erzeugen — der erfolgreiche RPC ist die autoritative Baseline; der Prompt bleibt zulässig,
    /// auch wenn der Agent keine trailing Bestätigungsnotification sendet.</summary>
    [Fact]
    public async Task NewSessionAsync_StaleDefaultModeUpdateBeforeSetMode_DoesNotFailValidation()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_STARTUP_MODE_UPDATE"] = "accept-edits";
        environment["ACP_TEST_SUPPRESS_SET_MODE_UPDATE"] = "1";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var newResult = await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");
        var sessionId = newResult.GetProperty("sessionId").GetString()!;

        await session.PromptAsync(sessionId, "fachlicher Prompt nach stale Update", CancellationToken.None);

        var frames = File.ReadAllText(requestLog);
        frames.Should().Contain("\"method\":\"session/set_mode\"");
        frames.Should().Contain("\"method\":\"session/prompt\"", "die stale Vor-Baseline-Beobachtung darf den Prompt nicht verwerfen");
    }

    /// <summary>Regressionstest (b): Ein abweichendes current_mode_update nach der autoritativen
    /// set_mode-Baseline — hier der Moduswechsel mitten im ersten Turn — wird auch ohne
    /// Transcript-Entnahme erkannt und verhindert den nächsten Prompt fail-closed.</summary>
    [Fact]
    public async Task PromptAsync_PostBaselineModeDeviation_FailsClosedOnNextPrompt()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_TURN_MODE_UPDATE"] = "accept-edits";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var newResult = await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");
        var sessionId = newResult.GetProperty("sessionId").GetString()!;

        await session.PromptAsync(sessionId, "erster fachlicher Prompt", CancellationToken.None);

        var act = async () => await session.PromptAsync(sessionId, "zweiter fachlicher Prompt", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*current_mode_update*accept-edits*smart*");
    }

    /// <summary>Regressionstest: Ein abweichender Moduswechsel mitten im Turn wird mit allen
    /// anderen Turn-Updates zur Transcript-Persistierung entnommen (DrainUpdates); die Vor-Prompt-Validierung
    /// muss den nächsten Prompt dennoch fail-closed verweigern, weil der Beobachtungsstand drainfest ist.</summary>
    [Fact]
    public async Task PromptAsync_DrainedModeDeviation_FailsClosedOnNextPrompt()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        var environment = ModeEnvironment(requestLog, "accept-edits,smart,ask");
        environment["ACP_TEST_TURN_MODE_UPDATE"] = "accept-edits";
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, environment),
            CancellationToken.None);

        var newResult = await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None, requiredSessionModeId: "smart");
        var sessionId = newResult.GetProperty("sessionId").GetString()!;

        // Erster Turn: Die Modusabweichung entsteht erst während der Turn-Bearbeitung.
        await session.PromptAsync(sessionId, "erster fachlicher Prompt", CancellationToken.None);

        // Der Host entnimmt alle Turn-Updates zur Transcript-Persistierung — die drainbare
        // Anzeigeliste ist danach leer, der Modus-Beobachtungsstand muss es nicht sein.
        var drained = session.DrainUpdates();
        drained.Should().Contain(x => x.Kind == "current_mode_update", "die Abweichung wurde im Turn beobachtet und zur Anzeige entnommen");
        session.Updates.Should().BeEmpty("die drainbare Update-Liste ist nach der Entnahme leer");

        var act = async () => await session.PromptAsync(sessionId, "zweiter fachlicher Prompt", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*current_mode_update*accept-edits*smart*");
    }

    /// <summary>Die unbeaufsichtigte Orchestrierungshülle muss eine erkennbare Allow-Option
    /// automatisch auswählen, geheimnisfrei zählen und die Entscheidung als kuratiertes,
    /// drainbares Audit-Update bereitstellen.</summary>
    [Fact]
    public async Task PromptAsync_PermissionRequestIsAutoGrantedCountedAndAuditedSecretFree()
    {
        using var directories = new TemporaryTestDirectories();
        var requestLog = Path.Combine(directories.Root, "frames.ndjson");
        await using var session = await new OrchestratedAcpSessionFactory().StartAsync(
            CreateServerStart(directories.WorkingDirectory, new Dictionary<string, string>
            {
                ["ACP_TEST_SCENARIO"] = "permission",
                ["ACP_TEST_REQUEST_LOG"] = requestLog,
            }),
            CancellationToken.None);
        var newResult = await session.NewSessionAsync(directories.WorkingDirectory, CancellationToken.None);
        var sessionId = newResult.GetProperty("sessionId").GetString()!;

        await session.PromptAsync(sessionId, "bitte eine berechtigungspflichtige Aktion ausführen", CancellationToken.None);

        var diagnostics = session.PermissionDiagnostics;
        diagnostics.RequestCount.Should().Be(1);
        diagnostics.GrantedCount.Should().Be(1);
        diagnostics.CancelledCount.Should().Be(0);
        diagnostics.LastRequestUtc.Should().NotBeNull();
        typeof(OrchestratedAcpPermissionDiagnostics).GetProperties().Select(x => x.Name)
            .Should().Equal(
                new[] { "RequestCount", "GrantedCount", "CancelledCount", "LastRequestUtc" },
                "die Diagnose enthält bewusst keine Tooltitel, Parameter oder sonstige potenziell vertraulichen Inhalte");
        var audit = session.DrainUpdates().Should().ContainSingle(x => x.Kind == "host_permission_decision").Subject;
        audit.SessionId.Should().Be(sessionId);
        audit.IsReplay.Should().BeFalse();
        audit.IsHostGenerated.Should().BeTrue("nur die explizite Herkunftsmarkierung unterscheidet das hostseitige Audit von agentenkontrollierten Updates gleichen Kind-Strings");
        audit.TimestampUtc.Should().Be(diagnostics.LastRequestUtc);
        audit.RawUpdate.GetProperty("decision").GetString().Should().Be("granted");
        audit.RawUpdate.GetProperty("reason").GetString().Should().Be("unattended_session");
        audit.RawUpdate.GetProperty("optionId").GetString().Should().Be("allow_once");
        audit.RawUpdate.GetProperty("title").GetString().Should().Be("ACP_TEST_PERMISSION");
        audit.RawUpdate.GetRawText().Should().NotContain("reject_once", "nur die getroffene kuratierte Entscheidung wird in den Verlauf gestellt, nicht die rohe Optionsliste");
        var frames = File.ReadAllText(requestLog);
        frames.Should().Contain("\"outcome\":{\"outcome\":\"selected\",\"optionId\":\"allow_once\"}");
        frames.Should().NotContain("ACP_TEST_PERMISSION", "die geheimnisfreie Diagnose und der Transport sollen keine Berechtigungsparameter als Clientdiagnose spiegeln");
    }

    private static Dictionary<string, string> ModeEnvironment(string requestLog, string availableModes)
        => new()
        {
            ["ACP_TEST_SCENARIO"] = "no-permission",
            ["ACP_TEST_MODES"] = "1",
            ["ACP_TEST_AVAILABLE_MODES"] = availableModes,
            ["ACP_TEST_REQUEST_LOG"] = requestLog,
        };

    private static IsolatedAcpProcessStart CreateServerStart(string workingDirectory, IReadOnlyDictionary<string, string> environment)
        => IsolatedAcpProcessFactory.Create(new OrchestrationLaunchSpec(
            Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe"),
            [],
            workingDirectory,
            environment));

    private sealed class TemporaryTestDirectories : IDisposable
    {
        internal TemporaryTestDirectories()
        {
            Root = Path.Combine(Path.GetTempPath(), "sws-acp-shell-test-" + Guid.NewGuid().ToString("N"));
            WorkingDirectory = Path.Combine(Root, "work");
            Directory.CreateDirectory(WorkingDirectory);
        }

        internal string Root { get; }
        internal string WorkingDirectory { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
