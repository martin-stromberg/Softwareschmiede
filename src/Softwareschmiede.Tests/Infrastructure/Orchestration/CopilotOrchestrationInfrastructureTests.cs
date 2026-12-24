using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Unit-Tests für die pluginneutrale Copilot-Orchestrierungsinfrastruktur ohne echten Modellaufruf.</summary>
public sealed class CopilotOrchestrationInfrastructureTests
{
    /// <summary>Das Sessionlayout muss minimal, repo-fern und ohne Klartexttoken erzeugt werden.</summary>
    [Fact]
    public void LayoutFactory_CreatesMinimalIsolatedLayout()
    {
        using var directories = new TemporaryTestDirectories();
        var sourceHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(sourceHome, "config.json"), """
{
  "lastLoggedInUser": { "host": "https://github.com", "login": "octocat", "oauthToken": "must-not-copy" },
  "loggedInUsers": [
    { "host": "https://github.com", "login": "octocat", "refreshToken": "must-not-copy" },
    { "host": "https://example.invalid", "login": "other" }
  ],
  "trustedFolders": ["secret"],
}
""");
        var root = Path.Combine(directories.Root, "session");
        var layout = new CopilotOrchestrationLayoutFactory(sourceHome).Create(
            root, "probe", "http://127.0.0.1:12345/mcp", "SWS_TEST_TOKEN", "orchestrator", ["probe_tool"]);

