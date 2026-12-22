using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Tests.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Regressionstests der endlichen Entsorgungsbudgets: Der Anwendungsshutdown des
/// Session-Managers kehrt verbindlich innerhalb seines Gesamtbudgets zurück, selbst wenn eine
/// Host-Entsorgung hängt (F4), und der Startfehler-Cleanup eines Sessionstarts blockiert den
/// Hoststart niemals unbegrenzt an einer nicht kooperativen Session-Entsorgung (F5).</summary>
public sealed class ProjectOrchestrationDisposeBudgetTests
{
    /// <summary>F4: Ein Host, dessen Session-Entsorgung niemals zurückkehrt, darf den Shutdown
    /// nicht unbegrenzt offen halten. Der Manager kehrt verbindlich innerhalb des injizierten
    /// Gesamtbudgets zurück; die überzogene Entsorgung läuft beobachtet im Hintergrund weiter.</summary>
    [Fact]
    public async Task DisposeAsync_HangingHostDispose_ReturnsWithinShutdownBudget()
    {
        var shutdownPerHostBudget = TimeSpan.FromMilliseconds(800);
        var shutdownTotalBudget = TimeSpan.FromSeconds(2);
        await using var harness = new OrchestrationSessionHarness(
            TimeSpan.FromMilliseconds(200),
            TimeSpan.FromSeconds(5),
            shutdownPerHostDisposeBudget: shutdownPerHostBudget,
            shutdownTotalDisposeBudget: shutdownTotalBudget,
            sessionDisposeTimeout: TimeSpan.FromSeconds(30));
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("shutdown-budget-seed");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Count >= 1,
            "das Projekt besitzt eine aktive Session");

        // Die Entsorgung hängt für immer: eine niemals endende Barriere simuliert den
        // nicht kooperativen Teardown (z. B. blockierte Datenbankarbeit im Tokenwiderruf).
        harness.Backend.DisposeCompletionBarrier = new TaskCompletionSource().Task;

        var stopwatch = Stopwatch.StartNew();
        await harness.Manager.DisposeAsync();
        stopwatch.Stop();

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15),
            "der Shutdown besitzt ein hartes Gesamtbudget und darf nicht an der hängenden Einzel-Entsorgung verweilen");
    }

    /// <summary>F5: Schlägt der Sessionstart fehl (hier: session/new des frischen Neuaufbaus) und
    /// hängt die Fehlerbereinigungs-Entsorgung der halb gestarteten Session, wird der Startfehler
    /// dennoch verbindlich als offener Dauerfehler des Hosts sichtbar — die Bereinigung besitzt
    /// ein endliches Timeout statt den Hoststart unbegrenzt zu blockieren.</summary>
    [Fact]
    public async Task SessionStartFailure_HangingCleanupDispose_SurfacesErrorWithinTimeout()
    {
        var sessionDisposeTimeout = TimeSpan.FromMilliseconds(800);
        await using var harness = new OrchestrationSessionHarness(
            TimeSpan.FromMilliseconds(200),
            TimeSpan.FromSeconds(5),
            sessionDisposeTimeout: sessionDisposeTimeout);
        await harness.EnableSmartOrchestrationAsync();
        harness.Backend.FailNewSessionCount = 1;
        // Die Entsorgung der halb gestarteten Session hängt für immer.
        harness.Backend.DisposeCompletionBarrier = new TaskCompletionSource().Task;

        await harness.IngestEventAsync("startfailure-cleanup-seed");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetRuntimeSnapshot(harness.ProjectId)?.LastUnhandledError is not null
                || harness.Manager.ActiveHostCount == 0,
            "der Startfehler wird trotz hängender Bereinigungs-Entsorgung verbindlich sichtbar",
            30000);
        stopwatch.Stop();

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(25),
            "ohne endliches Bereinigungs-Timeout bliebe der Hoststart unbegrenzt an der Entsorgung hängen");
    }

    /// <summary>N1: Auch der Tokenwiderruf im Startfehler-Cleanup ist hart gekappt. Ein
    /// nicht kooperativ hängender Widerruf (das Abbruchtoken wird hier absichtlich ignoriert)
    /// darf die Host-Schleife niemals unbegrenzt blockieren; der Startfehler wird innerhalb
    /// des injizierten Widerrufsbudgets als offener Dauerfehler sichtbar.</summary>
    [Fact]
    public async Task SessionStartFailure_NonCooperativeTokenRevocation_SurfacesErrorWithinRevocationBudget()
    {
        var revocationTimeout = TimeSpan.FromMilliseconds(300);
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var hangingServer = new HangingEndSessionMcpServer();
        var backend = new FakeOrchestrationAgentBackend(harness.AgentStore, hangingServer)
        {
            FailNewSessionCount = 1,
        };
        await using var manager = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            hangingServer,
            new FixedOrchestrationAgentBackendFactory(backend),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-revoke-budget-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120),
            tokenRevocationTimeout: revocationTimeout);

        await harness.IngestEventAsync("startfailure-revocation-seed");
        await manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        await OrchestrationSessionHarness.WaitForAsync(
            () => manager.GetRuntimeSnapshot(harness.ProjectId)?.LastUnhandledError?.Contains("Simulierter Fehler beim verbindlichen Mode-Neuaufbau", StringComparison.Ordinal) == true,
            "der Startfehler wird trotz nicht kooperativ hängendem Tokenwiderruf verbindlich sichtbar",
            10000);
        stopwatch.Stop();

        hangingServer.EndSessionCallCount.Should().BeGreaterThanOrEqualTo(1,
            "der Widerruf wurde im Startfehler-Cleanup tatsächlich angestoßen");
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5),
            "der hart gekappte Widerrufspfad darf nicht zehn Sekunden oder unbegrenzt am nicht kooperativen Aufruf verweilen");
    }

    /// <summary>MCP-Server-Testdouble mit niemals zurückkehrendem, cancellation-ignorierendem
    /// Tokenwiderruf. Die übrigen Zugangsinformationen sind für das prozesslose Backend ausreichend.</summary>
    private sealed class HangingEndSessionMcpServer : IOrchestrationMcpServer
    {
        public string EndpointUrl => "http://127.0.0.1:9/";

        public int EndSessionCallCount;

        public Task<OrchestrationMcpSessionAccess> StartSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default, bool userPromptOnly = false)
            => Task.FromResult(new OrchestrationMcpSessionAccess(EndpointUrl, "test-token-" + Guid.NewGuid().ToString("N"), projectId, sessionId));

        public Task EndSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default)
        {
            Interlocked.Increment(ref EndSessionCallCount);
            return new TaskCompletionSource().Task;
        }

        public void OpenDeliveryBatch(string sessionId, Guid batchId)
        {
        }

        public void CloseDeliveryBatch(string sessionId, Guid batchId)
        {
        }

        public Guid? GetCurrentDeliveryBatch(string sessionId) => null;
    }
}
