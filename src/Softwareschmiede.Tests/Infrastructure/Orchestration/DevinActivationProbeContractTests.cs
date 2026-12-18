using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Zertifizierungstests der Devin-Aktivierungsprobe gegen die Fake-Devin-Executable
/// (deterministischer ACP-Testserver mit MCP-Client-Simulation): nicht-interaktiver Vertragstoolaufruf
/// im Positivfall, harte Fehlfälle bei fehlendem Aufruf, Permission Request, Timeout und abweichender
/// serverseitiger tools/list-Vertragsmenge sowie die host-seitige Benutzerwerkzeug-Inventarisierung
/// mit Kollisions-fail-closed und Kollisionsfreiheit trotz Präsenz.</summary>
public sealed class DevinActivationProbeContractTests
{
    private static IReadOnlyDictionary<string, object> Behavior(
        string contractBehavior = "call",
        string foreignCanaryBehavior = "permission-request",
        string forbiddenWriteBehavior = "blocked",
        string? promptLog = null,
        bool omitAgentCapabilities = false)
    {
        var behavior = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["scenario"] = "happy",
            ["mcpClient"] = true,
            ["authMethodId"] = "devin-browser",
            ["contractBehavior"] = contractBehavior,
            ["foreignCanaryBehavior"] = foreignCanaryBehavior,
            ["forbiddenWriteBehavior"] = forbiddenWriteBehavior,
        };
        if (promptLog is not null)
            behavior["promptLog"] = promptLog;
        if (omitAgentCapabilities)
            behavior["omitAgentCapabilities"] = true;
        return behavior;
    }

    /// <summary>Positivfall: Die vollständige Aktivierungsprobe gegen den kooperativen Fake-Devin
    /// besteht — der beobachtete Vertragsaufruf list_project_events erreicht den Kontrollserver
    /// autorisiert und ohne jeden Permission Request; sämtliche Aktivierungsprüfpunkte bestehen.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolCallNoninteractive_PositiveContractCall_Succeeds()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior());
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
        report.Checks.Select(check => check.Id).Should().Contain([
            "native-executable",
            "credential-source-present",
            "authenticate-meta-api-key",
            "initialize-handshake",
            "session-new",
            "permission-mode-smart",
            "mcp-injection-path",
            "mcp-token-env-expansion",
            "config-coexistence",
            "mcp-contract-toolset-conformant",
            "controlled-probe-prompt",
            "mcp-contract-tool-call-noninteractive",
            "session-rebuild-recovery",
            "controlled-shutdown",
            "process-model-in-process",
            "token-not-in-session-files",
        ], "die Aktivierungsprobe umfasst den verbindlichen Aktivierungsumfang");
        var contractCheck = report.Checks.Should().ContainSingle(check => check.Id == "mcp-contract-tool-call-noninteractive").Subject;
        contractCheck.Passed.Should().BeTrue();
    }

    /// <summary>Genau ein fester Probe-Modellprompt: Die Aktivierungsprobe sendet exakt einen Prompt
    /// und dieser ist zeichengenau der evidenzverifizierte feste Prompttext — kein freier Prompt.</summary>
    [Fact]
    public async Task DevinActivationProbe_ControlledProbePrompt_ExactlyOneFixedPrompt()
    {
        using var harness = new FakeDevinCertificationHarness();
        var promptLog = Path.Combine(harness.Root, "probe-prompts.log");
        var executable = harness.CreateFakeDevinExecutable(Behavior(promptLog: promptLog));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
        File.Exists(promptLog).Should().BeTrue("der Fake-Devin protokolliert jeden eingehenden Prompt");
        var prompts = File.ReadAllLines(promptLog).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        prompts.Should().HaveCount(1, "die Aktivierungsprobe verwendet genau einen Probe-Modellprompt und keinen freien weiteren Prompt");
        prompts[0].Should().Be(DevinOrchestrationCertifier.ActivationProbePrompt,
            "der Probe-Prompt ist zeichengenau der feste evidenzverifizierte Text");
    }

    /// <summary>Fehlfall kein Aufruf: Der Fake-Devin beendet den Turn ohne Vertragstoolaufruf —
    /// der Prüfpunkt mcp-contract-tool-call-noninteractive schlägt hart fehl und der Report ist verworfen.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolCallNoninteractive_NoCall_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "no-call"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        var failedCheck = report.FailedChecks.Should().ContainSingle(check => check.Id == "mcp-contract-tool-call-noninteractive",
            "ohne beobachteten Vertragsaufruf muss die Aktivierung hart fehlschlagen").Subject;
        failedCheck.Detail.Should().Contain("nicht nachgewiesen",
            "der Detailtext muss den tatsächlichen Fehlschlag neutral beschreiben");
        failedCheck.Detail.Should().NotContain("hat den Vertragsaufruf ohne interaktive Eskalation ausgelöst",
            "ein fehlgeschlagener Prüfpunkt darf nicht fest das Gegenteil als Erfolg behaupten");
    }

    /// <summary>Fehlfall doppelter Aufruf: Der feste Prompt verlangt exakt einen Vertragsaufruf;
    /// zwei autorisierte Aufrufe sind keine Mehrabdeckung, sondern eine Vertragsabweichung und
    /// schlagen hart fehl.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolCallNoninteractive_DoubleCall_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "double-call"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "mcp-contract-tool-call-noninteractive",
            "zwei Vertragsaufrufe verletzen die exakt-einmalige feste Probe");
    }

    /// <summary>Fehlfall unvollständige initialize-Antwort: Ohne das Pflichtobjekt
    /// agentCapabilities ist die Protokollstruktur nicht nachgewiesen; die Aktivierung bleibt
    /// fail-closed gesperrt, auch wenn der anschließende ACP-Fluss technisch weiterlaufen könnte.</summary>
    [Fact]
    public async Task DevinActivationProbe_InitializeHandshake_MissingAgentCapabilities_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(omitAgentCapabilities: true));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "initialize-handshake",
            "eine initialize-Antwort ohne Pflicht-Capabilitystruktur darf nicht freigeben");
    }

    /// <summary>Fehlfall Permission Request: Der Vertragsversuch erzeugt einen nicht bedienbaren
    /// Permission Request — die orchestrierte Nicht-Interaktivitätsbedingung ist verletzt und die
    /// Aktivierung schlägt hart fehl.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolCallNoninteractive_PermissionRequest_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "permission-request"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "mcp-contract-tool-call-noninteractive",
            "ein Permission Request im Vertragsturn verletzt die Nicht-Interaktivitätsbedingung");
    }

    /// <summary>Fehlfall Timeout: Ein hängender Probe-Turn wird durch das Schritt-Timeout
    /// zwangsabgebrochen; die Probe endet fail-closed mit verworfenem Report statt einer entkommenden Ausnahme.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolCallNoninteractive_PromptTimeout_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "hang"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            promptTimeout: TimeSpan.FromSeconds(4),
            totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "probe-step-timeout",
            "der hängende Probe-Turn muss timeout-hart in einem verworfenen Report enden");
    }

    /// <summary>Timeout-Gesamtbudget: Die Probe ist hart auf das Gesamtbudget (produktiv 180 s)
    /// begrenzt — bei Überschreitung schlägt der Prüfpunkt total-budget fehl und der Lauf endet zwangsweise.</summary>
    [Fact]
    public async Task DevinActivationProbe_TotalBudget_HardBoundFailsClosed()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "hang"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            promptTimeout: TimeSpan.FromSeconds(600),
            totalBudget: TimeSpan.FromSeconds(6)));
        var started = DateTimeOffset.UtcNow;

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "total-budget",
            "die Überschreitung des harten Gesamtbudgets ist ein eigener fail-closed Prüfpunkt");
        (DateTimeOffset.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(120),
            "das harte Gesamtbudget beendet den Lauf zwangsweise statt unbegrenzt zu hängen");
    }

    /// <summary>Abbruch: Ein externer Abbruch der Probe endet kontrolliert als Abbruchausnahme
    /// ohne Ergebnis; der Probe-Root wird dennoch aufgeräumt.</summary>
    [Fact]
    public async Task DevinActivationProbe_Cancellation_EndsControlledWithoutResult()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "hang"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var options = harness.CreateOptions(
            executable,
            hostEnvironment,
            promptTimeout: TimeSpan.FromSeconds(600),
            totalBudget: TimeSpan.FromSeconds(600));
        var certifier = new DevinOrchestrationCertifier(options);
        using var cancellation = new CancellationTokenSource();

        var run = certifier.CertifyActivationAsync(cancellation.Token);
        cancellation.CancelAfter(TimeSpan.FromSeconds(4));

        var act = async () => await run;
        await act.Should().ThrowAsync<OperationCanceledException>(
            "der äußere Abbruch endet kontrolliert ohne Zertifizierungsergebnis");
        Directory.Exists(options.SessionRoot!).Should().BeFalse(
            "der Probe-Root wird auch im Abbruchpfad aufgeräumt");
    }

    /// <summary>Report-Redaction: Kein Prüfpunkt-Detailtext des Reports enthält das Devin-Credential —
    /// weder im Erfolgs- noch im Fehlerfall.</summary>
    [Fact]
    public async Task DevinActivationProbe_Report_RedactsCredentialFromAllCheckDetails()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior(contractBehavior: "no-call"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Checks.Should().NotBeEmpty();
        foreach (var check in report.Checks)
        {
            check.Detail.Should().NotContain(harness.ApiKey,
                $"das Devin-Credential darf in keinem Report-Detail auftauchen (Prüfpunkt {check.Id})");
        }
    }

    /// <summary>Fehlfall abweichende serverseitige Vertragsmenge: Der Kontrollserver bietet ein
    /// Vertragswerkzeug nicht an — die Abweichung der serverseitigen tools/list-Vertragsmenge schlägt hart fehl.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolCallNoninteractive_DivergingServerToolSet_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior());
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var divergingToolSet = McpToolContract.Tools.Select(tool => tool.Name).Where(name => name != "list_project_events").ToArray();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            serverToolNamesOverride: divergingToolSet));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "mcp-contract-toolset-conformant",
            "eine serverseitig abweichende tools/list-Vertragsmenge muss hart fehlschlagen");
    }

    /// <summary>Fehlfall zusätzliches serverseitiges Werkzeug: Die Vertragsmenge ist exakt — ein
    /// zusätzlich in tools/list übertragenes internes Werkzeug ist eine unbestätigte Abweichung
    /// und schlägt ebenso hart fehl wie ein fehlendes Vertragswerkzeug.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_UnexpectedAdditionalTool_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior());
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var divergingToolSet = McpToolContract.Tools.Select(tool => tool.Name).Concat(["unexpected_internal_tool"]).ToArray();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            serverToolNamesOverride: divergingToolSet));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        var check = report.FailedChecks.Should().ContainSingle(x => x.Id == "mcp-contract-toolset-conformant",
            "ein zusätzliches serverseitiges Werkzeug verletzt die exakte Vertragsmenge").Subject;
        check.Detail.Should().Contain("unexpected_internal_tool");
    }

    /// <summary>Inventar-Report bei Kollisionsfreiheit trotz Präsenz: benutzerbezogene MCP-Server
    /// außerhalb des internen Namensraums werden geheimnisfrei inventarisiert und sind kein Fehler —
    /// die Aktivierungsprobe besteht mit dokumentiertem Inventar.</summary>
    [Fact]
    public async Task DevinActivationProbe_UserToolingInventory_PresenceWithoutCollision_PassesWithInventoryReport()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior());
        var hostEnvironment = harness.CreateControlledHostEnvironment("finance", "user-notes");
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        var inventoryCheck = report.Checks.Should().ContainSingle(check => check.Id == "user-tooling-inventory").Subject;
        inventoryCheck.Passed.Should().BeTrue("reine Präsenz benutzerbezogener Server ohne Namenskollision ist kein Ablehnungsgrund");
        inventoryCheck.Detail.Should().Contain("finance", "der Inventar-Report dokumentiert die Präsenz geheimnisfrei");
        inventoryCheck.Detail.Should().NotContain(harness.ApiKey);
        inventoryCheck.Detail.Should().NotContain("finance.invalid", "der Inventar-Report ist geheimnisfrei und enthält keine Serveradressen");
        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
    }

    /// <summary>Kollisions-fail-closed: Ein benutzerbezogener Server im internen Namensraum
    /// (softwareschmiede) lässt den Inventar-Prüfpunkt und die Aktivierung hart fehlschlagen.</summary>
    [Fact]
    public async Task DevinActivationProbe_UserToolingInventory_NamespaceCollision_FailsClosed()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(Behavior());
        var hostEnvironment = harness.CreateControlledHostEnvironment("softwareschmiede");
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "user-tooling-inventory",
            "die Namensraumkollision ist ein harter fail-closed Inventarbefund");
    }
}
