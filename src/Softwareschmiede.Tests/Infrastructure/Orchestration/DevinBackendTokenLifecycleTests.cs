using System.Net;
using System.Net.Http;
using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Integrationsnachweise des sessiongebundenen Token-Lebenszyklus des produktiven
/// Devin-Backends gegen den realen Loopback-<see cref="Softwareschmiede.Infrastructure.Orchestration.Mcp.OrchestrationMcpServer"/>:
/// Bei Fehlstart, kontrolliertem Sessionende und der Pluginwechsel-Terminierung wird das
/// Bearer-Token jeweils nachweisbar widerrufen (401 bei Wiederverwendung) und kein
/// Devin-Prozess bleibt zurück.</summary>
public sealed class DevinBackendTokenLifecycleTests
{
    /// <summary>Fehlstart: Die Authentifizierung des Agenten scheitert (defekter/veralteter
    /// CLI-Stand). Das bereits erzeugte sessiongebundene Token muss im Fehlerpfad des Backends
    /// sofort widerrufen werden; eine Wiederverwendung wird mit 401 abgelehnt.</summary>
    [Fact]
    public async Task DevinBackend_TokenLifecycle_FailedStartRevokesBearerToken()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var directories = new DevinRealBackendTestInfrastructure.DevinTestDirectories();
        var credentialEnvironment = DevinRealBackendTestInfrastructure.CreateControlledDevinCredential(directories, DevinRealBackendTestInfrastructure.ApiKey);
        var executable = DevinRealBackendTestInfrastructure.CopyAcpTestServerAsDevinExecutable(directories.CreateDirectory("agent"));
        var capturingMcp = new DevinRealBackendTestInfrastructure.CapturingMcpServer(harness.McpServer);
        var backend = DevinRealBackendTestInfrastructure.CreateBackend(
            capturingMcp, executable, credentialEnvironment, Path.Combine(directories.Root, "acp-requests.ndjson"),
            // Der Testserver erwartet einen anderen Schlüssel als das kontrollierte Credential
            // liefert: authenticate schlägt fehl und der Start bricht fail-closed ab.
            new Dictionary<string, string> { ["ACP_TEST_EXPECTED_API_KEY"] = "abweichender-erwarteter-schluessel" });
        var launch = new OrchestrationAgentProcessLaunch(
            harness.ProjectId,
            "Kontrollierter Integrationstest-Systemprompt.",
            "devin-token-fehlstart-" + Guid.NewGuid().ToString("N"),
            harness.SessionRootPath);

