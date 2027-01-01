using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Integrationsnachweise des produktiven Devin-Backends gegen den deterministischen
/// ACP-Testserver und den echten internen Loopback-MCP-Server: Secret-Fluss, Fingerprint und
/// sofortige Token-Widerrufe werden end-to-end statt nur über Fakes geprüft.</summary>
public sealed class DevinOrchestrationBackendIntegrationTests
{
    /// <summary>Ein erfolgreicher Start authentifiziert secretfrei, schreibt den Fingerprint erst nach session/new und macht das Bearer-Token beim Sessionende loopback-nachweisbar ungültig.</summary>
    [Fact]
    public async Task DevinBackend_StartNewAndDispose_RedactsSecretsWritesFingerprintAndRevokesBearerToken()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var directories = new TemporaryTestDirectories();
        const string apiKey = "devin-backend-integration-api-key-9f27";
        var credentialEnvironment = CreateControlledDevinCredential(directories, apiKey);
        var executable = CopyAcpTestServerAsDevinExecutable(directories.Root);
        var requestLog = Path.Combine(directories.Root, "acp-requests.ndjson");
        var capturingMcp = new CapturingMcpServer(harness.McpServer);
        var backend = CreateBackend(capturingMcp, executable, credentialEnvironment, requestLog);
        var launch = new OrchestrationAgentProcessLaunch(
            harness.ProjectId,
            "Kontrollierter Integrationstest-Systemprompt.",
            "devin-backend-integration-" + Guid.NewGuid().ToString("N"),
            harness.SessionRootPath);

        var session = await backend.StartAsync(launch, TestContext.Current.CancellationToken);
        capturingMcp.LastAccess.Should().NotBeNull();
        var inventorySummary = ((IOrchestrationUserToolingInventoryDiagnostics)backend).UserToolingInventorySummary;
        inventorySummary.Should().NotBeNullOrWhiteSpace();
        inventorySummary.Should().Contain("Devin-Konfigurationsdateien");
        var access = capturingMcp.LastAccess!;
        inventorySummary.Should().NotContain(access.BearerToken);
        inventorySummary.Should().NotContain(apiKey);
        try
        {
            using (var http = new HttpClient())
            {
                var active = await PostDiscoverAsync(http, access.EndpointUrl, access.BearerToken, TestContext.Current.CancellationToken);
                active.StatusCode.Should().Be(HttpStatusCode.OK, "das frische sessiongebundene Token muss vor dem Ende gültig sein");
            }

            var sessionId = await session.StartNewSessionAsync(TestContext.Current.CancellationToken);
            sessionId.Should().Be("acp-test-session-1");

            var fingerprintPath = Path.Combine(harness.SessionRootPath, "home", "AppData", "Roaming", "devin", "agent-fingerprint.json");
            File.Exists(fingerprintPath).Should().BeTrue("der Fingerprint wird erst nach erfolgreichem session/new persistiert");
            DevinAgentFingerprintStore.MatchesCurrentExecutable(DevinAgentFingerprintStore.TryRead(fingerprintPath), executable).Should().BeTrue();

            var frames = File.ReadAllText(requestLog);
            frames.Should().Contain("\"method\":\"authenticate\"");
            frames.Should().Contain("[expected-api-key]");
            frames.Should().NotContain(apiKey);
            frames.Should().NotContain(access.BearerToken);
            File.ReadAllText(Path.Combine(harness.SessionRootPath, "home", "AppData", "Roaming", "devin", "mcp_config.json"))
                .Should().NotContain(access.BearerToken)
                .And.NotContain(apiKey);
        }
        finally
        {
            await session.DisposeAsync();
        }

        using (var http = new HttpClient())
        {
            var revoked = await PostDiscoverAsync(http, access.EndpointUrl, access.BearerToken, TestContext.Current.CancellationToken);
            revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            var body = await revoked.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            body.Should().Contain("TOKEN_REVOKED");
        }

