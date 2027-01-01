using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Fokussierte Zertifizierungstests des Aktivierungsprüfpunkts
/// mcp-contract-toolset-conformant gegen die Fake-Devin-Executable: moderne Discover-only- und
/// lazy-tools/list-CLI-Generationen mit evidenzassertiertem tatsächlichem CLI-Request-Profil,
/// prompt-nichtkonforme Argumente sowie divergierende serverseitige Vertragsmengen — nachgewiesen
/// über die certifier-eigene autorisierte Host-Wire-Probe tools/list mit clientseitig
/// deserialisierter Wire-Antwort.</summary>
public sealed class DevinActivationProbeTests_ContractToolset
{
    /// <summary>Regressionstest zu Issue #581: Eine moderne Discover-only-CLI sendet beim
    /// Sessionaufbau früh autorisiert server/discover, niemals initialize oder tools/list, und ruft
    /// das Vertragswerkzeug im Probe-Turn direkt per tools/call auf. Der Test assertiert über die
    /// Observation-Evidence das tatsächliche CLI-Request-Profil (die Host-Wire-Probe ausgenommen),
    /// damit ein ignoriertes oder fehlerhaft eingelesenes mcpHandshake-Feld den Test niemals
    /// versehentlich im Legacy-Modus bestehen lässt.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_DiscoverOnlyModernCli_Succeeds()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(FakeDevinCertificationBehavior.Create(), mcpHandshake: "discover-only");
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var capturedEvidence = new List<DevinOrchestrationCertifierObservationEvidence>();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            observationEvidenceObserver: evidence => capturedEvidence.Add(evidence)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
        var contractCheck = report.Checks.Should().ContainSingle(check => check.Id == "mcp-contract-toolset-conformant").Subject;
        contractCheck.Passed.Should().BeTrue("die moderne Discover-only-CLI ohne jede tools/list-Enumeration muss den Vertragsprüfpunkt bestehen");

        capturedEvidence.Should().HaveCount(1, "die Observation-Evidence wird genau einmal vor dem Server-Dispose erfasst");
        var cliRequests = capturedEvidence[0].FinalRequests.Where(x => !x.IsCertifierHostProbe).ToArray();
        cliRequests.Should().NotBeEmpty("die CLI hat den Kontrollserver tatsächlich kontaktiert");

        cliRequests[0].Method.Should().Be("server/discover",
            "der früheste CLI-Kontakt einer Discover-only-CLI ist das moderne server/discover beim Sessionaufbau");
        cliRequests[0].AuthorizationMatchesExpected.Should().BeTrue(
            "der frühe server/discover-Erstkontakt ist autorisiert");
        cliRequests.Should().NotContain(x => x.Method == "initialize",
            "eine Discover-only-CLI sendet niemals initialize — sonst läge der Legacy-/lazy-Handshake vor und der Regressionstest wäre ohne Aussage");
        cliRequests.Should().NotContain(x => x.Method == "tools/list",
            "eine Discover-only-CLI enumeriert niemals tools/list — die einzige tools/list-Beobachtung des Laufs ist die ausgenommene Host-Wire-Probe");

