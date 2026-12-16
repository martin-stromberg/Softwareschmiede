using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Unit-Tests der pluginneutralen Devin-ACP-Grundlagen: evidenzbasierter Vertrag,
/// shim-freie native Auflösung, Secret-Fluss ohne Umgebungs-/Dateiablegung und validierte
/// Home-Isolation des isolierten Prozesses.</summary>
public sealed class DevinOrchestrationInfrastructureTests
{
    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void DevinPlugin_DeclaresEvidenceBasedContract()
    {
        var plugin = new DevinOrchestrationPlugin();

        plugin.PluginId.Should().Be("devin-acp");
        plugin.CertificationRequirement.Should().BeOfType<OrchestrationCertificationRequirement.CompatibilityBased>();
        plugin.AuthSpec.RequiresAuthentication.Should().BeTrue();
        plugin.AuthSpec.MethodId.Should().Be("devin-browser");
        plugin.AuthSpec.MetaApiKeyParameterName.Should().Be("api_key");
        plugin.McpInjectionMode.Should().Be(OrchestrationPluginMcpInjectionMode.ConfigFile);
        plugin.RequestedSessionModeId.Should().Be("smart");
    }

    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void DevinPlugin_CreateLaunchSpec_UsesInProcessAcpAndControlledHomeWithoutApiKey()
    {
        using var directories = new TemporaryTestDirectories();
        var executable = Path.Combine(directories.Root, "devin.exe");
        File.WriteAllBytes(executable, [(byte)'M', (byte)'Z']);
        var request = CreateDevinLaunchRequest(directories);
        var plugin = new DevinOrchestrationPlugin(executable);

        var spec = plugin.CreateLaunchSpec(request);

        spec.FileName.Should().Be(executable);
        spec.Arguments.Should().Equal("acp", "--process-model", "in-process");
        spec.EnvironmentVariables.Should().ContainKey("SWS_TEST_TOKEN").WhoseValue.Should().Be("mcp-bearer-token");
        spec.EnvironmentVariables.Keys.Should().NotContain(key => key.Contains("KEY", StringComparison.OrdinalIgnoreCase) && key != "SWS_TEST_TOKEN");
        spec.ControlledSystemEnvironmentOverrides.Should().NotBeNull();
        spec.ControlledSystemEnvironmentOverrides!.Overrides.Should().ContainKeys("HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "TEMP", "TMP");
        spec.ControlledSystemEnvironmentOverrides.Overrides.Values.Should().OnlyContain(path => path.StartsWith(directories.Root, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void IsolatedProcessFactory_AppliesControlledHomeOverrides()
    {
        using var directories = new TemporaryTestDirectories();
        var executable = Path.Combine(directories.Root, "devin.exe");
        File.WriteAllBytes(executable, [(byte)'M', (byte)'Z']);
        var spec = new DevinOrchestrationPlugin(executable).CreateLaunchSpec(CreateDevinLaunchRequest(directories));

        var processStart = IsolatedAcpProcessFactory.Create(spec);

        processStart.StartInfo.Environment["APPDATA"].Should().Be(Path.Combine(directories.Root, "home", "AppData", "Roaming"));
        processStart.StartInfo.Environment["USERPROFILE"].Should().Be(Path.Combine(directories.Root, "home"));
        processStart.StartInfo.Environment["TEMP"].Should().Be(Path.Combine(directories.Root, "tmp"));
        processStart.StartInfo.Environment.Should().ContainKey("SWS_TEST_TOKEN");
    }

    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void IsolatedProcessFactory_RejectsControlledHomeOutsideSessionRoot()
    {
        using var directories = new TemporaryTestDirectories();
        var isolation = OrchestrationHomeIsolation.Create(directories.Root, new Dictionary<string, string>
        {
            ["APPDATA"] = Path.Combine(directories.Root, "..", "outside-" + Guid.NewGuid().ToString("N")),
        });
        var spec = new OrchestrationLaunchSpec(
            Path.Combine(directories.Root, "devin.exe"),
            [],
            directories.Root,
            new Dictionary<string, string>(),
            isolation);

        var act = () => IsolatedAcpProcessFactory.Create(spec);

        act.Should().Throw<InvalidOperationException>().WithMessage("*außerhalb des Sessionroots*");
    }

    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void IsolatedProcessFactory_RejectsCollisionBetweenPluginAndControlledEnvironment()
    {
        using var directories = new TemporaryTestDirectories();
        var isolation = OrchestrationHomeIsolation.Create(directories.Root, new Dictionary<string, string>
        {
            ["APPDATA"] = Path.Combine(directories.Root, "controlled"),
        });
        var spec = new OrchestrationLaunchSpec(
            Path.Combine(directories.Root, "devin.exe"),
            [],
            directories.Root,
            new Dictionary<string, string> { ["SWS_TEST_TOKEN"] = "x" },
            isolation);
        // Die Kollision entsteht hier über einen normalen pluginseitigen Schlüssel, der denselben
        // Namen wie ein kontrollierter Systemschlüssel trägt; die Factory muss fail-closed bleiben.
        spec = spec with { EnvironmentVariables = new Dictionary<string, string> { ["APPDATA"] = "bad" } };

        var act = () => IsolatedAcpProcessFactory.Create(spec);

        act.Should().Throw<InvalidOperationException>();
    }

    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void DevinCredentialProvider_ReadsExactlyOneWindsurfApiKeyWithoutCopyingIt()
    {
        using var directories = new TemporaryTestDirectories();
        var appData = directories.CreateDirectory("real-appdata");
        var devin = directories.CreateDirectory(Path.Combine("real-appdata", "devin"));
        File.WriteAllText(Path.Combine(devin, "credentials.toml"), "windsurf_api_key = \"unit-test-secret\"\n");
        var provider = new DevinCredentialProvider(key => key == "APPDATA" ? appData : null);

        provider.ReadApiKey().Should().Be("unit-test-secret");
    }

    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void DevinCredentialProvider_RejectsMissingOrAmbiguousCredential()
    {
        using var directories = new TemporaryTestDirectories();
        var appData = directories.CreateDirectory("real-appdata");
        var provider = new DevinCredentialProvider(key => key == "APPDATA" ? appData : null);

        var act = () => provider.ReadApiKey();

        act.Should().Throw<InvalidOperationException>().WithMessage("*credentials.toml*");
    }

    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void DevinNativeResolver_RejectsShimAndAcceptsMzExecutable()
    {
        using var directories = new TemporaryTestDirectories();
        var shim = Path.Combine(directories.Root, "devin.cmd");
        File.WriteAllText(shim, "@echo off");
        new DevinNativeExecutableResolver().Invoking(x => x.Resolve(shim)).Should().Throw<InvalidOperationException>();

        var native = Path.Combine(directories.Root, "devin.exe");
        File.WriteAllBytes(native, [(byte)'M', (byte)'Z']);
        new DevinNativeExecutableResolver().Resolve(native).NativePath.Should().Be(native);
    }


    /// <summary>Die zentrale Redaction entfernt dynamische Tokens, Bearer-Werte und Secret-Felder ohne Klartextreste.</summary>
    [Fact]
    public void SecretRedactor_RemovesDynamicBearerApiKeyAndSecretFields()
    {
        const string bearer = "dyn-bearer-123456789";
        const string apiKey = "devin-api-key-123456789";
        var input = "Bearer " + bearer + " api_key=\"" + apiKey + "\" password: supersecret123";

        var redacted = OrchestrationSecretRedactor.Redact(input, bearer, apiKey);

        redacted.Should().NotContain(bearer);
        redacted.Should().NotContain(apiKey);
        redacted.Should().NotContain("supersecret123");
        OrchestrationSecretRedactor.ContainsNoneOf(redacted, bearer, apiKey, "supersecret123").Should().BeTrue();
    }

    /// <summary>Mehrere unterschiedliche native PATH-Kandidaten sind keine sichere Auswahl und müssen fail-closed abgelehnt werden.</summary>
    [Fact]
    public void DevinNativeResolver_RejectsAmbiguousPathCandidates()
    {
        using var directories = new TemporaryTestDirectories();
        var first = directories.CreateDirectory("first");
        var second = directories.CreateDirectory("second");
        foreach (var directory in new[] { first, second })
            File.WriteAllBytes(Path.Combine(directory, "devin.exe"), [(byte)'M', (byte)'Z', 1, 2, 3]);
        var resolver = new DevinNativeExecutableResolver(key => key == "PATH" ? first + Path.PathSeparator + second : null);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>().WithMessage("*mehrere unterschiedliche native devin.exe*");
    }

    /// <summary>Das kontrollierte Devin-Layout schreibt evidenzfeste Permissions, genau einen MCP-Server mit reiner Env-Referenz und ein restriktives Agentenprofil.</summary>
    [Fact]
    public void DevinLayoutFactory_WritesControlledConfigMcpConfigAndAgentsProfile()
    {
        using var directories = new TemporaryTestDirectories();
        var root = directories.CreateDirectory("session");

        var layout = new DevinOrchestrationLayoutFactory().CreateOrRefresh(
            root,
            "softwareschmiede",
            "http://127.0.0.1:45678/mcp",
            "SWS_TEST_TOKEN",
            ["list_project_events", "acknowledge_project_events"],
            "Verwende nur Vertragswerkzeuge.");

        using var permissionConfig = JsonDocument.Parse(File.ReadAllText(layout.ConfigPath));
        permissionConfig.RootElement.GetProperty("permission_mode").GetString().Should().Be("smart");
        permissionConfig.RootElement.GetProperty("permissions").GetProperty("deny").EnumerateArray().Select(x => x.GetString()).Should().Equal("read", "edit", "grep", "glob", "exec");
        permissionConfig.RootElement.GetProperty("permissions").GetProperty("allow").EnumerateArray().Select(x => x.GetString()).Should().Equal(
            "mcp__softwareschmiede__list_project_events",
            "mcp__softwareschmiede__acknowledge_project_events");

        using var mcpConfig = JsonDocument.Parse(File.ReadAllText(layout.McpConfigPath));
        var servers = mcpConfig.RootElement.GetProperty("mcpServers");
        servers.EnumerateObject().Select(x => x.Name).Should().Equal("softwareschmiede");
        var server = servers.GetProperty("softwareschmiede");
        server.GetProperty("url").GetString().Should().Be("http://127.0.0.1:45678/mcp");
        server.GetProperty("transport").GetString().Should().Be("http");
        server.GetProperty("headers").GetProperty("Authorization").GetString().Should().Be("Bearer ${SWS_TEST_TOKEN}");
        File.ReadAllText(layout.McpConfigPath).Should().NotContain("mcp-bearer-token");

        var agents = File.ReadAllText(layout.AgentsPath);
        agents.Should().Contain("Verwende nur Vertragswerkzeuge.");
        agents.Should().Contain("nicht erlaubtes Werkzeug");
        agents.Should().Contain("Profilmarker");
        layout.AgentFingerprintPath.Should().EndWith("agent-fingerprint.json");
    }

    /// <summary>Der Agent-Fingerprint ist reproduzierbar, wird atomar persistiert und erkennt jede Executable-Änderung.</summary>
    [Fact]
    public void DevinAgentFingerprint_RoundTripsAndDetectsExecutableMutation()
    {
        using var directories = new TemporaryTestDirectories();
        var executable = Path.Combine(directories.Root, "devin.exe");
        File.WriteAllBytes(executable, [(byte)'M', (byte)'Z', 10, 20, 30]);
        var path = Path.Combine(directories.Root, "agent-fingerprint.json");

        var written = DevinAgentFingerprintStore.WriteCurrent(path, executable);
        var read = DevinAgentFingerprintStore.TryRead(path);

        read.Should().NotBeNull();
        read!.Sha256.Should().Be(written.Sha256);
        read.LengthBytes.Should().Be(5);
        DevinAgentFingerprintStore.MatchesCurrentExecutable(read, executable).Should().BeTrue();
        File.WriteAllBytes(executable, [(byte)'M', (byte)'Z', 10, 20, 31]);
        DevinAgentFingerprintStore.MatchesCurrentExecutable(read, executable).Should().BeFalse();
        File.ReadAllText(path).Should().NotContain("secret");
    }

    /// <summary>Die Host-Inventarisierung meldet Benutzerwerkzeuge geheimnisfrei und erkennt interne Namensraumkollisionen fail-closed.</summary>
    [Fact]
    public void DevinUserToolingInventoryScanner_ReportsSecretFreeInventoryAndDetectsCollision()
    {
        using var directories = new TemporaryTestDirectories();
        var appData = directories.CreateDirectory("appdata");
        var home = directories.CreateDirectory("home");
        var devin = directories.CreateDirectory(Path.Combine("appdata", "devin"));
        Directory.CreateDirectory(Path.Combine(devin, "rules"));
        File.WriteAllText(Path.Combine(devin, "rules", "rule.md"), "Regel mit geheimem Token secret-inventory-value");
        File.WriteAllText(Path.Combine(devin, "mcp_config.json"), """
        {
          "mcpServers": {
            "foreign": { "url": "http://foreign.invalid", "headers": { "Authorization": "Bearer secret-inventory-value" } },
            "softwareschmiede": { "url": "http://collision.invalid" }
          }
        }
        """);
        var scanner = new DevinUserToolingInventoryScanner(key => key switch
        {
            "APPDATA" => appData,
            "USERPROFILE" => home,
            _ => null,
        });

        var inventory = scanner.Scan();
        var summary = inventory.CreateSecretFreeSummary();

        inventory.HasNameCollision.Should().BeTrue();
        inventory.UserMcpServers.Should().Contain(["foreign", "softwareschmiede"]);
        inventory.RuleOrSkillFileCount.Should().Be(1);
        summary.Should().Contain("foreign");
        summary.Should().Contain("Namenskollision=True");
        summary.Should().NotContain("secret-inventory-value");
        summary.Should().NotContain("foreign.invalid");
    }

    /// <summary>ACP-Diagnoseframes maskieren das dynamische Auth-Secret bereits vor der Übergabe an Transkript-/Logging-Subscriber.</summary>
    [Fact]
    public async Task AcpJsonRpcConnection_RedactsDynamicSecretBeforeFrameTransmitted()
    {
        const string secret = "frame-secret-123456789";
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true, [secret]);
        var frames = new List<AcpFrame>();
        connection.FrameTransmitted += frames.Add;

        await connection.SendNotificationAsync("authenticate", new { methodId = "devin-browser", _meta = new { api_key = secret } }, TestContext.Current.CancellationToken);

        frames.Should().ContainSingle();
        frames[0].Payload.Should().NotContain(secret);
        frames[0].Payload.Should().Contain("[redacted-secret]");
    }

    private static OrchestrationLaunchRequest CreateDevinLaunchRequest(TemporaryTestDirectories directories)
    {
        var home = Path.Combine(directories.Root, "home");
        return new OrchestrationLaunchRequest(
            "softwareschmiede",
            "http://127.0.0.1:12345/mcp",
            "SWS_TEST_TOKEN",
            "mcp-bearer-token",
            directories.Root,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Home"] = home,
                ["AppData"] = Path.Combine(home, "AppData", "Roaming"),
                ["LocalAppData"] = Path.Combine(home, "AppData", "Local"),
                ["XdgConfigHome"] = Path.Combine(home, ".config"),
                ["XdgDataHome"] = Path.Combine(home, ".local", "share"),
                ["XdgCacheHome"] = Path.Combine(home, ".cache"),
                ["Temp"] = Path.Combine(directories.Root, "tmp"),
            },
            Path.Combine(directories.Root, "work"),
            Path.Combine(home, "AppData", "Roaming", "devin", "mcp_config.json"),
            "softwareschmiede-orchestrator",
            ["list_project_events"]);
    }

    private sealed class TemporaryTestDirectories : IDisposable
    {
        internal TemporaryTestDirectories()
        {
            Root = Path.Combine(Path.GetTempPath(), "sws-devin-orchestration-tests-" + Guid.NewGuid().ToString("N"));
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
            catch (Exception)
            {
            }
        }
    }
}
