using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Plugin-Bindung und kontrollierter Neuaufbau der Orchestrierungs-Sessions:
/// <c>session/load</c> ist nur eine optionale Optimierung bei exakt übereinstimmender
/// Plugin-Bindung; jede Abweichung — auch eine postmigratorische Datenintegritätsverletzung —
/// führt ohne Ladeversuch zum verbindlichen Neuaufbau unter dem aktuell ausgewählten Plugin.
/// Migrierte Altbestände bleiben über den Backfill der Migration ladbar.</summary>
public sealed class ProjectOrchestrationPluginBindingTests
{
    /// <summary>Eine nichtleere Bestandssession ohne persistierte Plugin-ID ist nach der
    /// Migration eine Datenintegritätsabweichung (migrierte Altbestände sind durch den Backfill
    /// belegt): Es darf kein session/load erfolgen, der kontrollierte Neuaufbau erzeugt eine
    /// neue Session unter der aktuellen Auswahl.</summary>
    [Fact]
    public async Task SessionHost_PluginBinding_NullBindingWithSession_RebuildsWithoutLoad()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        // Datenintegritätsabweichung simulieren: bekannte Session im simulierten CLI-Speicher,
        // aber bewusst ohne Plugin-ID persistiert — ein Zustand, den die Migration nicht
        // hinterlassen darf (Backfill) und der daher fail-closed behandelt wird.
        const string unboundSessionId = "unbound-legacy-session";
        harness.AgentStore.KnownSessionIds[unboundSessionId] = 0;
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var project = await db.Projects.FindAsync([harness.ProjectId], TestContext.Current.CancellationToken);
            project!.OrchestrationSessionId = unboundSessionId;
            project.OrchestrationSessionPluginId = null;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await harness.IngestEventAsync("ev-unbound");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                var persisted = await harness.GetPersistedSessionIdAsync();
                return persisted is not null && persisted != unboundSessionId;
            }, "Neuaufbau mit neuer SessionId");

        harness.Backend.LoadSessionCount.Should().Be(0, "eine nichtleere Session ohne Plugin-Bindung darf nicht geladen werden");
        harness.Backend.NewSessionCount.Should().Be(1, "die Datenintegritätsabweichung erzwingt den kontrollierten Neuaufbau");
        using (var scope = harness.Provider.CreateScope())
        {
            var binding = await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                .GetSessionBindingAsync(harness.ProjectId, TestContext.Current.CancellationToken);
            binding.PluginId.Should().Be("github-copilot-cli", "die neue Bindung folgt der aktuellen Auswahl");
        }

        using (var scope = harness.Provider.CreateScope())
        {
            var audit = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationAuditService>();
            var entries = await audit.ListByProjectAsync(harness.ProjectId, ct: TestContext.Current.CancellationToken);
            entries.Should().Contain(x => x.Outcome.StartsWith("session-plugin-mismatch", StringComparison.Ordinal),
                "die fehlende Bindung ist als kontrollierter Neuaufbaugrund auditierbar");
        }
    }

    /// <summary>Bei übereinstimmender expliziter Plugin-Bindung lädt die Session normal.</summary>
    [Fact]
    public async Task SessionHost_PluginBinding_MatchingBinding_LoadsSession()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        const string boundSessionId = "bound-copilot-session";
        harness.AgentStore.KnownSessionIds[boundSessionId] = 0;
        using (var scope = harness.Provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                .SetSessionIdAsync(harness.ProjectId, boundSessionId, ct: TestContext.Current.CancellationToken, pluginId: "github-copilot-cli");
        }

        await harness.IngestEventAsync("ev-match");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Count >= 1, "Initialprompt der geladenen Session");

        harness.Backend.LoadSessionCount.Should().Be(1);
        harness.Backend.NewSessionCount.Should().Be(0);
    }

    /// <summary>Weicht die persistierte Plugin-Bindung von der aktuellen Auswahl ab, darf kein
    /// session/load erfolgen: Der kontrollierte Neuaufbau erzeugt eine neue Session und schreibt
    /// die Bindung der aktuellen Auswahl durable.</summary>
    [Fact]
    public async Task SessionHost_PluginBinding_Mismatch_RebuildsWithoutLoad()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        // Persistierte Devin-Bindung bei (Default-)Copilot-Auswahl — z. B. nach einer
        // postmigratorischen Datenintegritätsverletzung oder einem abgebrochenen Pluginwechsel.
        const string foreignSessionId = "foreign-devin-session";
        harness.AgentStore.KnownSessionIds[foreignSessionId] = 0;
        using (var scope = harness.Provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                .SetSessionIdAsync(harness.ProjectId, foreignSessionId, ct: TestContext.Current.CancellationToken, pluginId: "devin-acp");
        }

        await harness.IngestEventAsync("ev-mismatch");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                var persisted = await harness.GetPersistedSessionIdAsync();
                return persisted is not null && persisted != foreignSessionId;
            }, "Neuaufbau mit neuer SessionId");

        harness.Backend.LoadSessionCount.Should().Be(0, "bei Bindungsabweichung darf kein session/load versucht werden");
        harness.Backend.NewSessionCount.Should().Be(1, "der kontrollierte Neuaufbau erzeugt genau eine neue Session");
        using (var scope = harness.Provider.CreateScope())
        {
            var binding = await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                .GetSessionBindingAsync(harness.ProjectId, TestContext.Current.CancellationToken);
            binding.PluginId.Should().Be("github-copilot-cli", "die neue Bindung folgt der aktuellen Auswahl");
        }

        // Der Neuaufbau ist auditierbar und das Ereignis geht nicht verloren.
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Zustellung des Ereignisses nach dem Neuaufbau");
        using (var scope = harness.Provider.CreateScope())
        {
            var audit = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationAuditService>();
            var entries = await audit.ListByProjectAsync(harness.ProjectId, ct: TestContext.Current.CancellationToken);
            entries.Should().Contain(x => x.Outcome.StartsWith("session-plugin-mismatch", StringComparison.Ordinal),
                "die Bindungsabweichung ist als kontrollierter Neuaufbaugrund auditierbar");
        }
    }

    /// <summary>Eine nicht ladbare Session (u. a. Fingerprint-Mismatch beim CLI-Update, der
    /// backendseitig als OrchestrationSessionLoadException signalisiert wird) führt ebenfalls
    /// zum kontrollierten Neuaufbau mit Requeue nicht abgeschlossener Arbeit.</summary>
    [Fact]
    public async Task SessionHost_PluginBinding_UnloadableSession_RebuildsWithRequeue()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-vor-absturz");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "erste Zustellung");
        var firstSessionId = await harness.GetPersistedSessionIdAsync();
        firstSessionId.Should().NotBeNullOrWhiteSpace();

        // Die persistierte Session wird für den Agenten unbekannt/unladbar (z. B. Fingerprint-Mismatch).
        harness.Backend.UnloadableSessionIds[firstSessionId!] = 0;
        // Erzwinge den Session-Neustartpfad über einen Kommunikationsfehler im laufenden Turn.
        harness.Backend.PromptHandler = context => throw new InvalidOperationException("simulierter Kommunikationsfehler");
        await harness.IngestEventAsync("ev-nach-absturz");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => p.Prompt.Contains("ev-nach-absturz", StringComparison.Ordinal)),
            "fehlschlagende Zustellung");

        harness.Backend.PromptHandler = null;
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                var persisted = await harness.GetPersistedSessionIdAsync();
                return persisted is not null && persisted != firstSessionId;
            }, "kontrollierter Neuaufbau nach nicht ladbarer Session");

        harness.Backend.NewSessionCount.Should().BeGreaterThanOrEqualTo(1);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "kein Ereignisverlust: beide Ereignisse abgeschlossen");
    }

    /// <summary>Die Plugin-Laufzeitdiagnose des Hosts/Snapshots trägt Plugin-ID, Anzeigename
    /// und den aktiven Laufzeitzustand geheimnisfrei bis zur Manager-Oberfläche.</summary>
    [Fact]
    public async Task SessionHost_PluginDiagnostics_ExposedThroughSnapshot()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-diagnose");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetRuntimeSnapshot(harness.ProjectId)?.PluginRuntimeState == OrchestrationPluginRuntimeState.Active,
            "aktiver Plugin-Laufzeitzustand im Snapshot");

        var snapshot = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
        snapshot.Should().NotBeNull();
        snapshot!.ActivePluginId.Should().Be("github-copilot-cli");
        snapshot.ActivePluginDisplayName.Should().Be("GitHub Copilot CLI");
        snapshot.BoundSessionPluginId.Should().Be("github-copilot-cli");
    }
}