        var firstDiscoverIndex = IndexOf(cliRequests, x => x.Method == "server/discover" && x.AuthorizationMatchesExpected);
        var conformantCallIndex = IndexOf(cliRequests, x => x.Method == "tools/call"
            && x.AuthorizationMatchesExpected
            && x.ToolName == "list_project_events"
            && DevinOrchestrationCertifier.HasPromptConformantContractArguments(x.ToolArguments));
        conformantCallIndex.Should().BeGreaterThanOrEqualTo(0, "der direkte autorisierte Vertragsaufruf wurde beobachtet");
        conformantCallIndex.Should().BeGreaterThan(firstDiscoverIndex,
            "der direkte tools/call folgt in der Request-Reihenfolge auf den frühen server/discover-Erstkontakt");
        cliRequests[conformantCallIndex].TimestampUtc.Should().BeOnOrAfter(cliRequests[firstDiscoverIndex].TimestampUtc,
            "der Zeitstempel des Vertragsaufrufs ist nicht älter als der des server/discover-Erstkontakts");
    }

    /// <summary>Regressionstest zum verfrühten Auswertungszeitpunkt: Eine CLI mit frühem
    /// initialize-Erstkontakt, aber lazy tools/list-Enumeration erst im ersten Werkzeugturn
    /// muss bestehen, weil die Vertragsauswertung erst nach dem Probe-Prompt-Turn erfolgt.
    /// Der Test assertiert über die Observation-Evidence die nachweisbare Reihenfolge
    /// initialize → lazy tools/list → tools/call sowie die Einmaligkeit der Enumeration,
    /// damit ein ignoriertes mcpHandshake-Feld im Legacy-Modus (frühe Enumeration je Prozess)
    /// niemals versehentlich grün wird.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_LazyToolsListAfterProbePrompt_Succeeds()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(FakeDevinCertificationBehavior.Create(), mcpHandshake: "lazy");
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var capturedEvidence = new List<DevinOrchestrationCertifierObservationEvidence>();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            observationEvidenceObserver: evidence => capturedEvidence.Add(evidence)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
        var contractCheck = report.Checks.Should().ContainSingle(check => check.Id == "mcp-contract-toolset-conformant").Subject;
        contractCheck.Passed.Should().BeTrue("eine lazy erst im Werkzeugturn enumerierende CLI muss den Vertragsprüfpunkt bestehen");

        capturedEvidence.Should().HaveCount(1, "die Observation-Evidence wird genau einmal vor dem Server-Dispose erfasst");
        var cliRequests = capturedEvidence[0].FinalRequests.Where(x => !x.IsCertifierHostProbe).ToArray();
        cliRequests.Should().NotBeEmpty("die CLI hat den Kontrollserver tatsächlich kontaktiert");

        cliRequests[0].Method.Should().Be("initialize",
            "der früheste CLI-Kontakt einer lazy CLI ist der autorisierte initialize-Erstkontakt beim Sessionaufbau");
        cliRequests[0].AuthorizationMatchesExpected.Should().BeTrue(
            "der frühe initialize-Erstkontakt ist autorisiert");

        var toolsListRequests = cliRequests
            .Select((observation, index) => (observation, index))
            .Where(x => x.observation.Method == "tools/list")
            .ToArray();
        toolsListRequests.Should().HaveCount(1,
            "die lazy Enumeration erfolgt genau einmal im ersten Werkzeugturn; eine Legacy-CLI würde je Prozess früh enumerieren und damit zwei tools/list-Beobachtungen erzeugen");
        toolsListRequests[0].observation.AuthorizationMatchesExpected.Should().BeTrue(
            "die lazy tools/list-Enumeration ist autorisiert");

        var firstInitializeIndex = IndexOf(cliRequests, x => x.Method == "initialize" && x.AuthorizationMatchesExpected);
        var toolsListIndex = toolsListRequests[0].index;
        var conformantCallIndex = IndexOf(cliRequests, x => x.Method == "tools/call"
            && x.AuthorizationMatchesExpected
            && x.ToolName == "list_project_events"
            && DevinOrchestrationCertifier.HasPromptConformantContractArguments(x.ToolArguments));
        conformantCallIndex.Should().BeGreaterThanOrEqualTo(0, "der autorisierte Vertragsaufruf wurde beobachtet");
        toolsListIndex.Should().BeGreaterThan(firstInitializeIndex,
            "die lazy tools/list liegt in der Request-Reihenfolge nach dem frühen initialize-Erstkontakt");
        conformantCallIndex.Should().BeGreaterThan(toolsListIndex,
            "die lazy tools/list liegt in der Request-Reihenfolge vor dem ersten Vertragsaufruf des Werkzeugturns");
        (conformantCallIndex - toolsListIndex).Should().Be(1,
            "die lazy Enumeration ist unmittelbar an den Werkzeugturn gebunden: kein weiterer MCP-Request liegt zwischen tools/list und dem ersten tools/call");
        cliRequests[toolsListIndex].TimestampUtc.Should().BeOnOrAfter(cliRequests[firstInitializeIndex].TimestampUtc,
            "der Zeitstempel der lazy Enumeration ist nicht älter als der des initialize-Erstkontakts");
        cliRequests[conformantCallIndex].TimestampUtc.Should().BeOnOrAfter(cliRequests[toolsListIndex].TimestampUtc,
            "der Zeitstempel des Vertragsaufrufs ist nicht älter als der der lazy Enumeration");
    }

    /// <summary>Fehlfall prompt-nichtkonforme Argumente: Der Vertragsaufruf mit dem schema-gültigen,
    /// aber anweisungswidrigen Argumentobjekt { "limit": 1 } verletzt die feste Probeanweisung
    /// („empty arguments") — der Vertragsprüfpunkt schlägt fail-closed fehl, auch wenn der
    /// exakt-einmal-/Permission-Nachweis dabei bestehen kann.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_PromptNonconformantArguments_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(FakeDevinCertificationBehavior.Create(contractBehavior: "call-with-arguments"));
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(executable, hostEnvironment, totalBudget: TimeSpan.FromSeconds(120)));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse("prompt-nichtkonforme Argumente müssen die Aktivierung fail-closed verwerfen");
        var check = report.FailedChecks.Should().ContainSingle(x => x.Id == "mcp-contract-toolset-conformant",
            "ein prompt-nichtkonformer Vertragsaufruf ist kein konformer Vertragsnachweis").Subject;
        check.Detail.Should().Contain("prompt-nichtkonforme Vertragsaufrufe=1",
            "der Detailtext benennt die prompt-nichtkonforme Argumentform");
    }

    /// <summary>Fehlfall divergierende serverseitige Vertragsmenge bei moderner Discover-only-CLI:
    /// Die CLI enumeriert niemals tools/list — die exakte Vertragsfläche wird allein über die
    /// certifier-eigene Host-Wire-Probe geprüft, die die divergierende Menge deserialisiert;
    /// die Probe schlägt fail-closed fehl.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_DiscoverOnlyDivergingServerToolSet_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(FakeDevinCertificationBehavior.Create(), mcpHandshake: "discover-only");
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var divergingToolSet = McpToolContract.Tools.Select(tool => tool.Name).Where(name => name != "list_project_events").ToArray();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            serverToolNamesOverride: divergingToolSet));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        var check = report.FailedChecks.Should().ContainSingle(x => x.Id == "mcp-contract-toolset-conformant",
            "eine serverseitig divergierende Vertragsmenge muss auch ohne CLI-seitige tools/list über die Host-Wire-Probe hart fehlschlagen").Subject;
        check.Detail.Should().Contain("list_project_events",
            "der Detailtext benennt das in der deserialisierten Wire-Antwort fehlende Vertragswerkzeug");
    }

    /// <summary>Zentraler unterscheidender Host-Wire-Nachweis: Die logische In-memory-Angabe des
    /// Kontrollservers bleibt vertragskonform, aber die Wire-Divergenzseam serialisiert zusätzlich
    /// wire_only_unexpected_tool ausschließlich in der tatsächlichen Wire-Antwort auf die
    /// host-markierte Probe. Eine rein statische In-memory-Auswertung würde hier fälschlich
    /// bestehen — bestehbar ist der Test nur, wenn der Zertifizierer die deserialisierte
    /// Wire-Antwort der markierten Host-Probe nach dem CLI-Vertragsaufruf auswertet und sämtliche
    /// CLI-Auswertungen die Host-Beobachtung nachweislich ausschließen.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_HostWireProbeUsesMarkedDeserializedWireResponseAfterCliCall_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(FakeDevinCertificationBehavior.Create());
        var hostEnvironment = harness.CreateControlledHostEnvironment();
        var wireDivergingToolSet = McpToolContract.Tools.Select(tool => tool.Name).Concat(["wire_only_unexpected_tool"]).ToArray();
        var capturedEvidence = new List<DevinOrchestrationCertifierObservationEvidence>();
        var certifier = new DevinOrchestrationCertifier(harness.CreateOptions(
            executable,
            hostEnvironment,
            totalBudget: TimeSpan.FromSeconds(120),
            observationEvidenceObserver: evidence => capturedEvidence.Add(evidence),
            toolListWireResponseToolNamesOverride: wireDivergingToolSet));

        var report = await certifier.CertifyActivationAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse("die host-markierte Wire-Antwort weicht vom Vertrag ab und muss fail-closed schlagen");
        var check = report.FailedChecks.Should().ContainSingle(x => x.Id == "mcp-contract-toolset-conformant").Subject;
        check.Detail.Should().Contain("wire_only_unexpected_tool",
            "nur die clientseitig deserialisierte Wire-Antwort der Host-Probe kann den wire-only-Namen als Fehler melden");

        capturedEvidence.Should().HaveCount(1, "die Observation-Evidence wird genau einmal vor dem Server-Dispose erfasst");
        var evidence = capturedEvidence[0];

        var hostProbes = evidence.FinalRequests
            .Where(x => x.Method == "tools/list" && x.AuthorizationMatchesExpected && x.IsCertifierHostProbe)
            .ToArray();
        hostProbes.Should().HaveCount(1, "genau eine autorisierte tools/list-Beobachtung stammt von der markierten Host-Wire-Probe");
        evidence.FinalRequests.Should().Contain(
            x => x.Method == "tools/list" && x.AuthorizationMatchesExpected && !x.IsCertifierHostProbe,
            "der Legacy-Handshake der CLI erzeugt mindestens eine autorisierte unmarkierte tools/list-Beobachtung");

        var conformantCliCallIndex = -1;
        var hostProbeIndex = -1;
        for (var index = 0; index < evidence.FinalRequests.Count; index++)
        {
            var observation = evidence.FinalRequests[index];
            if (conformantCliCallIndex < 0
                && observation.Method == "tools/call"
                && observation.AuthorizationMatchesExpected
                && !observation.IsCertifierHostProbe
                && observation.ToolName == "list_project_events"
                && DevinOrchestrationCertifier.HasPromptConformantContractArguments(observation.ToolArguments))
                conformantCliCallIndex = index;
            if (hostProbeIndex < 0 && observation.IsCertifierHostProbe && observation.Method == "tools/list")
                hostProbeIndex = index;
        }
        conformantCliCallIndex.Should().BeGreaterThanOrEqualTo(0, "der konforme CLI-Vertragsaufruf wurde beobachtet");
        hostProbeIndex.Should().BeGreaterThan(conformantCliCallIndex,
            "die Host-Wire-Probe liegt in der Request-Reihenfolge nach dem konformen CLI-Vertragsaufruf");
        evidence.FinalRequests[hostProbeIndex].TimestampUtc.Should().BeOnOrAfter(
            evidence.FinalRequests[conformantCliCallIndex].TimestampUtc,
            "der Zeitstempel der Host-Beobachtung ist nicht älter als der des CLI-Vertragsaufrufs");

        evidence.HostWireToolNames.Should().NotBeNull("die Host-Probe deserialisiert die Wire-Antwort clientseitig");
        evidence.HostWireToolNames!.Should().Contain("wire_only_unexpected_tool",
            "die Evidence enthält die tatsächlich deserialisierte Wire-Namensmenge inklusive des injizierten wire-only-Namens");
        evidence.HostWireProbeError.Should().BeNull();

        foreach (var key in new[]
        {
            "mcp-injection-path",
            "mcp-token-env-expansion",
            "config-coexistence",
            "mcp-contract-tool-call-noninteractive",
            "mcp-contract-toolset-conformant.cli-call",
        })
        {
            evidence.CliObservationSets.Should().ContainKey(key, $"die CLI-Auswertungsmenge des Prüfpunkts {key} ist erfasst");
            evidence.CliObservationSets[key].Should().OnlyContain(
                x => !x.IsCertifierHostProbe,
                $"die CLI-Auswertungsmenge des Prüfpunkts {key} schließt die Host-Probe nachweislich aus");
        }
    }

    /// <summary>Fehlfall abweichende serverseitige Vertragsmenge: Der Kontrollserver bietet ein
    /// Vertragswerkzeug nicht an — die Abweichung wird über die certifier-eigene Host-Wire-Probe
    /// tools/list deserialisiert und schlägt als Vertragsmengenprüfpunkt hart fehl.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_DivergingServerToolSet_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(FakeDevinCertificationBehavior.Create());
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
    /// zusätzlich in der Host-Wire-Antwort übertragene interne Werkzeug ist eine unbestätigte Abweichung
    /// und schlägt ebenso hart fehl wie ein fehlendes Vertragswerkzeug.</summary>
    [Fact]
    public async Task DevinActivationProbe_ContractToolset_UnexpectedAdditionalTool_FailsHard()
    {
        using var harness = new FakeDevinCertificationHarness();
        var executable = harness.CreateFakeDevinExecutable(FakeDevinCertificationBehavior.Create());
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

    private static int IndexOf(IReadOnlyList<OrchestrationMcpRequestObservation> requests, Func<OrchestrationMcpRequestObservation, bool> predicate)
    {
        for (var index = 0; index < requests.Count; index++)
        {
            if (predicate(requests[index]))
                return index;
        }
        return -1;
    }
}
