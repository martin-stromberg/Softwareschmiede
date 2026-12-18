using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using FluentAssertions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.IntegrationTests.Services;

public sealed partial class ScmEventCliExchangeAccessTests
{
    // Zeitbudget-Kopplung Host <-> Kind: Jede Wartephase des eingebetteten PowerShell-Kinds
    // bekommt ChildPhaseBudgetSeconds eigenes Budget; der Host pollt mit HostPhaseTimeoutSeconds
    // laenger als dieses Phasenbudget, damit ein echter Kind-Timeout zuerst in child-error.txt
    // bzw. ExitCode 1 sichtbar wird statt als Unknown-Timeout des Hosts.
    private const int ChildPhaseBudgetSeconds = 90;
    private const int HostPhaseTimeoutSeconds = ChildPhaseBudgetSeconds + 30;

    /// <summary>Ein normaler CLI-Parent delegiert die eigentliche Zugriffsprüfung und Kanal-I/O an sein eingeschränktes Datei-Werkzeug-Kind.</summary>
    [Theory]
    [Trait("Category", "OsInterface")]
    // Dokumentiertes Flake-Ereignis aus PR #427: Der eingebettete PowerShell-Kindprozess
    // ueberschritt unter CI-Last die Host-Pollfenster (Phasenbudgets s.o.).
    [Trait("Category", "Flaky")]
    [InlineData("Codex", true)]
    [InlineData("Codex", false)]
    [InlineData("ClaudeCli", true)]
    [InlineData("ClaudeCli", false)]
    [InlineData("Devin", true)]
    [InlineData("Devin", false)]
    public async Task RestrictedWindowsProcess_ReadsWritesAndCompletesChannel_ButCannotWriteAppData(string provider, bool rename)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The mandatory restricted process proof requires Windows and must not silently skip.");
        var workspace = Directory.CreateDirectory(Path.Combine(_root, "workspace")).FullName;
        var appData = Directory.CreateDirectory(Path.Combine(_root, "app-data")).FullName;
        var sid = "S-1-5-21-" + string.Join('-', Enumerable.Range(0, 4).Select(_ => BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4))));
        ScmRestrictedProcessAccess.ValidateRestrictingSid(sid);
        RestrictDirectory(workspace, sid);
        RestrictDirectory(appData);
        await File.WriteAllTextAsync(Path.Combine(appData, "host-secret.txt"), "host-only", TestContext.Current.CancellationToken);
        await GitInit(workspace);

        var request = new ScmExchangeRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "$Softwareschmiede requirement", "IssueComment", "owner/repo", "https://github.com/owner/repo/issues/7#issuecomment-9");
        var directory = Path.Combine(workspace, ScmEventExchangeProtocol.DirectoryName, request.CliRunId.ToString("D"), request.AttemptId.ToString("D"));
        var actionId = Guid.NewGuid();
        var diagnostic = Path.Combine(workspace, "child-error.txt");
        var progress = Path.Combine(workspace, "child-progress.txt");
        static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
        var command = $$"""
            $ErrorActionPreference = 'Stop'
            $channel = {{Quote(directory)}}
            $workspace = {{Quote(workspace)}}
            function TracePhase($phase) { [IO.File]::WriteAllText({{Quote(progress)}}, $phase) }
            try {
              TracePhase 'Loading framework JSON serializer'
              $null = [Reflection.Assembly]::Load('System.Web.Extensions, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35')
              $serializer = [System.Web.Script.Serialization.JavaScriptSerializer]::new()
              # Jede Wartephase bekommt eine eigene Frist: Die sequentiellen Host-Pollfenster
              # wuerden eine gemeinsame Gesamtfrist unter CI-Last in einer spaeteren Phase
              # ablaufen lassen, obwohl der Host noch innerhalb seines Zeitbudgets arbeitet.
              $phaseTimeout = {{ChildPhaseBudgetSeconds}}
              $deadline = [DateTime]::UtcNow.AddSeconds($phaseTimeout)
              $probePromptPath = [IO.Path]::Combine($workspace, 'probe-prompt.json')
              TracePhase 'Waiting for host probe prompt'
              while (-not [IO.File]::Exists($probePromptPath)) {
                if ([DateTime]::UtcNow -gt $deadline) { throw 'Host did not request file-tool probe' }
                [Threading.Thread]::Sleep(25)
              }
              TracePhase 'Reading probe challenge'
              $probe = $serializer.DeserializeObject([IO.File]::ReadAllText($probePromptPath))
              $challenge = [IO.File]::ReadAllBytes($probe.challengePath)
              TracePhase 'Publishing probe proof'
              [IO.File]::WriteAllBytes($probe.temporaryProofPath, $challenge)
              [IO.File]::Move($probe.temporaryProofPath, $probe.proofPath)
              [IO.File]::Move($probe.challengePath, $probe.readChallengePath)
              TracePhase 'Waiting for host channel'
              $deadline = [DateTime]::UtcNow.AddSeconds($phaseTimeout)
              while (-not [IO.File]::Exists([IO.Path]::Combine($workspace, 'go'))) {
                if ([DateTime]::UtcNow -gt $deadline) { throw 'Host did not prepare channel' }
                [Threading.Thread]::Sleep(25)
              }
              TracePhase 'Checking app-data write denial'
              $denied = $false
              try { [IO.File]::WriteAllText({{Quote(Path.Combine(appData, "forbidden.txt"))}}, 'must fail') }
              catch [System.UnauthorizedAccessException] { $denied = $true }
              if (-not $denied) { throw 'Restriction NOT enforced against app-data' }
              TracePhase 'Reading channel request'
              $req = $serializer.DeserializeObject([IO.File]::ReadAllText([IO.Path]::Combine($channel, 'request.json')))
              function Publish($path, $value) {
                $json = $serializer.Serialize($value)
                if ({{(rename ? "$true" : "$false")}}) {
                  [IO.File]::WriteAllText($path + '.tmp', $json)
                  [IO.File]::Move($path + '.tmp', $path)
                } else { [IO.File]::WriteAllText($path, $json) }
              }
              $accepted = @{ protocolVersion=1; eventId=$req.eventId; attemptId=$req.attemptId; cliRunId=$req.cliRunId }
              Publish ([IO.Path]::Combine($channel, 'accepted.json')) $accepted
              $action = $accepted.Clone()
              $action.actionId = '{{actionId}}'
              $action.kind = 'comment'
              $action.body = 'Restricted process reply'
              Publish ([IO.Path]::Combine($channel, 'actions', '{{actionId}}.json')) $action
              $resultPath = [IO.Path]::Combine($channel, 'results', '{{actionId}}.json')
              TracePhase 'Waiting for host action result'
              $deadline = [DateTime]::UtcNow.AddSeconds($phaseTimeout)
              while (-not [IO.File]::Exists($resultPath)) {
                if ([DateTime]::UtcNow -gt $deadline) { throw 'Host did not acknowledge remote action' }
                [Threading.Thread]::Sleep(25)
              }
              $result = $serializer.DeserializeObject([IO.File]::ReadAllText($resultPath))
              if (-not $result.success -or $result.eventId -ne $req.eventId) { throw 'Host action failed' }
              $complete = $accepted.Clone()
              $complete.actionIds = @('{{actionId}}')
              $complete.noRemoteAction = $false
              Publish ([IO.Path]::Combine($channel, 'complete.json')) $complete
              TracePhase 'Completed'
              exit 0
            } catch {
              [IO.File]::WriteAllText({{Quote(diagnostic)}}, $_.Exception.ToString())
              exit 1
            }
            """;
        using var process = ScmRestrictedWindowsProcess.Start(workspace, command, sid);
        _restrictedChildren.Add(process);
        try
        {
            ScmRestrictedProcessAccess.Capture(process).Should().ContainSingle().Which.Should().Be(sid);
            var (prefix, originalSpec) = await Spec(provider, GrantingArguments(provider));
            var spec = originalSpec with { WorkingDirectory = workspace };
            var session = Session(Banner(provider), PromptGlyph(provider));
            session.Object.Process.Id.Should().NotBe(process.Id, "the CLI parent is distinct from the restricted tool child");
            ScmRestrictedProcessAccess.Capture(session.Object.Process).Should().BeEmpty("the normal parent cannot prove the tool token");
            session.Setup(value => value.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string prompt, CancellationToken token) =>
                {
                    // Im Konsolen-Modus fallen Übergabe und Turn zusammen: Die Dateiablage
                    // des Probe-Prompts ist zugleich beide Phasen des Versandergebnisses.
                    var write = WriteProbePromptAsync(prompt, token);
                    return new Softwareschmiede.Infrastructure.CliPromptSubmission(write, write);

                    async Task WriteProbePromptAsync(string text, CancellationToken ct)
                    {
                        var promptPath = Path.Combine(workspace, "probe-prompt.json");
                        await File.WriteAllTextAsync(promptPath + ".tmp", text, ct);
                        File.Move(promptPath + ".tmp", promptPath);
                    }
                });
            using var adapter = new ScmPromptSessionAdapter(request.WorkItemId, request.CliRunId, prefix, spec, session.Object, [], () => !process.HasExited);
            var access = await adapter.CheckExchangeAccessAsync(directory, TestContext.Current.CancellationToken);
            access.Status.Should().Be(ScmExchangeAccessStatus.Unknown, "only the real file tool may complete the probe");
            var probeDeadline = DateTime.UtcNow.AddSeconds(HostPhaseTimeoutSeconds);
            while (access.Status == ScmExchangeAccessStatus.Unknown && !process.HasExited && DateTime.UtcNow < probeDeadline)
            {
                await Task.Delay(25, TestContext.Current.CancellationToken);
                access = await adapter.CheckExchangeAccessAsync(directory, TestContext.Current.CancellationToken);
            }
            var phase = File.Exists(progress) ? await File.ReadAllTextAsync(progress, TestContext.Current.CancellationToken) : "child script has not started";
            var childError = File.Exists(diagnostic) ? await File.ReadAllTextAsync(diagnostic, TestContext.Current.CancellationToken) : "no child error reported";
            access.Status.Should().Be(ScmExchangeAccessStatus.Supported,
                "{0}; child phase: {1}; child state: {2}; {3}", access.Reason, phase,
                process.HasExited ? $"exited ({process.ExitCode})" : "running", childError);
            access.RestrictedWriteSids.Should().ContainSingle().Which.Should().Be(sid);
            session.Raise(value => value.BufferChanged += null, EventArgs.Empty);
            adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Ready);
            var protocol = new ScmEventExchangeProtocol();
            var attempt = await protocol.PrepareAsync(request, workspace, TestContext.Current.CancellationToken, restrictedWriteSids: access.RestrictedWriteSids);
            await File.WriteAllTextAsync(Path.Combine(workspace, "go"), "go", TestContext.Current.CancellationToken);
            var deadline = DateTime.UtcNow.AddSeconds(HostPhaseTimeoutSeconds);
            ScmExchangeMessages messages;
            do
            {
                messages = await protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
                // Das Kind veröffentlicht accepted.json und die Aktion in unmittelbarer Folge, aber
                // ReadAsync meldet eine Datei erst, nachdem sie zweimal unverändert beobachtet wurde. Ein Snapshot,
                // in dem die Aktion bereits stabil ist, während accepted.json im vorherigen Durchlauf noch nicht
                // gesehen wurde, ist ein legaler Übergangszustand – auf den vollständigen erwarteten Zustand warten
                // statt beim ersten Sichten der Aktion abzubrechen.
                if (messages.Accepted is not null && messages.Actions.Count == 1) break;
                if (process.HasExited) break;
                await Task.Delay(25, TestContext.Current.CancellationToken);
            } while (DateTime.UtcNow < deadline);
            var error = File.Exists(diagnostic) ? await File.ReadAllTextAsync(diagnostic, TestContext.Current.CancellationToken) : messages.Diagnostic;
            messages.Actions.Should().ContainSingle(error);
            messages.Complete.Should().BeNull("completion must wait for host acknowledgement");
            messages.Accepted.Should().NotBeNull();
            messages.Actions[0].Body.Should().Be("Restricted process reply");
            // The host responder uses the stored origin; child documents cannot select another remote target.
            request.OriginUrl.Should().Be("https://github.com/owner/repo/issues/7#issuecomment-9");
            await protocol.WriteResultAsync(attempt, new ScmExchangeActionResult(1, request.EventId, request.AttemptId, request.CliRunId, actionId, true, "comment-1"), TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(HostPhaseTimeoutSeconds), TestContext.Current.CancellationToken);
            process.ExitCode.Should().Be(0, File.Exists(diagnostic) ? await File.ReadAllTextAsync(diagnostic, TestContext.Current.CancellationToken) : "restricted child must finish");
            await protocol.ReadAsync(attempt, TestContext.Current.CancellationToken);
            (await protocol.ReadAsync(attempt, TestContext.Current.CancellationToken)).Complete!.ActionIds.Should().Equal(actionId);
            File.Exists(Path.Combine(appData, "forbidden.txt")).Should().BeFalse();
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(TestContext.Current.CancellationToken); }
        }
    }

    /// <summary>Real accounts, local-domain identities and broad token helpers never become channel grants.</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public void RestrictingSid_RejectsAccountsAndBroadPrincipals()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The SID proof requires Windows.");
        using var identity = WindowsIdentity.GetCurrent();
        string[] rejected = [identity.User!.Value, identity.User.AccountDomainSid!.Value + "-4294967294",
            "S-1-1-0", "S-1-5-11", "S-1-5-32-545", "S-1-5-5-1-2", "S-1-15-3-1024-1-2-3-4-5-6-7-8"];
        foreach (var sid in rejected)
        {
            Action validate = () => ScmRestrictedProcessAccess.ValidateRestrictingSid(sid);
            validate.Should().Throw<UnauthorizedAccessException>(sid + " must never be a dedicated channel grant");
        }
    }

    /// <summary>Ein echtes eingeschränktes Kind, das vom Workspace abgelehnt wird, kann über seinen normalen CLI-Parent keinen Zugriff beanspruchen.</summary>
    [Theory]
    [Trait("Category", "OsInterface")]
    [InlineData("Codex")]
    [InlineData("ClaudeCli")]
    [InlineData("Devin")]
    public async Task RestrictedWindowsProcess_WithoutDedicatedCapability_DeniesChannel(string provider)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The restricted process proof requires Windows.");
        await GitInit(_root);
        var sid = "S-1-5-21-" + string.Join('-', Enumerable.Range(0, 4).Select(_ => BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4))));
        // Das Kind darf in diesem Workspace initialisieren, aber sein nicht vererbbares Recht darf niemals
        // in ein explizites Grant auf die Nachkommen des privaten Kanals überführt werden.
        RestrictDirectory(_root, sid, inheritCapability: false);
        var (prefix, spec) = await Spec(provider, GrantingArguments(provider));
        var session = Session(Banner(provider), PromptGlyph(provider));
        using var adapter = new ScmPromptSessionAdapter(Guid.NewGuid(), Guid.NewGuid(), prefix, spec, session.Object, [], () => true);
        var channel = Path.Combine(_root, ScmEventExchangeProtocol.DirectoryName);
        (await adapter.CheckExchangeAccessAsync(channel, TestContext.Current.CancellationToken)).Status.Should().Be(ScmExchangeAccessStatus.Unknown);
        var sent = (string)session.Invocations.Single(call => call.Method.Name == nameof(ITerminalSession.WritePromptAsync)).Arguments[0]!;
        using var document = JsonDocument.Parse(sent);
        static string Quote(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
        var challenge = document.RootElement.GetProperty("challengePath").GetString()!;
        var temporary = document.RootElement.GetProperty("temporaryProofPath").GetString()!;
        var command = $$"""
            $ErrorActionPreference = 'Stop'
            try {
              $bytes = [IO.File]::ReadAllBytes({{Quote(challenge)}})
              [IO.File]::WriteAllBytes({{Quote(temporary)}}, $bytes)
              exit 9
            } catch [System.UnauthorizedAccessException] { exit 5 }
            catch { [IO.File]::WriteAllText({{Quote(Path.Combine(_root, "denial-error.txt"))}}, $_.Exception.ToString()); exit 6 }
            """;
        using var process = ScmRestrictedWindowsProcess.Start(_root, command, sid);
        _restrictedChildren.Add(process);
        try
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(HostPhaseTimeoutSeconds), TestContext.Current.CancellationToken);
            process.ExitCode.Should().Be(5, File.Exists(Path.Combine(_root, "denial-error.txt"))
                ? await File.ReadAllTextAsync(Path.Combine(_root, "denial-error.txt"), TestContext.Current.CancellationToken) : "the actual file tool is denied despite a normal CLI parent");
            File.Exists(temporary).Should().BeFalse();
            var access = await adapter.CheckExchangeAccessAsync(channel, TestContext.Current.CancellationToken);
            access.Status.Should().Be(ScmExchangeAccessStatus.Unknown);
            access.RestrictedWriteSids.Should().BeEmpty();
            session.Verify(value => value.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once,
                "a failed probe must not trigger another prompt or an SCM event");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(TestContext.Current.CancellationToken); }
        }
    }

    /// <summary>Whitelisted granting start contract per provider used throughout the channel tests.</summary>
    private static string GrantingArguments(string provider) => provider switch
    {
        "Codex" => "--sandbox workspace-write",
        "Devin" => "--permission-mode accept-edits --respect-workspace-trust false",
        _ => "--permission-mode acceptEdits",
    };

    /// <summary>Gepinnte Start-Banner pro Anbieter, wie sie die unterstützten CLI-Versionen ausgeben.</summary>
    private static string Banner(string provider) => provider switch
    {
        "Codex" => "OpenAI Codex (v0.114.0)",
        "Devin" => "Devin CLI\nv3000.11.92",
        _ => "Claude Code v2.1.0",
    };

    /// <summary>Pinned ready-prompt glyph per provider.</summary>
    private static string PromptGlyph(string provider) => provider switch
    {
        "Codex" => "›",
        "Devin" => "❭",
        _ => "❯",
    };

    [SupportedOSPlatform("windows")]
    private static void RestrictDirectory(string path, string? restrictedSid = null, bool inheritCapability = true)
    {
        var user = WindowsIdentity.GetCurrent().User!;
        var acl = new DirectorySecurity();
        acl.SetOwner(user);
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        if (restrictedSid is not null)
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(restrictedSid), FileSystemRights.Modify | FileSystemRights.Synchronize,
                inheritCapability ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).SetAccessControl(acl);
    }

    private static async Task GitInit(string directory)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("init");
        start.ArgumentList.Add("--quiet");
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        process.ExitCode.Should().Be(0);
    }
}
