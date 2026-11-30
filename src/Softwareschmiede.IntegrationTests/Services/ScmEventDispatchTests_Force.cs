using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.IntegrationTests.Services;

/// <summary>„Jetzt verarbeiten" (Issue #471) über echtes SQLite: Überdauerung und einmaliger
/// Konsum der persistierten Freischaltung durch den regulären Poll-Dispatch sowie die
/// Limit-Überstimmung auf dem internen Aufbereitungspfad. Die übrigen Zulassungsgates
/// (Limit, Vorgänger, Pause, Bereitschafts- und Schutzprüfungen) deckt
/// <c>ScmEventForceTests</c> auf demselben Dispatch-Pfad ab.</summary>
public sealed class ScmEventDispatchTests_Force
{
    /// <summary>Die Freischaltung überdauert den Setz-Konsum-Abstand: Bleibt das Flag in der
    /// Datenbank stehen (z. B. Absturz zwischen Benutzeraktion und Dispatch), konsumiert es der
    /// nächste reguläre Poll und liefert — statt verloren zu gehen.</summary>
    [Fact]
    public async Task ForceFlag_SurvivesUntilConsumedByRegularPoll()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);
        // Zustand nach der Force-Mutation (vor dem Dispatch): Flag gesetzt, fällig gemacht.
        var forceUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            await db.ScmIncomingEvents.Where(x => x.Id == eventId)
                .ExecuteUpdateAsync(x => x
                    .SetProperty(e => e.Status, ScmIncomingEventStatus.Wartend)
                    .SetProperty(e => e.Reason, "Startfehler: kontrolliert.")
                    .SetProperty(e => e.ForceRequestedUtc, (long?)forceUtc)
                    .SetProperty(e => e.NextAttemptUtc, (long?)null),
                    cancellationToken: TestContext.Current.CancellationToken);
        }

        // Regulärer Poll-Weg (kein expliziter Force-Dispatch): die Überwachung lässt das
        // fällige Ereignis laufen, der Dispatch-Pfad konsumiert das Flag einmalig.
        await fixture.Monitor.RunOnceAsync(TestContext.Current.CancellationToken);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Single(fixture.Prompts);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var entries = await db.LogEntries.Where(x => x.WorkItemId == taskId)
                .ToListAsync(TestContext.Current.CancellationToken);
            var forcedEntry = Assert.Single(entries, x => x.Type == LogEntryType.SystemMessage
                && x.Content.Contains("einmalig vom Anwender erzwungen", StringComparison.Ordinal));
            Assert.Contains("Startfehler: kontrolliert.", forcedEntry.Content);
        }
    }

    /// <summary>Überstimmung auch im Aufbereitungspfad: Der interne Auftrag wartet regulär am
    /// globalen Limit und startet erzwungen ohne Reservierung.</summary>
    [Fact]
    public async Task Force_PreparationEvent_GlobalLimitReached_DeliversAnalysis()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await fixture.SetSettingAsync(ScmEventExecutionLimitService.GlobalLimitKey, "1");
        await fixture.SetSettingAsync(AppSettingService.ScmIssuePreparationEnabledKey, "true");
        fixture.ConfigureIssue();
        var (_, firstId) = await fixture.AddAsync(configured: true);
        var (_, prepId) = await fixture.AddPreparationAsync(ScmDispatchFixture.AiPrefix);
        await fixture.DispatchAsync(firstId);
        Assert.Equal("Zugestellt", (await fixture.EventAsync(firstId)).Status);
        Assert.Single(fixture.Sessions);
        await fixture.DispatchAsync(prepId);
        var waiting = await fixture.EventAsync(prepId);
        Assert.Equal("Wartend", waiting.Status);
        Assert.Contains("Limit", waiting.Reason);

        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(prepId, (_, _, _)
                => Task.FromResult<string?>(ScmDispatchFixture.AiPrefix), TestContext.Current.CancellationToken);
        }

        var item = await fixture.EventAsync(prepId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Equal(2, fixture.Sessions.Count);
        var prompt = Assert.Single(fixture.Prompts,
            x => x.Contains("IssueAufbereitung", StringComparison.Ordinal));
        // Analyse-Prompt (wie Dispatch_Preparation_…): die Qualitätskriterien liegen
        // JSON-escaped in request.body — Umlaute sind im Rohtext codiert.
        var promptBody = System.Text.Json.JsonDocument.Parse(prompt).RootElement
            .GetProperty("request").GetProperty("body").GetString()!;
        Assert.Contains("Verständlichkeit", promptBody);
        Assert.Contains("Issue Titel 9", promptBody);
    }
}
