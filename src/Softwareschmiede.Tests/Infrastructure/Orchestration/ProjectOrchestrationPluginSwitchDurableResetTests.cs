using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Regressionstest der Reihenfolgeinvariante des Pluginwechsel-Teardowns (F1): Die durable
/// Rückstellung nicht quittierter Ereignisse und unterbrochener Zwischenprompts darf ausschließlich
/// nach einem vollständig reliablem Teardown-Nachweis erfolgen. Bei unvollständiger Evidence bleibt
/// der durable Verarbeitungsstand unverändert; erst der nachträglich vollständige Nachweis des
/// Quarantäne-Reapers holt die kontrollierte Rückstellung nach.</summary>
public sealed class ProjectOrchestrationPluginSwitchDurableResetTests
{
    private const string DevinPluginId = "devin-acp";

    /// <summary>Unvollständige Teardown-Evidence: Delivered-/Processing-Ereignisse und ein
    /// Processing-Zwischenprompt bleiben zunächst exakt in ihrem Verarbeitungsstand — kein
    /// vorzeitiger durable Reset, solange ein möglicherweise noch laufender Alt-Agent oder noch
    /// wirksamer MCP-Zugang auf diesen Stand treffen könnte. Nach dem nachträglich vollständigen
    /// Nachweis werden beide kontrolliert mit Unsicherheitsvermerk auf pending zurückgestellt.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_UnprovenTeardown_DurableStateResetOnlyAfterLateFullEvidence()
    {
        await using var harness = new OrchestrationSessionHarness(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(5));
        await harness.EnableSmartOrchestrationAsync();
        var projectId = harness.ProjectId;
        await harness.IngestEventAsync("durable-reset-seed");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Count >= 1,
            "das Projekt besitzt eine aktive Session unter der bisherigen Auswahl");

