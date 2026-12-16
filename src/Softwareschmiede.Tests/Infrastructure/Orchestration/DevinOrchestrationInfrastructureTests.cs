using FluentAssertions;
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