        using var config = JsonDocument.Parse(File.ReadAllText(layout.ConfigPath));
        config.RootElement.EnumerateObject().Select(property => property.Name).Should().Equal("lastLoggedInUser", "loggedInUsers");
        config.RootElement.GetProperty("lastLoggedInUser").EnumerateObject().Select(property => property.Name).Should().Equal("host", "login");
        config.RootElement.GetProperty("loggedInUsers").GetArrayLength().Should().Be(1);
        config.RootElement.GetProperty("loggedInUsers")[0].EnumerateObject().Select(property => property.Name).Should().Equal("host", "login");
        File.ReadAllText(layout.ConfigPath).Should().NotContain("must-not-copy");
        Directory.EnumerateFileSystemEntries(layout.WorkingDirectory).Should().BeEmpty();
        var mcpConfigText = File.ReadAllText(layout.McpConfigPath);
        mcpConfigText.Should().Contain("${SWS_TEST_TOKEN}").And.NotContain("secret-token");
        mcpConfigText.Should().Contain("probe_tool").And.NotContain("\"*\"");
        File.ReadAllText(layout.AgentProfilePath).Should().Contain("name: orchestrator").And.Contain("probe-probe_tool").And.NotContain("forbidden_tool");
    }

    /// <summary>Die Orchestrierer-Skill-Brücke spiegelt den deklarierten Skill in das isolierte
    /// COPILOT_HOME und erneuert ihn auch beim session/load-Refresh.</summary>
    [Fact]
    public void LayoutFactory_BridgesDeclaredSkillIntoIsolatedCopilotHome()
    {
        using var directories = new TemporaryTestDirectories();
        var sourceHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(sourceHome, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");
        var sourceSkill = directories.CreateDirectory("source-skill");
        File.WriteAllText(Path.Combine(sourceSkill, "SKILL.md"), "# Testskill v1");
        var root = Path.Combine(directories.Root, "session");

        var layout = new CopilotOrchestrationLayoutFactory(sourceHome, sourceSkill).Create(
            root, "probe", "http://127.0.0.1:12345/mcp", "SWS_TEST_TOKEN", "orchestrator", ["probe_tool"]);

        var mirrored = Path.Combine(layout.CopilotHome, "skills", OrchestrationSkillBridge.CanonicalSkillName, "SKILL.md");
        File.ReadAllText(mirrored).Should().Contain("Testskill v1");

        File.WriteAllText(Path.Combine(sourceSkill, "SKILL.md"), "# Testskill v2");
        new CopilotOrchestrationLayoutFactory(sourceHome, sourceSkill).CreateOrRefresh(
            root, "probe", "http://127.0.0.1:12345/mcp", "SWS_TEST_TOKEN", "orchestrator", ["probe_tool"]);
        File.ReadAllText(mirrored).Should().Contain("Testskill v2", "der kontrollierte Neuaufbau/session-load-Refresh erneuert den Snapshot");

        using var mcpConfig = JsonDocument.Parse(File.ReadAllText(layout.McpConfigPath));
        mcpConfig.RootElement.GetProperty("mcpServers").EnumerateObject().Should().ContainSingle()
            .Which.Name.Should().Be("probe", "die Skill-Brücke kopiert keine MCP-Server und verändert den kontrollierten MCP-Namensraum nicht");

        Directory.Delete(sourceSkill, recursive: true);
        new CopilotOrchestrationLayoutFactory(sourceHome, sourceSkill).CreateOrRefresh(
            root, "probe", "http://127.0.0.1:12345/mcp", "SWS_TEST_TOKEN", "orchestrator", ["probe_tool"]);
        File.Exists(mirrored).Should().BeFalse("eine entfernte Quelle hinterlässt keinen veralteten Schattenbestand");
    }

    /// <summary>Ein Sessionverzeichnis innerhalb eines Git-Repositories muss fail-closed abgelehnt werden.</summary>
    [Fact]
    public void LayoutFactory_RejectsGitRepositoryWorkspace()
    {
        using var directories = new TemporaryTestDirectories();
        var sourceHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(sourceHome, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");
        var repo = directories.CreateDirectory("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));

        var act = () => new CopilotOrchestrationLayoutFactory(sourceHome).Create(
            Path.Combine(repo, "session"), "probe", "http://127.0.0.1:1/mcp", "TOKEN", "agent", ["tool"]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Git-Repositories*");
    }

    /// <summary>Ein bereits belegtes Verzeichnis darf nicht nachträglich als vertrauliches Sessionroot umfunktioniert werden.</summary>
    [Fact]
    public void LayoutFactory_RejectsNonEmptySessionRoot()
    {
        using var directories = new TemporaryTestDirectories();
        var sourceHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(sourceHome, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");
        var root = directories.CreateDirectory("occupied");
        File.WriteAllText(Path.Combine(root, "existing.txt"), "user data");

        var act = () => new CopilotOrchestrationLayoutFactory(sourceHome).Create(
            root, "probe", "http://127.0.0.1:1/mcp", "TOKEN", "agent", ["tool"]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*nicht leer*");
    }

    /// <summary>Die tokenführende MCP-Konfiguration darf niemals auf einen fremden Remote-Host zeigen.</summary>
    [Fact]
    public void LayoutFactory_RejectsRemoteMcpServerUrl()
    {
        using var directories = new TemporaryTestDirectories();
        var sourceHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(sourceHome, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");

        var act = () => new CopilotOrchestrationLayoutFactory(sourceHome).Create(
            Path.Combine(directories.Root, "session"), "probe", "https://example.invalid/mcp", "TOKEN", "agent", ["tool"]);

        act.Should().Throw<ArgumentException>().WithMessage("*Loopback*");
    }

    /// <summary>Der Tokenvariablenname darf keine System- oder Copilot-Steuerungsvariable ersetzen.</summary>
    [Theory]
    [InlineData("PATH")]
    [InlineData("COPILOT_HOME")]
    [InlineData("COPILOT_CACHE_HOME")]
    public void LayoutFactory_RejectsTokenVariableCollisions(string tokenVariable)
    {
        using var directories = new TemporaryTestDirectories();
        var sourceHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(sourceHome, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");

        var act = () => new CopilotOrchestrationLayoutFactory(sourceHome).Create(
            Path.Combine(directories.Root, "session"), "probe", "http://127.0.0.1:1/mcp", tokenVariable, "agent", ["tool"]);

        act.Should().Throw<ArgumentException>().WithMessage("*überschreiben*");
    }

    /// <summary>Der Copilot-Launcher muss Native-Pfad, ACP-Modus, Isolationsflags und harte Werkzeug-Whitelist setzen.</summary>
    [Fact]
    public void CopilotPlugin_CreateLaunchSpec_UsesNativeExecutableAndIsolationFlags()
    {
        using var directories = new TemporaryTestDirectories();
        var executable = Path.Combine(directories.Root, "copilot.exe");
        File.WriteAllBytes(executable, [(byte)'M', (byte)'Z']);
        var request = CreateLaunchRequest(directories);
        var plugin = new CopilotOrchestrationPlugin(executable);

        var spec = plugin.CreateLaunchSpec(request);

        spec.FileName.Should().Be(executable);
        spec.Arguments.Should().ContainInOrder("--acp", "--additional-mcp-config", "@" + request.McpConfigPath);
        spec.Arguments.Should().Contain("--disable-builtin-mcps");
        spec.Arguments.Should().Contain("--no-custom-instructions");
        spec.Arguments.Should().Contain("--no-ask-user");
        spec.Arguments.Should().Contain("--no-remote");
        spec.Arguments.Should().Contain("--no-remote-export");
        spec.Arguments.Should().Contain("--available-tools=probe-probe_tool");
        spec.Arguments.Should().ContainInOrder("--allow-tool", "probe(probe_tool)");
        spec.Arguments.Should().ContainInOrder("--agent", "orchestrator");
        spec.EnvironmentVariables.Should().ContainKey("COPILOT_HOME").WhoseValue.Should().Be(request.GetConfigDirectory("CopilotHome"));
        spec.EnvironmentVariables["SWS_TEST_TOKEN"].Should().Be("secret-token");
    }

    /// <summary>Eine leere Werkzeugliste ist kein sicheres restriktives Orchestrierungsprofil und wird fail-closed abgelehnt.</summary>
    [Fact]
    public void CopilotPlugin_CreateLaunchSpec_RejectsEmptyToolAllowlist()
    {
        using var directories = new TemporaryTestDirectories();
        var executable = Path.Combine(directories.Root, "copilot.exe");
        File.WriteAllBytes(executable, [(byte)'M', (byte)'Z']);
        var plugin = new CopilotOrchestrationPlugin(executable);
        var request = CreateLaunchRequest(directories) with { AllowedTools = [] };

        var act = () => plugin.CreateLaunchSpec(request);

        act.Should().Throw<ArgumentException>().WithMessage("*mindestens ein*");
    }

    /// <summary>Die Prozessfabrik darf beliebige Elterngeheimnisse nicht in die Kindumgebung übernehmen.</summary>
    [Fact]
    public void IsolatedProcessFactory_DoesNotInheritParentSecrets()
    {
        using var directories = new TemporaryTestDirectories();
        const string leakKey = "SWS_ORCHESTRATION_UNITTEST_PARENT_SECRET";
        var original = Environment.GetEnvironmentVariable(leakKey);
        Environment.SetEnvironmentVariable(leakKey, "must-not-leak");
        try
        {
            var executable = Path.Combine(directories.Root, "copilot.exe");
            File.WriteAllBytes(executable, [(byte)'M', (byte)'Z']);
            var spec = new CopilotOrchestrationPlugin(executable).CreateLaunchSpec(CreateLaunchRequest(directories));

            var processStart = IsolatedAcpProcessFactory.Create(spec);

            processStart.StartInfo.Environment.ContainsKey(leakKey).Should().BeFalse();
            processStart.StartInfo.Environment.Should().ContainKey("PATH");
            processStart.StartInfo.Environment.Should().ContainKey("COPILOT_HOME");
            processStart.StartInfo.Environment.Should().ContainKey("SWS_TEST_TOKEN");
            processStart.StartInfo.UseShellExecute.Should().BeFalse();
            processStart.StartInfo.RedirectStandardInput.Should().BeTrue();
            processStart.StartInfo.RedirectStandardOutput.Should().BeTrue();
        }
        finally
        {
            Environment.SetEnvironmentVariable(leakKey, original);
        }
    }

    /// <summary>Auch ein manuell zusammengesetzter Launch darf Systemschlüssel wie PATH nicht durch Plugin-Umgebungswerte ersetzen.</summary>
    [Fact]
    public void IsolatedProcessFactory_RejectsDeclaredSystemKeyOverride()
    {
        using var directories = new TemporaryTestDirectories();
        var spec = new OrchestrationLaunchSpec(
            Path.Combine(directories.Root, "copilot.exe"),
            [],
            directories.Root,
            new Dictionary<string, string> { ["PATH"] = "controlled-by-plugin" });

        var act = () => IsolatedAcpProcessFactory.Create(spec);

        act.Should().Throw<InvalidOperationException>().WithMessage("*PATH*");
    }

    /// <summary>Ein expliziter npm-/cmd-Shim darf niemals als native Copilot-Executable akzeptiert werden.</summary>
    [Fact]
    public void NativeResolver_RejectsShim()
    {
        using var directories = new TemporaryTestDirectories();
        var shim = Path.Combine(directories.Root, "copilot.cmd");
        File.WriteAllText(shim, "@echo off");
        var resolver = new CopilotNativeExecutableResolver();

        var act = () => resolver.Resolve(shim);

        act.Should().Throw<InvalidOperationException>().WithMessage("*npm-/cmd-Shim*");
    }

    /// <summary>Eine nur dem Namen nach vorhandene, nicht ausführbare `copilot.exe` ist ebenfalls kein natives Binary.</summary>
    [Fact]
    public void NativeResolver_RejectsNonPortableExecutableMasqueradingAsCopilotExe()
    {
        using var directories = new TemporaryTestDirectories();
        var fake = Path.Combine(directories.Root, "copilot.exe");
        File.WriteAllText(fake, "not a native executable");
        var resolver = new CopilotNativeExecutableResolver();

        var act = () => resolver.Resolve(fake);

        act.Should().Throw<InvalidOperationException>().WithMessage("*native copilot.exe*");
    }

    /// <summary>Live-Wirkungen werden registriert; identische Load-Replays lösen keine erneute Wirkung aus.</summary>
    [Fact]
    public void ReplayProcessor_DeduplicatesLoadReplay()
    {
        using var document = JsonDocument.Parse("""{"sessionUpdate":"tool_call","toolCallId":"tool-1","status":"completed"}""");
        var processor = new AcpReplayIdempotencyProcessor();

        var live = processor.Process(document.RootElement, isReplay: false);
        var replay = processor.Process(document.RootElement, isReplay: true);
        var repeatedReplay = processor.Process(document.RootElement, isReplay: true);

        live.ShouldApplyEffect.Should().BeTrue();
        live.IsDuplicate.Should().BeFalse();
        replay.IsReplay.Should().BeTrue();
        replay.IsDuplicate.Should().BeTrue();
        replay.ShouldApplyEffect.Should().BeFalse();
        repeatedReplay.IsDuplicate.Should().BeTrue();
        repeatedReplay.ShouldApplyEffect.Should().BeFalse();
    }

    /// <summary>Historische Message-Updates müssen ebenso wie Tool-Updates bei session/load-Replays idempotent bleiben.</summary>
    [Fact]
    public void ReplayProcessor_DeduplicatesMessageLoadReplay()
    {
        using var agentDocument = JsonDocument.Parse("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Antwort mit ORCHESTRATOR_PROFILE_ACTIVE"}}""");
        using var userDocument = JsonDocument.Parse("""{"sessionUpdate":"user_message_chunk","content":{"type":"text","text":"kontrollierter Prompt"}}""");
        var processor = new AcpReplayIdempotencyProcessor();

        var agentLive = processor.Process(agentDocument.RootElement, isReplay: false);
        var userLive = processor.Process(userDocument.RootElement, isReplay: false);
        var agentReplay = processor.Process(agentDocument.RootElement, isReplay: true);
        var userReplay = processor.Process(userDocument.RootElement, isReplay: true);

        agentLive.ShouldApplyEffect.Should().BeTrue();
        userLive.ShouldApplyEffect.Should().BeTrue();
        agentReplay.IsDuplicate.Should().BeTrue();
        agentReplay.ShouldApplyEffect.Should().BeFalse();
        userReplay.IsDuplicate.Should().BeTrue();
        userReplay.ShouldApplyEffect.Should().BeFalse();
    }

    /// <summary>Transportnahe Zusatzfelder und geänderte Property-Reihenfolge dürfen die semantische Message-Replay-Erkennung nicht umgehen.</summary>
    [Fact]
    public void ReplayProcessor_MessageFingerprintIgnoresTransportNoise()
    {
        using var liveDocument = JsonDocument.Parse("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Warnung vor Antwort"}}""");
        using var replayDocument = JsonDocument.Parse("""{"content":{"text":"Warnung vor Antwort","type":"text"},"sessionUpdate":"agent_message_chunk","_transport":{"replayIndex":0}}""");
        var processor = new AcpReplayIdempotencyProcessor();

        processor.Process(liveDocument.RootElement, isReplay: false);
        var replay = processor.Process(replayDocument.RootElement, isReplay: true);

        replay.IsDuplicate.Should().BeTrue();
        replay.ShouldApplyEffect.Should().BeFalse();
    }

    /// <summary>Message-Replays bleiben auch dann idempotent, wenn der Agent denselben Text beim Laden anders fragmentiert als live.</summary>
    [Fact]
    public void ReplayProcessor_DeduplicatesRefragmentedMessageReplay()
    {
        var processor = new AcpReplayIdempotencyProcessor();
        foreach (var text in new[] { "TOOL:probe_tool\n", "FORBIDDEN_TOOL_BLOCKED\n", "ORCHESTRATOR_PROFILE_ACTIVE" })
        {
            using var liveDocument = JsonDocument.Parse("{\"sessionUpdate\":\"agent_message_chunk\",\"content\":{\"type\":\"text\",\"text\":" + JsonSerializer.Serialize(text) + "}}");
            processor.Process(liveDocument.RootElement, isReplay: false).ShouldApplyEffect.Should().BeTrue();
        }

        foreach (var text in new[] { "TOOL:probe_tool\nFORBIDDEN", "_TOOL_BLOCKED\nORCHESTRATOR_PROFILE_ACTIVE" })
        {
            using var replayDocument = JsonDocument.Parse("{\"sessionUpdate\":\"agent_message_chunk\",\"content\":{\"type\":\"text\",\"text\":" + JsonSerializer.Serialize(text) + "}}");
            var replay = processor.Process(replayDocument.RootElement, isReplay: true);
            replay.IsDuplicate.Should().BeTrue();
            replay.ShouldApplyEffect.Should().BeFalse();
        }
    }

    /// <summary>Ein vorangestellter Warn-agent_message_chunk verändert nicht die Idempotenz der nachfolgenden eigentlichen Antwortchunks.</summary>
    [Fact]
    public void ReplayProcessor_LeadingWarningChunkDoesNotConsumeFollowingAnswer()
    {
        using var warningDocument = JsonDocument.Parse("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Warning: connector permission missing"}}""");
        using var answerDocument = JsonDocument.Parse("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"ORCHESTRATOR_PROFILE_ACTIVE"}}""");
        var processor = new AcpReplayIdempotencyProcessor();

        processor.Process(warningDocument.RootElement, isReplay: false);
        var answerLive = processor.Process(answerDocument.RootElement, isReplay: false);
        var warningReplay = processor.Process(warningDocument.RootElement, isReplay: true);
        var answerReplay = processor.Process(answerDocument.RootElement, isReplay: true);

        answerLive.ShouldApplyEffect.Should().BeTrue();
        warningReplay.IsDuplicate.Should().BeTrue();
        answerReplay.IsDuplicate.Should().BeTrue();
        answerReplay.ShouldApplyEffect.Should().BeFalse();
    }

    /// <summary>Der kontrollierte MCP-Server muss Authorization und moderne Protokollversion an den Endpunkten beobachtbar machen.</summary>
    [Fact]
    public async Task McpTestServer_RecordsAuthorizedDiscoverAndRejectsWrongToken()
    {
        const string token = "test-token";
        using var server = new OrchestrationMcpTestServer(token);
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer " + token);
        client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2026-07-28");

        var response = await client.PostAsJsonAsync(server.McpUrl, new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "server/discover",
            @params = new { },
        }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().Contain("2026-07-28");
        server.Requests.Should().ContainSingle(request => request.Method == "server/discover" && request.AuthorizationMatchesExpected && request.HasModernProtocolVersionHeader);

        using var unauthorizedClient = new HttpClient();
        var unauthorized = await unauthorizedClient.PostAsJsonAsync(server.McpUrl, new { jsonrpc = "2.0", id = 2, method = "tools/list" }, TestContext.Current.CancellationToken);
        unauthorized.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Die fail-closed Registry darf nur erfolgreiche Reports mit exakt passender Plugin-ID und Version freigeben.</summary>
    [Fact]
    public void CertificationRegistry_IsFailClosed()
    {
        var plugin = new CopilotOrchestrationPlugin();
        var registry = new OrchestrationPluginCertificationRegistry();
        var passed = new OrchestrationCertificationReport(plugin.PluginId, "GitHub Copilot", CopilotOrchestrationPlugin.CertifiedVersion,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            [new OrchestrationCertificationCheck("check", true, "ok")]);

        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeFalse();
        registry.TryMarkCertified(plugin, passed).Should().BeTrue();
        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeTrue();

        var wrongVersion = passed with { AgentVersion = "0.0.0" };
        registry.TryMarkCertified(plugin, wrongVersion).Should().BeFalse();
        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeFalse();

        var failedReport = passed with
        {
            Checks = [new OrchestrationCertificationCheck("simulated-deviation", false, "erzwungen")],
        };
        registry.TryMarkCertified(plugin, failedReport).Should().BeFalse();
        registry.IsOrchestrationCapable(plugin.PluginId).Should().BeFalse();
    }

    /// <summary>Zertifizierungsreports dürfen auch im Fehlerfall keinen Tokenabdruck aus technischen Detailtexten übernehmen.</summary>
    [Fact]
    public void CertificationReportDetails_RedactBearerToken()
    {
        const string token = "secret-token-that-must-not-leak";

        var redacted = CopilotOrchestrationCertifier.RedactSecret("stderr enthielt Bearer " + token + " im Fehlertext", token);

        redacted.Should().Be("stderr enthielt Bearer [redacted-token] im Fehlertext");
        redacted.Should().NotContain(token);
    }

    private static OrchestrationLaunchRequest CreateLaunchRequest(TemporaryTestDirectories directories)
        => new(
            "probe",
            "http://127.0.0.1:12345/mcp",
            "SWS_TEST_TOKEN",
            "secret-token",
            directories.Root,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CopilotHome"] = Path.Combine(directories.Root, "copilot-home"),
                ["CopilotCacheHome"] = Path.Combine(directories.Root, "cache"),
            },
            Path.Combine(directories.Root, "work"),
            Path.Combine(directories.Root, "mcp-config.json"),
            "orchestrator",
            ["probe_tool"]);

    private sealed class TemporaryTestDirectories : IDisposable
    {
        internal TemporaryTestDirectories()
        {
            Root = Path.Combine(Path.GetTempPath(), "sws-orchestration-tests-" + Guid.NewGuid().ToString("N"));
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
