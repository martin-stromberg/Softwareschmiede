using System.Net;
using System.Net.Http;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Integrationsnachweis des kontrollierten Orchestrierungsabschlusses (smart → klassisch)
/// mit dem produktiven Devin-Backend und dem realen Loopback-MCP-Server: Ein mitten im Wechsel
/// laufender Turn wird ehrlich zu Ende verarbeitet (Drain), danach endet die Session kontrolliert,
/// das Bearer-Token ist widerrufen (401), die Sessionroot ist gelöscht, kein Devin-Prozess überlebt
/// und die Persistenz hält keine aktive Sessionbindung mehr.</summary>
public sealed class DevinControlledCompletionTests
{
    /// <summary>Der Auslöser smart → klassisch während eines in-flight Turns: Der Turn wird
    /// kontrolliert gedrained statt abgebrochen, die niemals zugestellte Restarbeit bleibt durable
    /// vorgehalten und alle kontrollierten Endwirkungen (Endmeldung/Audit, Sessionende,
    /// Tokenwiderruf, Sessionroot-Löschung, Prozesslosigkeit, Bindungslosigkeit) treten ein.</summary>
    [Fact]
    public async Task DevinControlledCompletion_DrainsInflightAndEndsSessionWithTokenRevokedAndRootDeleted()
    {
        using var directories = new DevinRealBackendTestInfrastructure.DevinTestDirectories();
        var credentialEnvironment = DevinRealBackendTestInfrastructure.CreateControlledDevinCredential(directories, DevinRealBackendTestInfrastructure.ApiKey);
        var executable = DevinRealBackendTestInfrastructure.CopyAcpTestServerAsDevinExecutable(directories.CreateDirectory("agent"));
        var releaseFile = Path.Combine(directories.Root, "hang-release.flag");
        var promptLog = Path.Combine(directories.Root, "prompts.log");
        DevinRealBackendTestInfrastructure.CapturingMcpServer? capturingMcp = null;
        OrchestrationSessionHarness? harnessReference = null;
        var factory = new LazyRealDevinBackendFactory(() =>
        {
            capturingMcp = new DevinRealBackendTestInfrastructure.CapturingMcpServer(harnessReference!.McpServer);
            return DevinRealBackendTestInfrastructure.CreateBackend(
                capturingMcp, executable, credentialEnvironment, Path.Combine(directories.Root, "acp-requests.ndjson"),
                new Dictionary<string, string>
                {
                    ["ACP_TEST_HANG_PROMPT_MARKER"] = "completion-drain-inflight",
                    ["ACP_TEST_HANG_RELEASE_FILE"] = releaseFile,
                    ["ACP_TEST_PROMPT_LOG"] = promptLog,
                });
        });
        await using var harness = new OrchestrationSessionHarness(backendFactoryOverride: factory);
        harnessReference = harness;
        await harness.EnableSmartOrchestrationAsync();
        var projectId = harness.ProjectId;

        // In-flight-Turn zum Wechselzeitpunkt: Der fake-devin-Prozess hängt im Turn, bis der Test
        // die Freigabedatei schreibt — so ist der Drain-Zeitpunkt deterministisch kontrolliert.
        // Das Startbudget ist bewusst großzügiger als der Harness-Standard: Im vollständig
        // parallelen Regressionslauf kann der reale Prozessstart selbst erheblich verzögert
        // werden, ohne dass damit eine fachliche Abweichung vorliegt.
        await harness.IngestEventAsync("completion-drain-inflight");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () =>
            {
                // Die Prompt-Aufzeichnung wird vom Kindprozess mit geöffnetem Handle geschrieben:
                // Ein exklusiver Leseversuch im parallelen Regressionslauf ist eine zeitabhängige
                // IOException ohne jeden fachlichen Gehalt — die Abfrage gilt dann schlicht als
                // (noch) nicht erfüllt und wird im nächsten Poll erneut versucht.
                try
                {
                    return File.Exists(promptLog) && File.ReadAllText(promptLog).Contains("completion-drain-inflight", StringComparison.Ordinal);
                }
                catch (IOException)
                {
                    return false;
                }
            },
            "der in-flight Turn der aktiven Devin-Session hat begonnen",
            60000);
        capturingMcp.Should().NotBeNull();
        var access = capturingMcp!.LastAccess;
        access.Should().NotBeNull("die aktive Devin-Orchestrierungssession besitzt einen sessiongebundenen Zugang");
        harness.Manager.ActiveHostCount.Should().Be(1);