        // Zeugen des nicht quittierten durable Verarbeitungsstands: ein Ereignis im
        // Processing-Zustand und ein Zwischenprompt im Processing-Zustand. Beide werden direkt
        // im durable Speicher positioniert und niemals dem Host angemeldet — genau der Stand,
        // den ein mitten im Turn abgebrochener Host hinterlässt und den die Reihenfolgeinvariante
        // schützt. Die direkte Positionierung ohne Host-Anmeldung ist bewusst deterministisch:
        // Kein laufender Turn kann den Zeugenzustand durch eine reguläre Quittierung überholen.
        long witnessEventId;
        Guid witnessPromptId;
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            // Das Zeugenereignis wird atomar im Processing-Zielzustand eingefügt — ohne jedes
            // Pending-Zeitfenster, in dem der periodisch scannende Host es regulär zustellen und
            // quittieren könnte.
            var maxSequence = await db.ProjectOrchestrationEvents
                .Where(x => x.ProjectId == projectId)
                .MaxAsync(x => (long?)x.LocalSequence, TestContext.Current.CancellationToken) ?? 0;
            var witnessEvent = new Softwareschmiede.Domain.Entities.ProjectOrchestrationEvent
            {
                ProjectId = projectId,
                LocalSequence = maxSequence + 1,
                EventKey = "durable-reset-witness-event",
                EventType = "issues.opened",
                Kind = "issueOpened",
                NormalizedPayload = "{\"eventKey\":\"durable-reset-witness-event\"}",
                OccurredUtc = DateTimeOffset.UtcNow,
                Status = ProjectOrchestrationEventStatus.Processing,
            };
            db.ProjectOrchestrationEvents.Add(witnessEvent);
            witnessEventId = witnessEvent.LocalSequence;
            var witnessPrompt = new Softwareschmiede.Domain.Entities.ProjectOrchestrationUserPrompt
            {
                ProjectId = projectId,
                PromptText = "durable-reset-witness-prompt",
                Status = ProjectOrchestrationUserPromptStatus.Processing,
                CreatedUtc = DateTimeOffset.UtcNow,
            };
            db.ProjectOrchestrationUserPrompts.Add(witnessPrompt);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            witnessPromptId = witnessPrompt.Id;
        }

        harness.Backend.IsAgentProcessTreeTerminatedAfterDispose = false;

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);

        begin.Success.Should().BeFalse(
            "ohne nachweisbares Prozessende wird der Wechsel fail-closed abgelehnt");
        harness.Manager.GetQuarantine(projectId).Should().NotBeNull(
            "der nicht nachweisbar beendete Alt-Host wird quarantäniert");

        // Kernbehauptung des F1-Regressionstests: Der durable Verarbeitungsstand ist unverändert —
        // kein Reset auf pending, kein Unsicherheitsvermerk, solange der Nachweis fehlt.
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var eventWitness = await db.ProjectOrchestrationEvents.AsNoTracking()
                .FirstAsync(x => x.ProjectId == projectId && x.LocalSequence == witnessEventId, TestContext.Current.CancellationToken);
            eventWitness.Status.Should().Be(ProjectOrchestrationEventStatus.Processing,
                "bei unvollständiger Teardown-Evidence darf das Ereignis nicht vorzeitig zurückgestellt werden");
            eventWitness.ProcessingError.Should().BeNull(
                "der Unsicherheitsvermerk gehört ausschließlich zur kontrollierten Rückstellung nach vollständigem Nachweis");
            var promptWitness = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                .FirstAsync(x => x.Id == witnessPromptId, TestContext.Current.CancellationToken);
            promptWitness.Status.Should().Be(ProjectOrchestrationUserPromptStatus.Processing,
                "bei unvollständiger Teardown-Evidence darf der Zwischenprompt nicht vorzeitig zurückgestellt werden");
            promptWitness.DeliveryError.Should().BeNull(
                "die Unterbrechungsnotiz darf erst mit der tatsächlichen Rückstellung erscheinen");
        }

        // Der Reaper wiederholt den Nachweis, doch ohne veränderte Backend-Meldung bleibt der
        // durable Stand auch nach mehreren Reaper-Takten unverändert.
        await Task.Delay(900, TestContext.Current.CancellationToken);
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var eventWitness = await db.ProjectOrchestrationEvents.AsNoTracking()
                .FirstAsync(x => x.ProjectId == projectId && x.LocalSequence == witnessEventId, TestContext.Current.CancellationToken);
            eventWitness.Status.Should().Be(ProjectOrchestrationEventStatus.Processing,
                "auch wiederholte erfolglose Nachweisversuche dürfen den durable Stand nicht verändern");
        }

        // Nach der Aufhebung der Quarantäne stößt der Reaper die durable pending Arbeit
        // verbindlich erneut an — das ist gewünschte Recovery. Für die determinierte Prüfung
        // des nachgeholten Rückstellungsstands wird das Projekt daher vor dem späten Nachweis
        // pausiert: Die Rückstellung läuft vollständig, die Wiederaufnahme der Verarbeitung
        // bleibt aber ausgesetzt, statt den geprüften Endzustand sofort wieder zu überholen.
        await harness.SetPausedAsync(true);

        // Nachträglich vollständiger Nachweis: Der Reaper erkennt das Ende und holt die
        // kontrollierte durable Rückstellung nach — Ereignis und Zwischenprompt werden mit
        // Unsicherheitsvermerk auf pending zurückgestellt.
        harness.Backend.IsAgentProcessTreeTerminatedAfterDispose = true;
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetQuarantine(projectId) is null,
            "die Quarantäne wird nach dem nachträglich vollständigen Nachweis aufgehoben");
        await OrchestrationSessionHarness.WaitForAsync(async () =>
        {
            using var scope = harness.Provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var eventWitness = await db.ProjectOrchestrationEvents.AsNoTracking()
                .FirstAsync(x => x.ProjectId == projectId && x.LocalSequence == witnessEventId, CancellationToken.None);
            var promptWitness = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                .FirstAsync(x => x.Id == witnessPromptId, CancellationToken.None);
            return eventWitness.Status == ProjectOrchestrationEventStatus.Pending
                && promptWitness.Status == ProjectOrchestrationUserPromptStatus.Pending;
        }, "nach dem nachträglich vollständigen Nachweis wird die durable Rückstellung kontrolliert nachgeholt");

        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var eventWitness = await db.ProjectOrchestrationEvents.AsNoTracking()
                .FirstAsync(x => x.ProjectId == projectId && x.LocalSequence == witnessEventId, TestContext.Current.CancellationToken);
            eventWitness.ProcessingError.Should().NotBeNullOrWhiteSpace(
                "die nachgeholte Rückstellung trägt den verbindlichen Unsicherheitsvermerk");
            var promptWitness = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                .FirstAsync(x => x.Id == witnessPromptId, TestContext.Current.CancellationToken);
            promptWitness.DeliveryError.Should().Contain("ungeklärt",
                "der unterbrochene Zwischenprompt trägt die ehrliche Unterbrechungsnotiz");
        }

        await harness.Manager.RollbackPluginSwitchAsync(CancellationToken.None);
    }
}