        // Recovery nach einer Executable-Änderung: Der persistierte Fingerprint ist dann nicht
        // mehr vertrauenswürdig; session/load wird fail-closed unterdrückt, damit der Host den
        // kontrollierten Neuaufbau wählt statt eine inkompatible Historie zu laden.
        using (var stream = new FileStream(executable, FileMode.Append, FileAccess.Write, FileShare.None))
            stream.WriteByte(0x7F);
        var restartCapturingMcp = new CapturingMcpServer(harness.McpServer);
        var restartBackend = CreateBackend(restartCapturingMcp, executable, credentialEnvironment, requestLog);
        // Produktionsgetreu erhält jeder Sessionstart einen frischen Sessionzugang-Schlüssel
        // (der Host vergibt je Start eine neue Guid); der widerrufene Schlüssel des Erststarts
        // darf niemals erneut registriert werden.
        var restartLaunch = new OrchestrationAgentProcessLaunch(
            launch.ProjectId,
            launch.SystemPromptMarkdown,
            "devin-backend-integration-restart-" + Guid.NewGuid().ToString("N"),
            launch.SessionRootPath);
        var restartSession = await restartBackend.StartAsync(restartLaunch, TestContext.Current.CancellationToken);
        try
        {
            var load = async () => await restartSession.LoadSessionAsync(session.SessionId ?? "acp-test-session-1", TestContext.Current.CancellationToken);
            await load.Should().ThrowAsync<OrchestrationSessionLoadException>().WithMessage("*Fingerprint*CLI-Update*");
            File.ReadAllText(requestLog).Should().NotContain("\"method\":\"session/load\"");
        }
        finally
        {
            await restartSession.DisposeAsync();
        }
    }

    /// <summary>Eine Namensraumkollision der host-benutzerbezogenen MCP-Konfiguration stoppt den Start fail-closed; das bereits erzeugte Token wird trotzdem sofort widerrufen.</summary>
    [Fact]
    public async Task DevinBackend_UserToolingCollision_FailsClosedAndRevokesStartupToken()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var directories = new TemporaryTestDirectories();
        const string apiKey = "devin-backend-integration-api-key-9f27";
        var credentialEnvironment = CreateControlledDevinCredential(directories, apiKey);
        var hostDevinConfig = Path.Combine(directories.Root, "host-appdata", "devin");
        File.WriteAllText(Path.Combine(hostDevinConfig, "mcp_config.json"), """
        {
          "mcpServers": { "softwareschmiede": { "url": "http://foreign.invalid" } }
        }
        """);
        var executable = CopyAcpTestServerAsDevinExecutable(directories.Root);
        var capturingMcp = new CapturingMcpServer(harness.McpServer);
        var backend = CreateBackend(capturingMcp, executable, credentialEnvironment, Path.Combine(directories.Root, "unused-acp-requests.ndjson"));
        var launch = new OrchestrationAgentProcessLaunch(
            harness.ProjectId,
            "Kontrollierter Integrationstest-Systemprompt.",
            "devin-backend-collision-" + Guid.NewGuid().ToString("N"),
            harness.SessionRootPath);

        var act = async () => await backend.StartAsync(launch, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Namensraum*fail-closed*");
        capturingMcp.LastAccess.Should().NotBeNull("das Token wird vor der Inventarisierung erzeugt und muss im Fehlerpfad zurückgerufen werden");
        using var http = new HttpClient();
        var revoked = await PostDiscoverAsync(http, capturingMcp.LastAccess!.EndpointUrl, capturingMcp.LastAccess.BearerToken, TestContext.Current.CancellationToken);
        revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Eine nicht parsebare host-benutzerbezogene MCP-Konfiguration ist keine nachweisbar
    /// leere Inventarmenge — sie könnte gerade die Namenskollision enthalten: Der Start wird
    /// fail-closed verweigert, die Inventardiagnose bleibt geheimnisfrei und das Startup-Token wird widerrufen.</summary>
    [Fact]
    public async Task DevinBackend_UnparseableUserToolingConfig_FailsClosedWithSecretFreeDiagnostics()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var directories = new TemporaryTestDirectories();
        const string apiKey = "devin-backend-integration-api-key-9f27";
        var credentialEnvironment = CreateControlledDevinCredential(directories, apiKey);
        var hostDevinConfig = Path.Combine(directories.Root, "host-appdata", "devin");
        File.WriteAllText(Path.Combine(hostDevinConfig, "mcp_config.json"), "{ nicht parsebarer json-inhalt secret-in-file");
        var executable = CopyAcpTestServerAsDevinExecutable(directories.Root);
        var capturingMcp = new CapturingMcpServer(harness.McpServer);
        var backend = CreateBackend(capturingMcp, executable, credentialEnvironment, Path.Combine(directories.Root, "unused-acp-requests.ndjson"));
        var launch = new OrchestrationAgentProcessLaunch(
            harness.ProjectId,
            "Kontrollierter Integrationstest-Systemprompt.",
            "devin-backend-unreadable-" + Guid.NewGuid().ToString("N"),
            harness.SessionRootPath);

        var act = async () => await backend.StartAsync(launch, TestContext.Current.CancellationToken);

        var failure = await act.Should().ThrowAsync<InvalidOperationException>();
        failure.Which.Message.Should().Contain("nicht lesbare oder fehlerhafte Konfigurationsdateien");
        failure.Which.Message.Should().NotContain(apiKey, "die Fehlermeldung ist geheimnisfrei");
        failure.Which.Message.Should().NotContain("secret-in-file", "Dateiinhalte gehören nicht in die Fehlermeldung");
        var inventorySummary = ((IOrchestrationUserToolingInventoryDiagnostics)backend).UserToolingInventorySummary;
        inventorySummary.Should().NotBeNullOrWhiteSpace("die sichtbare Inventarzeile berichtet den Lesefehler verständlich");
        inventorySummary.Should().Contain("konnten nicht gelesen werden");
        inventorySummary.Should().NotContain(apiKey);
        using var http = new HttpClient();
        var revoked = await PostDiscoverAsync(http, capturingMcp.LastAccess!.EndpointUrl, capturingMcp.LastAccess.BearerToken, TestContext.Current.CancellationToken);
        revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Test 104 (Backend-Kette): Eine Endmodus-Abweichung nach session/load — etwa ein
    /// nach einem CLI-Update defekter Agentenstand — wird fail-closed als OrchestrationSessionLoadException
    /// eskaliert, damit der Host den kontrollierten Neuaufbau wählt; niemals wird eine Session ohne
    /// smart-Nachweis fachlich fortgesetzt.</summary>
    [Fact]
    public async Task DevinBackend_ModeDeviationAfterLoad_WrapsAsLoadExceptionForControlledRebuild()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var directories = new TemporaryTestDirectories();
        const string apiKey = "devin-backend-integration-api-key-9f27";
        var credentialEnvironment = CreateControlledDevinCredential(directories, apiKey);
        var executable = CopyAcpTestServerAsDevinExecutable(directories.Root);
        var requestLog = Path.Combine(directories.Root, "acp-requests.ndjson");
        var launch = new OrchestrationAgentProcessLaunch(
            harness.ProjectId,
            "Kontrollierter Integrationstest-Systemprompt.",
            "devin-backend-mode-load-" + Guid.NewGuid().ToString("N"),
            harness.SessionRootPath);

        // Erststand: intakter Agent — session/new etabliert smart und schreibt den Fingerprint.
        var firstCapturingMcp = new CapturingMcpServer(harness.McpServer);
        var firstBackend = CreateBackend(firstCapturingMcp, executable, credentialEnvironment, requestLog);
        var firstSession = await firstBackend.StartAsync(launch, TestContext.Current.CancellationToken);
        string sessionId;
        try
        {
            sessionId = await firstSession.StartNewSessionAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            await firstSession.DisposeAsync();
        }

        // Zweitstand desselben sessionroot: Der nun defekte Agent bestätigt nach session/set_mode
        // einen abweichenden Endmodus. Der Load muss fail-closed als LoadException eskalieren.
        var secondCapturingMcp = new CapturingMcpServer(harness.McpServer);
        var secondBackend = CreateBackend(secondCapturingMcp, executable, credentialEnvironment, requestLog,
            new Dictionary<string, string>
            {
                ["ACP_TEST_LOAD_MODES"] = "1",
                ["ACP_TEST_MODE_UPDATE_OVERRIDE"] = "accept-edits",
            });
        // Produktionsgetreu erhält auch der Zweitstart einen frischen Sessionzugang-Schlüssel —
        // der Schlüssel des Erststarts wurde mit dessen Ende widerrufen und ist nicht mehr registrierbar.
        var secondLaunch = new OrchestrationAgentProcessLaunch(
            launch.ProjectId,
            launch.SystemPromptMarkdown,
            "devin-backend-mode-load-second-" + Guid.NewGuid().ToString("N"),
            launch.SessionRootPath);
        var secondSession = await secondBackend.StartAsync(secondLaunch, TestContext.Current.CancellationToken);
        try
        {
            var load = async () => await secondSession.LoadSessionAsync(sessionId, TestContext.Current.CancellationToken);
            var failure = await load.Should().ThrowAsync<OrchestrationSessionLoadException>();
            failure.Which.Message.Should().Contain("nicht ladbar oder der verbindliche Modus kann nicht etabliert werden");
            failure.Which.Message.Should().Contain("accept-edits", "die abweichende Endmodus-Meldung bleibt secretfrei in der Ursache erkennbar");
            File.ReadAllText(requestLog).Should().NotContain("\"method\":\"session/prompt\"",
                "niemals gelangt ein fachlicher Prompt in eine Session ohne smart-Nachweis");
        }
        finally
        {
            await secondSession.DisposeAsync();
        }
    }

    /// <summary>Lokale Praxisabnahme des Prompt-Vertrags gegen den deterministischen ACP-Testserver:
    /// Das anwenderhoheitliche Regelwerk wird im real geschriebenen Devin-Profil und im transportierten
    /// Initialprompt nachgewiesen; die Skill-Quelle liegt als Datei-Snapshot im isolierten Home; und die
    /// im Regelwerk enthaltene vertragliche Werkzeuganweisung führt in der CLI-Simulation zu einem
    /// beobachtbaren MCP-Werkzeugaufruf. Das ersetzt keine externe Restverifikation der echten CLI,
    /// prüft aber die vollständige lokale Produktkette statt nur statischer Textbausteine.</summary>
    [Fact]
    public async Task DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndTransportsContractInstruction()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var directories = new TemporaryTestDirectories();
        const string apiKey = "devin-backend-integration-api-key-9f27";
        var credentialEnvironment = CreateControlledDevinCredential(directories, apiKey);
        var executable = CopyAcpTestServerAsDevinExecutable(directories.Root);
        var requestLog = Path.Combine(directories.Root, "acp-requests.ndjson");
        var promptLog = Path.Combine(directories.Root, "acp-prompts.log");
        var mcpLog = Path.Combine(directories.Root, "acp-mcp.log");
        var sourceSkill = directories.CreateDirectory("source-skill");
        File.WriteAllText(Path.Combine(sourceSkill, "SKILL.md"), "# Lokaler Orchestrierungs-Testskill\nDiese Datei ist der Quell-Snapshot.");
        File.WriteAllText(Path.Combine(directories.Root, "acp-testserver-behavior.json"),
            "{\"mcpClient\":true,\"contractBehavior\":\"call\",\"mcpHandshake\":\"legacy\",\"promptLog\":\"" + promptLog.Replace('\\', '/') + "\",\"mcpLog\":\"" + mcpLog.Replace('\\', '/') + "\"}");
        var capturingMcp = new CapturingMcpServer(harness.McpServer);
        var backend = CreateBackend(capturingMcp, executable, credentialEnvironment, requestLog, skillSourceDirectoryOverride: sourceSkill);
        const string globalToken = "GLOBAL-BEFOLGUNGSTOKEN-6A41";
        const string projectToken = "PROJEKT-BEFOLGUNGSTOKEN-9C27";
        var globalPrompt = "Verwende bei SCM-Ereignissen den Skill softwareschmiede-scm-events. Nachweis: " + globalToken;
        var projectPrompt = "Behandle das erste Ereignis durch genau einen Aufruf von mcp__softwareschmiede__list_project_events ohne Argumente. Nachweis: " + projectToken;
        var launch = new OrchestrationAgentProcessLaunch(
            harness.ProjectId,
            OrchestrationPromptComposer.BuildSessionSystemPrompt(globalPrompt, projectPrompt),
            "devin-prompt-contract-" + Guid.NewGuid().ToString("N"),
            harness.SessionRootPath);

        var session = await backend.StartAsync(launch, TestContext.Current.CancellationToken);
        try
        {
            var devinConfig = Path.Combine(harness.SessionRootPath, "home", "AppData", "Roaming", "devin");
            var agents = File.ReadAllText(Path.Combine(devinConfig, "AGENTS.md"));
            agents.Should().Contain(globalToken).And.Contain(projectToken);
            agents.Should().Contain("Anwenderhoheitliches Orchestrierungsregelwerk");
            File.Exists(Path.Combine(devinConfig, "skills", OrchestrationSkillBridge.CanonicalSkillName, "SKILL.md"))
                .Should().BeTrue("der deklarierte Skill liegt als Snapshot im isolierten Devin-Home");

            await session.StartNewSessionAsync(TestContext.Current.CancellationToken);
            var initialPrompt = OrchestrationPromptComposer.BuildInitialPrompt(false, false, globalPrompt, projectPrompt);
            await session.SendPromptAndWaitTurnEndAsync(initialPrompt, TestContext.Current.CancellationToken);

            var transportedPrompts = File.ReadAllText(promptLog);
            transportedPrompts.Should().Contain(globalToken).And.Contain(projectToken);
            var observedMcp = File.ReadAllText(mcpLog);
            observedMcp.Should().Contain("\"method\":\"tools/call\"", "die Simulation hat die Regelwerkanweisung tatsächlich als Werkzeugnutzung befolgt");
            observedMcp.Should().Contain("\"name\":\"list_project_events\"");
        }
        finally
        {
            await session.DisposeAsync();
        }
    }

    private static DevinOrchestrationAgentBackend CreateBackend(
        CapturingMcpServer mcpServer,
        string executable,
        Func<string, string?> controlledEnvironment,
        string requestLog,
        IReadOnlyDictionary<string, string>? environmentOverrides = null,
        string? skillSourceDirectoryOverride = null)
    {
        var additionalEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ACP_TEST_SCENARIO"] = "auth-required",
            ["ACP_TEST_EXPECTED_API_KEY"] = "devin-backend-integration-api-key-9f27",
            ["ACP_TEST_AUTH_METHOD_ID"] = "devin-browser",
            ["ACP_TEST_REQUEST_LOG"] = requestLog,
            ["ACP_TEST_MODES"] = "1",
            ["ACP_TEST_AVAILABLE_MODES"] = "accept-edits,smart,ask",
        };
        if (environmentOverrides is not null)
        {
            foreach (var pair in environmentOverrides)
                additionalEnvironment[pair.Key] = pair.Value;
        }
        return new DevinOrchestrationAgentBackend(
            mcpServer,
            NullLogger<DevinOrchestrationAgentBackend>.Instance,
            new DevinCredentialProvider(controlledEnvironment),
            new DevinUserToolingInventoryScanner(controlledEnvironment),
            additionalEnvironment,
            executable,
            skillSourceDirectoryOverride: skillSourceDirectoryOverride);
    }

    private static Func<string, string?> CreateControlledDevinCredential(TemporaryTestDirectories directories, string apiKey)
    {
        var appData = directories.CreateDirectory("host-appdata");
        var home = directories.CreateDirectory("host-home");
        var devin = Path.Combine(appData, "devin");
        Directory.CreateDirectory(devin);
        File.WriteAllText(Path.Combine(devin, "credentials.toml"), "windsurf_api_key = \"" + apiKey + "\"\n");
        return key => key switch
        {
            "APPDATA" => appData,
            "USERPROFILE" => home,
            "HOME" => home,
            _ => null,
        };
    }

    private static string CopyAcpTestServerAsDevinExecutable(string targetDirectory)
    {
        foreach (var source in Directory.EnumerateFiles(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.*"))
        {
            File.Copy(source, Path.Combine(targetDirectory, Path.GetFileName(source)), overwrite: true);
        }
        var target = Path.Combine(targetDirectory, "devin.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe"), target, overwrite: true);
        return target;
    }

    private static async Task<HttpResponseMessage> PostDiscoverAsync(HttpClient http, string endpointUrl, string bearerToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpointUrl)
        {
            Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"server/discover\",\"params\":{}}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return await http.SendAsync(request, ct);
    }

    private sealed class CapturingMcpServer(IOrchestrationMcpServer inner) : IOrchestrationMcpServer
    {
        public OrchestrationMcpSessionAccess? LastAccess { get; private set; }
        public string EndpointUrl => inner.EndpointUrl;

        public async Task<OrchestrationMcpSessionAccess> StartSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default, bool userPromptOnly = false)
        {
            LastAccess = await inner.StartSessionAsync(projectId, sessionId, ct, userPromptOnly);
            return LastAccess;
        }

        public Task EndSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default)
            => inner.EndSessionAsync(projectId, sessionId, ct);
        public void OpenDeliveryBatch(string sessionId, Guid batchId) => inner.OpenDeliveryBatch(sessionId, batchId);
        public void CloseDeliveryBatch(string sessionId, Guid batchId) => inner.CloseDeliveryBatch(sessionId, batchId);
        public Guid? GetCurrentDeliveryBatch(string sessionId) => inner.GetCurrentDeliveryBatch(sessionId);
    }

    private sealed class TemporaryTestDirectories : IDisposable
    {
        internal TemporaryTestDirectories()
        {
            Root = Path.Combine(Path.GetTempPath(), "sws-devin-backend-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal string CreateDirectory(string name)
        {
            var path = Path.Combine(Root, name);
            Directory.CreateDirectory(path);
            return path;
        }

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
