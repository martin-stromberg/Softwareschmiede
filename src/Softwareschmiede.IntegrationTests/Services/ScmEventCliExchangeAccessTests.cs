using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.Terminal;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Plugins;
using Softwareschmiede.Infrastructure.Terminal;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.IntegrationTests.Services;

/// <summary>Real Codex/Claude plugin StartSpecs and adapters, without credentials or live AI calls.</summary>
public sealed partial class ScmEventCliExchangeAccessTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scm-access-tests-" + Guid.NewGuid().ToString("N"));
    /// <summary>Registry der gestarteten eingeschraenkten Kindprozesse als Kill-Sicherheitsnetz
    /// fuer Pfade, in denen der Test-finally nicht oder noch nicht gewirkt hat (Handle-Release-
    /// Latenz, abgebrochene Testausfuehrung). xUnit fuehrt Tests einer Klasse sequentiell aus.</summary>
    private readonly List<Process> _restrictedChildren = [];

    /// <summary>Creates an isolated effective CLI workspace.</summary>
    public ScmEventCliExchangeAccessTests() => Directory.CreateDirectory(_root);

    /// <summary>Ein Read-only-Simulator bleibt erkennbar und bereit, während sein unabhängiger Kanalvertrag die Zustellung verweigert.</summary>
    [Fact]
    public async Task ReadOnlySimulator_ReportsChannelDenialWithoutLosingPromptRecognition()
    {
        var spec = new TerminalSessionStartSpec
        {
            WorkingDirectory = _root,
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["SOFTWARESCHMIEDE_SCM_SIMULATOR"] = "1",
                ["SOFTWARESCHMIEDE_SCM_SIMULATOR_READONLY"] = "1"
            }
        };
        var session = Session("SCM_SIMULATOR_PROTOCOL_V1", "SCM_READY_V1");
        var run = Guid.NewGuid();
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), run, "Softwareschmiede.KiSimulator", spec, session.Object, [], () => true);
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Ready);
        adapter.ConfirmReady(run).Should().BeTrue();
        var access = await adapter.CheckExchangeAccessAsync(Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName), TestContext.Current.CancellationToken);
        access.Status.Should().Be(ScmExchangeAccessStatus.Denied);
        access.Reason.Should().Contain("schreibgeschützt");
        await FluentActions.Awaiting(() => adapter.WritePromptAsync("event")).Should().ThrowAsync<InvalidOperationException>();
        session.Verify(value => value.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>A normal parent/start specification never proves access without an actual file-tool challenge.</summary>
    [Theory]
    [InlineData("Codex", "--sandbox workspace-write", "OpenAI Codex (v0.114.0)", "›")]
    [InlineData("Codex", "--sandbox workspace-write", "OpenAI Codex (v0.114.7)", "›")]
    [InlineData("ClaudeCli", "--permission-mode acceptEdits", "Claude Code v2.1.0", "❯")]
    [InlineData("ClaudeCli", "--permission-mode acceptEdits", "Claude Code v2.1.15", "❯")]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv3000.11.92", "❭")]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv3000.11.205", "❭")]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv3000.12.7", "❭")]
    public async Task ActualStartSpec_AllowsWorkspaceChannelWithoutAddingBypass(string provider, string arguments, string banner, string prompt)
    {
        var (prefix, spec) = await Spec(provider, arguments);
        spec.Arguments.Should().Be(arguments);
        spec.WorkingDirectory.Should().Be(_root);
        var mock = Session(banner, prompt);
        await GitInit(_root);
        var run = Guid.NewGuid();
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), run, prefix, spec, mock.Object, [], () => true);
        var access = await adapter.CheckExchangeAccessAsync(Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName), TestContext.Current.CancellationToken);
        access.Status.Should().Be(ScmExchangeAccessStatus.Unknown, "an unrestricted parent is not the file-tool execution context");
        access.RestrictedWriteSids.Should().BeEmpty();
        access.CliRunId.Should().Be(run);
        access.WorkingDirectory.Should().Be(_root);
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Busy, "only the separate access probe was sent");
        var outside = await adapter.CheckExchangeAccessAsync(Path.Combine(_root, "neighbor-app-data"), TestContext.Current.CancellationToken);
        outside.Status.Should().Be(ScmExchangeAccessStatus.Denied);
        spec.Arguments.Should().NotContain("bypass").And.NotContain("dangerously");
        await FluentActions.Awaiting(() => adapter.WritePromptAsync("{\"body\":\"requirement\"}")).Should().ThrowAsync<InvalidOperationException>();
        mock.Verify(session => session.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        var sent = (string)mock.Invocations.Single(call => call.Method.Name == nameof(ITerminalSession.WritePromptAsync)).Arguments[0]!;
        using var document = JsonDocument.Parse(sent);
        document.RootElement.TryGetProperty("challengePath", out _).Should().BeTrue();
        document.RootElement.TryGetProperty("request", out _).Should().BeFalse("no SCM content may be processed before access proof");
    }

    /// <summary>Eine erkannte, aber ausserhalb des Bereichs liegende Version wird ehrlich benannt; es wird weder eine Probe noch ein Ereignis-Prompt gesendet.</summary>
    [Theory]
    [InlineData("Codex", "--sandbox workspace-write", "OpenAI Codex (v0.115.0)", "›", "v0.115.0")]
    [InlineData("ClaudeCli", "--permission-mode acceptEdits", "Claude Code v2.2.0", "❯", "v2.2.0")]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv3001.0.0", "❭", "v3001.0.0")]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv2999.9.9", "❭", "v2999.9.9")]
    public async Task UnsupportedVersion_ReportsHonestReason(string provider, string arguments, string banner, string prompt, string version)
    {
        var (prefix, spec) = await Spec(provider, arguments);
        var mock = Session(banner, prompt);
        var run = Guid.NewGuid();
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), run, prefix, spec, mock.Object, [], () => true);
        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Unsupported);
        adapter.CliRecognition.Version.Should().NotBeNull();
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Unknown);
        var access = await adapter.CheckExchangeAccessAsync(Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName), TestContext.Current.CancellationToken);
        access.Status.Should().Be(ScmExchangeAccessStatus.Unknown);
        access.Reason.Should().Contain(version).And.Contain("nicht unterstützt");
        ScmCliWaitReason.IsConfirmable(access.Reason).Should().BeTrue();
        await FluentActions.Awaiting(() => adapter.WritePromptAsync("{\"body\":\"requirement\"}")).Should().ThrowAsync<InvalidOperationException>();
        mock.Verify(session => session.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Ein Banner ohne parsebares Versionstoken meldet ehrlich nicht ermittelt statt zu raten.</summary>
    [Fact]
    public async Task UnparseableVersion_ReportsVersionNotDetermined()
    {
        var (prefix, spec) = await Spec("Devin", "--permission-mode accept-edits --respect-workspace-trust false");
        var mock = Session("Devin CLI\nbeta", "❭");
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), Guid.NewGuid(), prefix, spec, mock.Object, [], () => true);
        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Unsupported);
        adapter.CliRecognition.Version.Should().BeNull();
        var access = await adapter.CheckExchangeAccessAsync(Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName), TestContext.Current.CancellationToken);
        access.Status.Should().Be(ScmExchangeAccessStatus.Unknown);
        access.Reason.Should().Contain("Version konnte nicht ermittelt");
        mock.Verify(session => session.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Ein späterer Bildschirm kann den nackten Anker ohne seine Versionszeile zeigen (Scrollback-Rand des zweizeiligen Banners oder ein wiederholter Nur-Name-Druck); eine einmal klassifizierte Erkennung wird nie zurückgestuft.</summary>
    [Theory]
    [InlineData("Codex", "--sandbox workspace-write", "OpenAI Codex (v0.114.0)", "OpenAI Codex", "›", ScmCliRecognitionState.Supported)]
    [InlineData("ClaudeCli", "--permission-mode acceptEdits", "Claude Code v2.1.0", "Claude Code", "❯", ScmCliRecognitionState.Supported)]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv3000.11.92", "Devin CLI", "❭", ScmCliRecognitionState.Supported)]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv3000.12.7", "Devin CLI", "❭", ScmCliRecognitionState.Supported)]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", "Devin CLI\nv3001.0.0", "Devin CLI", "❭", ScmCliRecognitionState.Unsupported)]
    public async Task TokenlessAnchorReprint_KeepsClassifiedRecognition(string provider, string arguments,
        string banner, string reprintedAnchor, string prompt, ScmCliRecognitionState expected)
    {
        var (prefix, spec) = await Spec(provider, arguments);
        var session = Session(banner, prompt);
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), Guid.NewGuid(), prefix, spec, session.Object, [], () => true);
        adapter.CliRecognition.State.Should().Be(expected);
        var version = adapter.CliRecognition.Version;
        SetScreen(session, reprintedAnchor, prompt);
        adapter.CliRecognition.State.Should().Be(expected, "a tokenless anchor must not flicker the classified state");
        adapter.CliRecognition.Version.Should().Be(version);
    }

    /// <summary>Ein nackter Anker bleibt ehrlich, solange die Versionszeile fehlt; ein späterer Bildschirm mit Version klassifiziert den Lauf, statt ihn in einem geratenen Zustand hängen zu lassen.</summary>
    [Fact]
    public async Task TokenlessAnchor_UpgradesWhenVersionAppears()
    {
        var (prefix, spec) = await Spec("Devin", "--permission-mode accept-edits --respect-workspace-trust false");
        var session = Session("Devin CLI\nbeta", "❭");
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), Guid.NewGuid(), prefix, spec, session.Object, [], () => true);
        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Unsupported);
        adapter.CliRecognition.Version.Should().BeNull();
        SetScreen(session, "Devin CLI\nv3000.11.92", "❭");
        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Supported);
        adapter.CliRecognition.Version.Should().Be(new Version(3000, 11, 92));
    }

    /// <summary>Ein Simulator-Banner ohne gebundenen SCM-Kanal meldet den Startvertrags-Grund (eine Shell ohne SCM-Modus), statt ein fehlendes Versionsbanner zu behaupten.</summary>
    [Fact]
    public async Task SimulatorShell_ReportsMissingChannelInsteadOfMissingBanner()
    {
        var spec = new TerminalSessionStartSpec { WorkingDirectory = _root };
        var session = Session("SCM_SIMULATOR_PROTOCOL_V1", "C:\\test>");
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), Guid.NewGuid(), "Softwareschmiede.KiSimulator", spec, session.Object, [], () => true);
        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Unknown);
        adapter.CliRecognition.ChannelReason.Should().Contain("Shell");
        var reason = ScmCliWaitReason.Describe(adapter.CliRecognition);
        reason.Should().Contain("Shell").And.NotContain("Versionsbanner");
        ScmCliWaitReason.IsConfirmable(reason).Should().BeFalse();
        var access = await adapter.CheckExchangeAccessAsync(Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName), TestContext.Current.CancellationToken);
        access.Status.Should().Be(ScmExchangeAccessStatus.Unknown);
    }

    /// <summary>Ein Präfix ohne Prompt-Format-Profil bleibt ehrlich unbekannt und kann nicht bestätigt werden.</summary>
    [Fact]
    public async Task UnknownCli_ReportsHonestReason()
    {
        var spec = new TerminalSessionStartSpec { WorkingDirectory = _root };
        var mock = Session("GitHub Copilot CLI", ">");
        var run = Guid.NewGuid();
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), run, "Softwareschmiede.GitHubCopilot", spec, mock.Object, [], () => true);
        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Unknown);
        adapter.CliRecognition.CliName.Should().BeNull();
        adapter.ConfirmReady(run).Should().BeFalse();
        var reason = ScmCliWaitReason.Describe(adapter.CliRecognition);
        reason.Should().Contain("unbekannt").And.Contain("Promptformat");
        ScmCliWaitReason.IsConfirmable(reason).Should().BeFalse();
        var access = await adapter.CheckExchangeAccessAsync(Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName), TestContext.Current.CancellationToken);
        access.Status.Should().Be(ScmExchangeAccessStatus.Unknown);
        mock.Verify(session => session.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Argumente, die effektive Rechte ändern können, werden nie über einen generischen positiven Standard akzeptiert.</summary>
    [Theory]
    [InlineData("Codex", "--sandbox read-only", ScmExchangeAccessStatus.Denied)]
    [InlineData("Codex", "--sandbox workspace-write --cd elsewhere", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Codex", "--sandbox workspace-write --profile unknown", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Codex", "--sandbox workspace-write -c features.shell_tool=false", ScmExchangeAccessStatus.Unknown)]
    [InlineData("ClaudeCli", "--permission-mode default", ScmExchangeAccessStatus.Unknown)]
    [InlineData("ClaudeCli", "--permission-mode plan", ScmExchangeAccessStatus.Unknown)]
    [InlineData("ClaudeCli", "--permission-mode acceptEdits --tools Read", ScmExchangeAccessStatus.Unknown)]
    [InlineData("ClaudeCli", "--permission-mode acceptEdits --settings unknown.json", ScmExchangeAccessStatus.Unknown)]
    [InlineData("ClaudeCli", "--permission-mode bypassPermissions", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust false", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--permission-mode dangerous", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--permission-mode bypass", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--permission-mode=dangerous", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--continue --permission-mode accept-edits", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--resume=session-123 --permission-mode accept-edits", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--sandbox --permission-mode accept-edits", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--model opus --permission-mode accept-edits", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "--permission-mode auto", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode smart", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode unknown-mode", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --config other.json", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --cloud", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --print", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --export out.json", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--prompt-file prompt.md --permission-mode accept-edits", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --respect-workspace-trust maybe", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits --resume session-123", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "--permission-mode accept-edits freeform-path", ScmExchangeAccessStatus.Unknown)]
    public async Task ActualStartSpec_RejectsOverridesWithoutMutatingThem(string provider, string arguments, ScmExchangeAccessStatus expected)
    {
        var (prefix, spec) = await Spec(provider, arguments);
        ScmCliAccessEvaluator.Evaluate(prefix, spec, Guid.NewGuid(), []).Status.Should().Be(expected);
        spec.Arguments.Should().Be(arguments);
    }

    /// <summary>Effective user/project rules survive evaluation byte-for-byte; restrictions beat CLI mode flags.</summary>
    [Theory]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"workspace-write\"", ScmExchangeAccessStatus.Supported)]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"read-only\"", ScmExchangeAccessStatus.Denied)]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"workspace-write\"\n[features]\nshell_tool = false", ScmExchangeAccessStatus.Denied)]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"workspace-write\"\n[profiles.unknown]\nsandbox_mode = \"workspace-write\"", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"workspace-write\"\n[projects.\"C:/work\"]\ntrust_level = \"trusted\"", ScmExchangeAccessStatus.Supported)]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"workspace-write\"\n[projects.'C:\\work']\ntrust_level = \"untrusted\"", ScmExchangeAccessStatus.Supported)]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"workspace-write\"\n[projects.\"C:/work\"]\nallow = true", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Codex", "config.toml", "sandbox_mode = \"workspace-write\"\n[projects.\"C:/work\"]\ntrust_level = \"maybe\"", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Codex", "requirements.toml", "sandbox_mode = \"workspace-write\"", ScmExchangeAccessStatus.Unknown)]
    [InlineData("ClaudeCli", "settings.json", "{\"permissions\":{\"defaultMode\":\"acceptEdits\"}}", ScmExchangeAccessStatus.Supported)]
    [InlineData("ClaudeCli", "settings.json", "{\"permissions\":{\"defaultMode\":\"acceptEdits\",\"deny\":[\"Write\"]}}", ScmExchangeAccessStatus.Denied)]
    [InlineData("ClaudeCli", "settings.json", "{\"permissions\":{\"defaultMode\":\"acceptEdits\",\"ask\":[\"Edit\"]}}", ScmExchangeAccessStatus.Denied)]
    [InlineData("ClaudeCli", "managed-settings.json", "{\"permissions\":{\"defaultMode\":\"acceptEdits\"}}", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "config.json", "{\"permissions\":{\"defaultMode\":\"accept-edits\"}}", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "config.json", "{\"permissionMode\":\"dangerous\"}", ScmExchangeAccessStatus.Supported)]
    [InlineData("Devin", "config.json", "{\"permissions\":{\"defaultMode\":\"accept-edits\",\"deny\":[\"Write\"]}}", ScmExchangeAccessStatus.Denied)]
    [InlineData("Devin", "config.json", "{\"permissions\":{\"defaultMode\":\"accept-edits\",\"ask\":[\"Edit\"]}}", ScmExchangeAccessStatus.Denied)]
    [InlineData("Devin", "config.json", "{\"permissions\":{\"defaultMode\":\"auto\"}}", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "config.json", "{\"hooks\":{\"pre-commit\":\"x\"},\"encoding\":{\"enforced\":\"UTF-8\"}}", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "config.json", "not json", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "config.json", "[1,2]", ScmExchangeAccessStatus.Unknown)]
    [InlineData("Devin", "managed-config.json", "{\"permissionMode\":\"dangerous\"}", ScmExchangeAccessStatus.Unknown)]
    public async Task ConfigurationFixtures_EnforceRestrictionsAndPreserveFiles(string provider, string fileName, string content, ScmExchangeAccessStatus expected)
    {
        var (prefix, spec) = await Spec(provider, "");
        var path = Path.Combine(_root, fileName);
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        ScmCliConfigurationFile[] files = [new(path, content)];
        ScmCliAccessEvaluator.Evaluate(prefix, spec, Guid.NewGuid(), files).Status.Should().Be(expected);
        (await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken)).Should().Equal(bytes);
    }

    /// <summary>Changed files or a new run invalidate previous access; readiness confirmation cannot restore access.</summary>
    [Theory]
    [InlineData("Codex", "sandbox_mode = \"workspace-write\"", "OpenAI Codex (v0.114.0)", "›")]
    [InlineData("ClaudeCli", "{\"permissions\":{\"defaultMode\":\"acceptEdits\"}}", "Claude Code v2.1.0", "❯")]
    [InlineData("Devin", "{\"permissions\":{\"defaultMode\":\"accept-edits\"}}", "Devin CLI\nv3000.11.92", "❭")]
    public async Task LivingRun_RequiresUnchangedCapturedConfiguration(string provider, string content, string banner, string prompt)
    {
        var (prefix, spec) = await Spec(provider, "");
        var path = Path.Combine(_root, provider == "Codex" ? "config.toml" : provider == "Devin" ? "config.json" : "settings.json");
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        await GitInit(_root);
        var current = true;
        var run = Guid.NewGuid();
        var session = Session(banner, prompt);
        // Dieser Test prüft die Konfigurations-Invalidierung; der separate Restricted-Child-Test beweist
        // die echte Sicherheitsgrenze. Hier führt ein deterministisches reguläres Tool dieselbe Probe aus.
        session.Setup(value => value.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string text, CancellationToken token) =>
            {
                // Im Konsolen-Modus fallen Übergabe und Turn zusammen: Die Probe-Ausführung
                // des simulierten Datei-Tools ist zugleich beide Phasen des Versandergebnisses.
                var probe = ScmDispatchFixture.CompleteProbeAsync(text, token);
                return new Softwareschmiede.Infrastructure.CliPromptSubmission(probe, probe);
            });
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), run, prefix, spec, session.Object, [new(path, content)], () => current);
        var channel = Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName);
        (await adapter.CheckExchangeAccessAsync(channel, TestContext.Current.CancellationToken)).Status.Should().Be(ScmExchangeAccessStatus.Unknown);
        session.Raise(value => value.BufferChanged += null, EventArgs.Empty);
        (await adapter.CheckExchangeAccessAsync(channel, TestContext.Current.CancellationToken)).Status.Should().Be(ScmExchangeAccessStatus.Supported);
        await File.AppendAllTextAsync(path, " ", TestContext.Current.CancellationToken);
        adapter.ConfirmReady(run).Should().BeTrue();
        (await adapter.CheckExchangeAccessAsync(channel, TestContext.Current.CancellationToken)).Status.Should().Be(ScmExchangeAccessStatus.Unknown);
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        (await adapter.CheckExchangeAccessAsync(channel, TestContext.Current.CancellationToken)).Status.Should().Be(ScmExchangeAccessStatus.Supported);
        current = false;
        adapter.ConfirmReady(run).Should().BeFalse();
        (await adapter.CheckExchangeAccessAsync(channel, TestContext.Current.CancellationToken)).Status.Should().Be(ScmExchangeAccessStatus.Unknown);
    }

    private async Task<(string Prefix, TerminalSessionStartSpec Spec)> Spec(string provider, string arguments)
    {
        var credentials = new Mock<ICredentialStore>(MockBehavior.Strict);
        credentials.Setup(value => value.GetCredential(It.IsAny<string>())).Returns((string?)null);
        credentials.Setup(value => value.GetCredential("Softwareschmiede." + provider + ".CommandLineParameters")).Returns(arguments);
        IAiPlugin plugin = provider switch
        {
            "Codex" => new CodexPlugin(credentials.Object, NullLogger<CodexPlugin>.Instance),
            "Devin" => new DevinPlugin(credentials.Object, NullLogger<DevinPlugin>.Instance),
            _ => new ClaudeCliPlugin(credentials.Object, NullLogger<ClaudeCliPlugin>.Instance),
        };
        return (plugin.PluginPrefix, await plugin.GetTerminalStartSpecAsync(_root));
    }

    private static Mock<ITerminalSession> Session(string banner, string prompt)
    {
        var buffer = new TerminalBuffer(120, 10);
        buffer.Apply(new TextWrittenEvent(banner));
        buffer.Apply(new CursorMovedEvent(2, 0, true));
        buffer.Apply(new TextWrittenEvent(prompt));
        var session = new Mock<ITerminalSession>();
        session.SetupGet(value => value.Buffer).Returns(buffer);
        session.SetupGet(value => value.Process).Returns(Process.GetCurrentProcess());
        // Die simulierte Sitzung hat keinen echten Transport: Die Probe gilt wie bisher mit dem
        // Schreibvorgang selbst als übernommen (Konsolen-Modus: Übergabe und Turn enden gemeinsam).
        session.Setup(value => value.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Softwareschmiede.Infrastructure.CliPromptSubmission.CreateCompleted());
        return session;
    }

    /// <summary>Entfernt nur den isolierten Fixture-Workspace; laufende Kindprozesse werden
    /// zuerst beendet und Restfehler nur diagnostisch gemeldet statt den Assert zu ueberdecken.</summary>
    public void Dispose() => TempDirectoryCleanup.DeleteBestEffort(_root, _restrictedChildren);
}
