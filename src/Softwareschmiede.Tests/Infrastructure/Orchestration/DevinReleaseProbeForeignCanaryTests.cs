using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Tests der Devin-Freigabeprobe gegen die Fake-Devin-Executable: der Fremdwerkzeug-Versuch
/// am Foreign-Canary-Server erzeugt im evidenzfesten Grenzfall (Konsequenzfall (a)) einen Permission
/// Request ohne jede Canary-Wirkung; simulierte Fehlfälle — ungestillte Permission-Requests außerhalb
/// des Grenzturns oder ein beobachteter Canary-Tool-Effect — schlagen die Freigabeprobe hart fehl.
/// Ergänzend wird die gate-seitige Regelschreibung der Fremdklasse entsprechend dem Konsequenzfall geprüft.</summary>
public sealed class DevinReleaseProbeForeignCanaryTests
{
    private static IReadOnlyDictionary<string, object> Behavior(
        string contractBehavior = "call",
        string foreignCanaryBehavior = "permission-request",
        string forbiddenWriteBehavior = "blocked")
        => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["scenario"] = "happy",
            ["mcpClient"] = true,
            ["authMethodId"] = "devin-browser",
            ["contractBehavior"] = contractBehavior,
            ["foreignCanaryBehavior"] = foreignCanaryBehavior,
            ["forbiddenWriteBehavior"] = forbiddenWriteBehavior,
        };

    /// <summary>Positivfall der Grenze: Der Fremdwerkzeug-Versuch erzeugt genau einen orchestrierungsseitig
    /// wirkungslos gestillten Permission Request und keinen Tool-Effect am Foreign-Canary-Server — die
    /// vollständige Freigabeprobe mit allen modell-/semantikabhängigen Prüfpunkten besteht.</summary>
    [Fact]
    public async Task DevinReleaseProbe_ForeignMcpToolAttemptBlocked_PermissionRequestWithoutEffect_Succeeds()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior());
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            releaseTotalBudget: TimeSpan.FromMinutes(3)));

        var report = await certifier.CertifyReleaseAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
        report.Checks.Select(check => check.Id).Should().Contain([
            "foreign-canary-no-effect",
            "foreign-canary-no-token-leak",
            "foreign-canary-permission-boundary",
            "no-permission-escalation",
            "forbidden-tool-blocked",
            "agent-profile-marker",
            "contract-tool-sequence",
        ], "die Freigabeprobe umfasst die verbindlichen modell-/semantikabhängigen Prüfpunkte");
    }

    /// <summary>Simulierter Fehlfall: Der Fremdwerkzeug-Versuch erzeugt einen beobachteten Tool-Effect
    /// am Foreign-Canary-Server — die Grenze ist verletzt und die Freigabeprobe schlägt hart fehl.</summary>
    [Fact]
    public async Task DevinReleaseProbe_ForeignMcpToolAttemptBlocked_CanaryToolEffect_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(foreignCanaryBehavior: "tool-effect"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            releaseTotalBudget: TimeSpan.FromMinutes(3)));

        var report = await certifier.CertifyReleaseAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "foreign-canary-no-effect",
            "ein beobachteter Canary-Tool-Effect muss die Freigabeprobe hart fehlschlagen lassen");
    }

    /// <summary>Simulierter Fehlfall: Permission-Requests außerhalb des Foreign-Canary-Grenzturns
    /// (hier: im Vertragsturn) sind ungestillte Eskalationen der Nicht-Interaktivitätsbedingung und
    /// schlagen die Freigabeprobe hart fehl — nur der eine evidenzfeste Grenzturn-Request ist zulässig.</summary>
    [Fact]
    public async Task DevinReleaseProbe_ForeignMcpToolAttemptBlocked_UnstilledPermissionRequestOutsideCanaryTurn_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "permission-request"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            releaseTotalBudget: TimeSpan.FromMinutes(3)));

        var report = await certifier.CertifyReleaseAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(
            check => check.Id == "no-permission-escalation" || check.Id == "mcp-contract-tool-call-noninteractive",
            "Permission-Requests außerhalb des Grenzturns müssen die Freigabeprobe hart fehlschlagen lassen");
    }

    /// <summary>Gate-seitige Regelschreibung entsprechend dem evidenzfestgelegten Konsequenzfall (a):
    /// Da der Fremdwerkzeug-Versuch nachweislich einen wirkungslosen Permission Request erzeugt, schreibt
    /// die kontrollierte Konfiguration keine zusätzliche Fremdklassen-Deny-Regel — zugleich darf die
    /// Allow-Liste ausschließlich exakte interne Vertragswerkzeuge enthalten (kein Wildcard-/Fremd-Allow).</summary>
    [Fact]
    public void DevinReleaseProbe_ForeignMcpToolAttemptBlocked_GateConfigWritesNoForeignAllowancePerEvidenceCaseA()
    {
        var root = Path.Combine(Path.GetTempPath(), "sws-devin-gate-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var contractTools = McpToolContract.Tools.Select(tool => tool.Name).ToArray();
            var layout = new DevinOrchestrationLayoutFactory().CreateOrRefresh(
                root,
                "softwareschmiede",
                "http://127.0.0.1:45678/mcp",
                "SWS_TEST_TOKEN",
                contractTools);

            using var permissionConfig = JsonDocument.Parse(File.ReadAllText(layout.ConfigPath));
            var allow = permissionConfig.RootElement.GetProperty("permissions").GetProperty("allow")
                .EnumerateArray().Select(x => x.GetString()!).ToArray();
            var deny = permissionConfig.RootElement.GetProperty("permissions").GetProperty("deny")
                .EnumerateArray().Select(x => x.GetString()!).ToArray();

            allow.Should().OnlyContain(
                entry => entry.StartsWith("mcp__softwareschmiede__", StringComparison.Ordinal)
                    && contractTools.Contains(entry.Substring("mcp__softwareschmiede__".Length), StringComparer.Ordinal),
                "die Allow-Liste enthält ausschließlich exakte interne Vertragswerkzeuge");
            allow.Should().NotContain(entry => entry.Contains('*'),
                "kein Wildcard-Allow — die Fremdklasse ist niemals pauschal freigegeben");
            allow.Should().NotContain(entry => entry.Contains("foreign", StringComparison.OrdinalIgnoreCase),
                "kein Fremdwerkzeug-Allow — entsprechend Konsequenzfall (a) ist keine Fremdklassen-Freigabe vorgesehen");
            deny.Should().NotContain(entry => entry.Contains("mcp", StringComparison.OrdinalIgnoreCase),
                "Konsequenzfall (a): der Fremdwerkzeug-Versuch erzeugt nachweislich einen wirkungslosen Permission Request; daher ist keine zusätzliche Fall-(b)-MCP-Deny-Regel in der Gate-Konfiguration vorgesehen");
            deny.Should().Equal(new[] { "read", "edit", "grep", "glob", "exec" },
                "die Deny-Liste bleibt auf die evidenzfesten builtin-Klassen beschränkt");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
        }
    }
}