        var act = async () => await backend.StartAsync(launch, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<Exception>("der Fehlstart darf niemals eine nutzbare Session erzeugen");
        capturingMcp.LastAccess.Should().NotBeNull("das Token wird vor dem Prozessstart erzeugt und muss im Fehlerpfad widerrufen werden");
        using var http = new HttpClient();
        var revoked = await DevinRealBackendTestInfrastructure.PostDiscoverAsync(http, capturingMcp.LastAccess!.EndpointUrl, capturingMcp.LastAccess.BearerToken, TestContext.Current.CancellationToken);
        revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "das wiederverwendete Token eines Fehlstarts ist widerrufen");
        DevinRealBackendTestInfrastructure.CountProcessesForExecutable(executable).Should().Be(0, "kein Devin-Prozess darf den Fehlstart überleben");
    }

    /// <summary>Kontrolliertes Sessionende: Nach erfolgreichem session/new endet die Session
    /// kontrolliert; das Token ist danach loopback-nachweisbar ungültig und der Prozess beendet.</summary>
    [Fact]
    public async Task DevinBackend_TokenLifecycle_ControlledSessionEndRevokesBearerToken()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var directories = new DevinRealBackendTestInfrastructure.DevinTestDirectories();
        var credentialEnvironment = DevinRealBackendTestInfrastructure.CreateControlledDevinCredential(directories, DevinRealBackendTestInfrastructure.ApiKey);
        var executable = DevinRealBackendTestInfrastructure.CopyAcpTestServerAsDevinExecutable(directories.CreateDirectory("agent"));
        var capturingMcp = new DevinRealBackendTestInfrastructure.CapturingMcpServer(harness.McpServer);
        var backend = DevinRealBackendTestInfrastructure.CreateBackend(
            capturingMcp, executable, credentialEnvironment, Path.Combine(directories.Root, "acp-requests.ndjson"));
        var launch = new OrchestrationAgentProcessLaunch(
            harness.ProjectId,
            "Kontrollierter Integrationstest-Systemprompt.",
            "devin-token-sessionende-" + Guid.NewGuid().ToString("N"),
            harness.SessionRootPath);

        var session = await backend.StartAsync(launch, TestContext.Current.CancellationToken);
        var sessionId = await session.StartNewSessionAsync(TestContext.Current.CancellationToken);
        sessionId.Should().NotBeNullOrWhiteSpace();
        var access = capturingMcp.LastAccess!;
        using (var http = new HttpClient())
        {
            var active = await DevinRealBackendTestInfrastructure.PostDiscoverAsync(http, access.EndpointUrl, access.BearerToken, TestContext.Current.CancellationToken);
            active.StatusCode.Should().Be(HttpStatusCode.OK, "vor dem Sessionende ist das Token gültig");
        }

        await session.DisposeAsync();

        using (var http = new HttpClient())
        {
            var revoked = await DevinRealBackendTestInfrastructure.PostDiscoverAsync(http, access.EndpointUrl, access.BearerToken, TestContext.Current.CancellationToken);
            revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "das wiederverwendete Token nach dem kontrollierten Sessionende ist widerrufen");
        }
        await OrchestrationSessionHarness.WaitForAsync(
            () => DevinRealBackendTestInfrastructure.CountProcessesForExecutable(executable) == 0,
            "kein verbleibender Devin-Prozess nach dem kontrollierten Sessionende");
    }

    /// <summary>TerminateForPluginSwitchAsync: Eine aktive Devin-Orchestrierungssession wird für
    /// den Pluginwechsel kontrolliert beendet. Der Host ruft dabei denselben Widerrufspfad auf:
    /// Das sessiongebundene Token ist anschließend ungültig (401) und kein Prozess überlebt.</summary>
    [Fact]
    public async Task DevinBackend_TokenLifecycle_PluginSwitchTerminationRevokesBearerToken()
    {
        using var directories = new DevinRealBackendTestInfrastructure.DevinTestDirectories();
        var credentialEnvironment = DevinRealBackendTestInfrastructure.CreateControlledDevinCredential(directories, DevinRealBackendTestInfrastructure.ApiKey);
        var executable = DevinRealBackendTestInfrastructure.CopyAcpTestServerAsDevinExecutable(directories.CreateDirectory("agent"));
        DevinRealBackendTestInfrastructure.CapturingMcpServer? capturingMcp = null;
        OrchestrationSessionHarness? harnessReference = null;
        var factory = new LazyRealDevinBackendFactory(() =>
        {
            capturingMcp = new DevinRealBackendTestInfrastructure.CapturingMcpServer(harnessReference!.McpServer);
            return DevinRealBackendTestInfrastructure.CreateBackend(
                capturingMcp, executable, credentialEnvironment, Path.Combine(directories.Root, "acp-requests.ndjson"));
        });
        await using var harness = new OrchestrationSessionHarness(backendFactoryOverride: factory);
        harnessReference = harness;
        await harness.EnableSmartOrchestrationAsync();
        var projectId = harness.ProjectId;
        await harness.IngestEventAsync("token-switch-event");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(async () =>
        {
            var state = await harness.GetProcessingStateAsync();
            return state.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) >= 1;
        }, "die aktive Devin-Session hat das Ereignis verarbeitet");
        capturingMcp.Should().NotBeNull();
        capturingMcp!.LastAccess.Should().NotBeNull("die Orchestrierungssession besitzt einen sessiongebundenen MCP-Zugang");
        var access = capturingMcp.LastAccess!;
        harness.Manager.ActiveHostCount.Should().Be(1);

        var begin = await harness.Manager.BeginPluginSwitchAsync("github-copilot-cli", TestContext.Current.CancellationToken);

        begin.Success.Should().BeTrue("die prozesshafte Devin-Session ist kontrolliert beendbar");
        harness.Manager.GetTerminatedSwitchProjects().Should().Contain(x => x.ProjectId == projectId && x.Outcome == "controlled");
        using (var http = new HttpClient())
        {
            var revoked = await DevinRealBackendTestInfrastructure.PostDiscoverAsync(http, access.EndpointUrl, access.BearerToken, TestContext.Current.CancellationToken);
            revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "das wiederverwendete Token nach der Pluginwechsel-Terminierung ist widerrufen");
        }
        await OrchestrationSessionHarness.WaitForAsync(
            () => DevinRealBackendTestInfrastructure.CountProcessesForExecutable(executable) == 0,
            "kein verbleibender Devin-Prozess nach der Pluginwechsel-Terminierung");
        harness.Manager.ActiveHostCount.Should().Be(0, "die Beendigungsphase hinterlässt keinen Parallel-Host");
    }

    /// <summary>Factory mit verzögertem Backend-Aufbau: Der token-erfassende MCP-Wrapper benötigt
    /// den bereits konstruierten Harness, die Backend-Erzeugung findet aber ohnehin erst beim
    /// ersten Sessionstart statt.</summary>
    private sealed class LazyRealDevinBackendFactory(Func<IOrchestrationAgentBackend> backendProvider) : IOrchestrationAgentBackendFactory
    {
        private IOrchestrationAgentBackend? _backend;

        public Task<IOrchestrationAgentBackend> CreateForCurrentSelectionAsync(CancellationToken ct)
        {
            _backend ??= backendProvider();
            return Task.FromResult(_backend);
        }
    }
}