        // Niemals zugestellte Restarbeit: Sie gehört nicht zum Drain und muss durable liegen bleiben.
        await harness.IngestEventAsync("completion-never-delivered");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);

        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var sut = new ScmProcessingModeService(
                db,
                new AppSettingService(db, NullLogger<AppSettingService>.Instance),
                Mock.Of<IGitHubAppAdminService>(),
                Mock.Of<IOrchestrationPluginCertificationService>(),
                harness.Manager,
                TimeProvider.System,
                NullLogger<ScmProcessingModeService>.Instance,
                new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());

            // Auslöser smart → klassisch mitten im laufenden Turn: kein Abbruch, sondern Drain.
            var change = await sut.ChangeModeAsync(ScmProcessingMode.ClassicMonitoring, "github-copilot-cli", ct: TestContext.Current.CancellationToken);
            change.Succeeded.Should().BeTrue();
            change.ControlledCompletionStarted.Should().BeTrue();
        }

        // Der hängende Turn beweist den Nicht-Abbruch: Solange er nicht freigegeben ist, darf
        // weder das Token widerrufen noch die Sessionroot gelöscht sein.
        using (var http = new HttpClient())
        {
            var stillActive = await DevinRealBackendTestInfrastructure.PostDiscoverAsync(http, access!.EndpointUrl, access.BearerToken, TestContext.Current.CancellationToken);
            stillActive.StatusCode.Should().Be(HttpStatusCode.OK, "der laufende Turn wird nicht abgebrochen — die Session lebt während des Drains weiter");
        }

        File.WriteAllText(releaseFile, "freigegeben");
        await OrchestrationSessionHarness.WaitForAsync(async () =>
        {
            using var waitScope = harness.Provider.CreateScope();
            var projectService = waitScope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            return await projectService.GetTransitionStateAsync(projectId, TestContext.Current.CancellationToken)
                == ProjectOrchestrationTransitionState.None;
        }, "persistent abgeschlossener kontrollierter Abschluss nach dem Drain");

        var states = await harness.GetProcessingStateAsync();
        states.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed).Should().Be(1,
            "der in-flight Turn wurde zu Ende verarbeitet und quittiert (Drain statt Abbruch)");
        states.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(1,
            "die niemals zugestellte Restarbeit bleibt für die klassische Nachverfolgung durable vorgehalten");

        using (var verifyScope = harness.Provider.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            (await verifyDb.ProjectOrchestrationAuditEntries.AsNoTracking()
                .AnyAsync(x => x.ProjectId == projectId && x.Outcome == "session-controlled-completion", TestContext.Current.CancellationToken))
                .Should().BeTrue("die Endmeldung des kontrollierten Abschlusses ist durable im Audit nachvollziehbar");
        }

        (await harness.GetPersistedSessionIdAsync()).Should().BeNull(
            "die Persistenz hält nach dem Sessionende keine aktive Bindung mehr");
        using (var bindingScope = harness.Provider.CreateScope())
        {
            var bindingDb = bindingScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var project = await bindingDb.Projects.AsNoTracking().SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken);
            project.OrchestrationSessionPluginId.Should().BeNull("auch die Plugin-Bindung der Session ist persistent aufgelöst");
        }

        using (var http = new HttpClient())
        {
            var revoked = await DevinRealBackendTestInfrastructure.PostDiscoverAsync(http, access!.EndpointUrl, access.BearerToken, TestContext.Current.CancellationToken);
            revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "das wiederverwendete Bearer-Token ist nach dem kontrollierten Sessionende widerrufen");
        }

        var sessionRoot = Path.GetFullPath(harness.SessionRootPath);
        var devinPluginRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(sessionRoot, "devin-acp");
        await OrchestrationSessionHarness.WaitForAsync(
            () => !Directory.Exists(devinPluginRoot),
            "der plugin-eigene Devin-Sessionroot ist nach dem kontrollierten Ende gelöscht");
        await OrchestrationSessionHarness.WaitForAsync(
            () => DevinRealBackendTestInfrastructure.CountProcessesForExecutable(executable) == 0,
            "kein verbleibender Devin-Prozess nach dem kontrollierten Abschluss");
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
