using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Host-Ebene-Nachweis der Dauerfehler-Eskalation (Issue #604, AK-3): Ein Backend, das
/// deterministisch mit dem identischen Fehler scheitert, führt nach wenigen Wiederholungen in den
/// eskalierten Zustand — sichtbar über den Runtime-Snapshot (Projektansicht) mit Abhilfetext —
/// statt endlos im gleichen Takt und mit unverändertem Transkript-Spam weiterzulaufen.</summary>
public sealed class ProjectOrchestrationHostEscalationTests
{
    private static bool IsBatchPrompt(string prompt) => prompt.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal);

    /// <summary>AK-3 Kernnachweis am realen Host: Drei identische Fehlschläge in Folge eskalieren —
    /// der Snapshot trägt den Eskalationszähler und der sichtbare Dauerfehlertext benennt die
    /// Wiederholungsanzahl, den terminalen Charakter und die Abhilfe.</summary>
    [Fact]
    public async Task IdenticalDeliveryFailures_ShouldEscalateAfterThreshold()
    {
        await using var harness = new OrchestrationSessionHarness(turnTimeout: TimeSpan.FromSeconds(30));
        harness.Manager.HostMinimumErrorBackoffOverride = TimeSpan.FromMilliseconds(120);
        await harness.EnableSmartOrchestrationAsync();

        harness.Backend.PromptHandler = context =>
        {
            if (IsBatchPrompt(context.Prompt))
                throw new InvalidOperationException("Deterministisch identischer Simulationsfehler der Zustellung.");
            return Task.CompletedTask;
        };

        await harness.IngestEventAsync("ev-escalation");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            () =>
            {
                var snapshot = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
                return Task.FromResult(snapshot is not null
                    && snapshot.IdenticalFailureEscalationCount >= OrchestrationErrorEscalationPolicy.EscalationThreshold);
            },
            "Eskalationszähler erreicht die Schwelle im Runtime-Snapshot",
            timeoutMilliseconds: 30000);

        var escalated = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
        escalated.Should().NotBeNull();
        escalated!.IdenticalFailureEscalationCount.Should().BeGreaterThanOrEqualTo(OrchestrationErrorEscalationPolicy.EscalationThreshold);
        escalated.LastUnhandledError.Should().NotBeNull();
        escalated.LastUnhandledError.Should().Contain("Deterministischer Dauerfehler",
            "der sichtbare Fehlertext benennt den terminalen Charakter");
        escalated.LastUnhandledError.Should().Contain("identischen Fehlschlägen in Folge",
            "die Wiederholungsanzahl ist Teil der Eskalationsmeldung");
        escalated.LastUnhandledError.Should().Contain("Abhilfe",
            "die Meldung enthält die handlungsleitende Abhilfe");
    }

    /// <summary>Szenario 6 (AK-3, Reset): Nach einer erreichten Eskalation heilt eine erfolgreiche
    /// Zustellung den Zustand vollständig — Eskalationszähler und sichtbarer Fehler verschwinden
    /// über den bestehenden Reset-Pfad, ohne jeden manuellen Eingriff. Das ist das Kernversprechen
    /// des Wiederanlaufs nach externer Ursachenbehebung.</summary>
    [Fact]
    public async Task IdenticalDeliveryFailures_ShouldResetEscalationAfterSuccessfulDelivery()
    {
        await using var harness = new OrchestrationSessionHarness(turnTimeout: TimeSpan.FromSeconds(30));
        harness.Manager.HostMinimumErrorBackoffOverride = TimeSpan.FromMilliseconds(120);
        await harness.EnableSmartOrchestrationAsync();

        var remainingFaults = OrchestrationErrorEscalationPolicy.EscalationThreshold + 1;
        harness.Backend.PromptHandler = context =>
        {
            if (IsBatchPrompt(context.Prompt) && Interlocked.Decrement(ref remainingFaults) >= 0)
                throw new InvalidOperationException("Deterministisch identischer Simulationsfehler der Zustellung.");
            return Task.CompletedTask;
        };

        await harness.IngestEventAsync("ev-escalation-reset");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            () =>
            {
                var snapshot = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
                return Task.FromResult(snapshot is not null
                    && snapshot.IdenticalFailureEscalationCount >= OrchestrationErrorEscalationPolicy.EscalationThreshold);
            },
            "Eskalationszähler erreicht die Schwelle im Runtime-Snapshot",
            timeoutMilliseconds: 30000);

        // Ab hier ist das Fault-Kontingent erschöpft: Der nächste kontrollierte Neustart liefert
        // erfolgreich zu — die externe Ursachenbehebung des Produktivfalls.
        await OrchestrationSessionHarness.WaitForAsync(
            () =>
            {
                var snapshot = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
                return Task.FromResult(snapshot is not null
                    && snapshot.IdenticalFailureEscalationCount == 0
                    && snapshot.LastUnhandledError is null);
            },
            "Eskalationszähler und sichtbarer Fehler verschwinden nach der erfolgreichen Zustellung",
            timeoutMilliseconds: 30000);

        var healed = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
        healed.Should().NotBeNull();
        healed!.IdenticalFailureEscalationCount.Should().Be(0,
            "die erfolgreiche Zustellung setzt die Eskalationszählung vollständig zurück");
        healed.LastUnhandledError.Should().BeNull(
            "der sichtbare Dauerfehler verschwindet mit der Selbstheilung");
    }

    /// <summary>Transkript-Disziplin: Nach dem Eskalationsübergang fluten die identischen
    /// Wiederholungsfehlschläge das Transkript nicht weiter im gleichen Takt — genau die
    /// beobachtete nutzlose Transkript-Flut des Vorfalls.</summary>
    [Fact]
    public async Task IdenticalDeliveryFailures_ShouldNotFloodTranscriptAfterEscalation()
    {
        await using var harness = new OrchestrationSessionHarness(turnTimeout: TimeSpan.FromSeconds(30));
        harness.Manager.HostMinimumErrorBackoffOverride = TimeSpan.FromMilliseconds(120);
        await harness.EnableSmartOrchestrationAsync();

        harness.Backend.PromptHandler = context =>
        {
            if (IsBatchPrompt(context.Prompt))
                throw new InvalidOperationException("Deterministisch identischer Simulationsfehler der Zustellung.");
            return Task.CompletedTask;
        };

        await harness.IngestEventAsync("ev-transcript-discipline");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        // Abwarten, bis die Eskalation deutlich über der Schwelle liegt (mehrere identische
        // Wiederholungen jenseits des Übergangs).
        await OrchestrationSessionHarness.WaitForAsync(
            () =>
            {
                var snapshot = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
                return Task.FromResult(snapshot is not null
                    && snapshot.IdenticalFailureEscalationCount >= OrchestrationErrorEscalationPolicy.EscalationThreshold + 3);
            },
            "mehrere identische Fehlschläge jenseits der Eskalationsschwelle",
            timeoutMilliseconds: 30000);

        int identicalErrorEntries;
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            identicalErrorEntries = await db.ProjectOrchestrationTranscriptEntries.AsNoTracking()
                .CountAsync(x => x.ProjectId == harness.ProjectId
                    && x.EntryType == "error",
                    TestContext.Current.CancellationToken);
        }
        identicalErrorEntries.Should().BeLessThanOrEqualTo(OrchestrationErrorEscalationPolicy.EscalationThreshold,
            "nach dem Eskalationsübergang werden identische Wiederholungen nicht mehr einzeln ins Transkript geschrieben");
    }
}
