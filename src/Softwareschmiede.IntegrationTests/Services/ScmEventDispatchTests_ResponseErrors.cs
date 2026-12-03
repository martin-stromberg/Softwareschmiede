using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.IntegrationTests.Services;

/// <summary>Lokaler Fehler-Rückkanal für korrigierbare Antwortablagen (Issue #522): Ungültige
/// Kanaldateien erzeugen pro Datei einen strukturierten Eintrag in <c>error.json</c>, halten das
/// Ereignis im selben Versuch für eine korrigierte Neuablage offen und erschöpfen erst nach
/// <see cref="ScmEventOptions.MaxResponseCorrectionRounds"/> <em>unterschiedlichen</em> Fehlerbildern
/// in <c>VerarbeitungUngeklärt</c>. Kanalweite Integritätsfehler bleiben sofort terminal.</summary>
public sealed class ScmEventDispatchTests_ResponseErrors
{
    /// <summary>Pflichtszenario: Eine syntaktisch ungültige <c>complete.json</c> wird als
    /// parse-Fehler je Datei zurückgemeldet; die korrigierte Neuablage im selben Versuch
    /// räumt den Rückkanal auf und führt das Ereignis zum Abschluss.</summary>
    [Fact]
    public async Task Reconcile_InvalidComplete_WritesErrorFile_ThenCorrectedCompletes()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);
        var delivered = await SeedEventWithExchangeAsync(fixture, eventId);
        var directory = delivered.ExchangePath!;
        var errorPath = Path.Combine(directory, "error.json");

        await WriteAcceptedAsync(delivered);
        await File.WriteAllTextAsync(Path.Combine(directory, "complete.json"),
            "{\"protocolVersion\":1,\"eventId\":", TestContext.Current.CancellationToken);

        // Erster Abgleich stabilisiert nur die Dateibeobachtung, zweiter liest den Fehler.
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.InBearbeitung, item.Status);
        Assert.Equal(1, item.ExchangeCorrectionCount);
        Assert.NotNull(item.ExchangeErrorJson);
        Assert.Contains("complete.json", item.Reason);
        Assert.Contains("Runde 1 von 3", item.Reason);
        var report = await ReadErrorReportAsync(delivered);
        Assert.Equal(eventId, report.EventId);
        Assert.Equal(delivered.DeliveryAttemptId, report.AttemptId);
        Assert.Equal(1, report.Round);
        Assert.Equal(ScmEventExchangeProtocol.ErrorReportInstruction, report.Instruction);
        var fileError = Assert.Single(report.Errors);
        Assert.Equal("complete.json", fileError.File);
        Assert.Equal("parse", fileError.Kind);
        Assert.NotNull(fileError.LineNumber);
        Assert.NotNull(fileError.BytePositionInLine);

        // Korrigierte Neuablage im selben Versuch: Der Rückkanal wird aufgeräumt und der
        // Abschluss regulär verarbeitet (inklusive Pull-Request-Verknüpfung).
        await WriteCompleteAsync(delivered, pullRequestNumber: 7);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.Verarbeitet, item.Status);
        Assert.Null(item.Reason);
        Assert.Null(item.ExchangeErrorJson);
        Assert.False(File.Exists(errorPath));
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var reference = Assert.Single(await db.PullRequestReferences.ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(taskId, reference.WorkItemId);
        Assert.Equal(7, reference.PullRequestNumber);
    }

    /// <summary>Pflichtszenario: Ein unverändertes Fehlerbild zählt keine neue Korrekturrunde —
    /// eine von der CLI gelöschte <c>error.json</c> wird nur nachgeschrieben. Erst die
    /// (MaxResponseCorrectionRounds+1)-te <em>unterschiedliche</em> ungültige Ablage lässt das
    /// Ereignis ungeklärt enden; der persistierte Zählerstand übersteht dabei jeden Abgleich.
    /// Die weiterhin gültig vorliegende <c>accepted.json</c> darf den erschöpften, terminalen
    /// Status in den Folge-Abgleichen nicht wieder auf InBearbeitung zurücknehmen — die
    /// Klärung bleibt manuell (ResendAsync).</summary>
    [Fact]
    public async Task Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        // Kleineres Limit für den Test — der Zählerstand liegt in der Datenbank und
        // übersteht jede Rehydration des Abgleichs.
        fixture.Services.GetRequiredService<IOptions<ScmEventOptions>>().Value.MaxResponseCorrectionRounds = 2;
        var (_, eventId) = await fixture.AddAsync(configured: true);
        var delivered = await SeedEventWithExchangeAsync(fixture, eventId);
        var directory = delivered.ExchangePath!;
        var errorPath = Path.Combine(directory, "error.json");
        var completePath = Path.Combine(directory, "complete.json");
        var runId = Guid.Parse(delivered.CliRunId!);

        // Normallage: Die korrelierte Annahme liegt bereits vor; sie bleibt für alle
        // weiteren Abgleiche gültig und stabil lesbar.
        await WriteAcceptedAsync(delivered);

        // Erstes Fehlerbild: syntaktisch ungültiges complete.json.
        await File.WriteAllTextAsync(completePath, "{\"protocolVersion\":1,\"eventId\":", TestContext.Current.CancellationToken);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);
        var item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.InBearbeitung, item.Status);
        Assert.Equal(1, item.ExchangeCorrectionCount);
        Assert.True(File.Exists(errorPath));

        // Gleiches Fehlerbild erneut gelesen: keine neue Runde; eine gelöschte
        // Rückmeldedatei wird lediglich nachgeschrieben.
        File.Delete(errorPath);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);
        item = await fixture.EventAsync(eventId);
        Assert.Equal(1, item.ExchangeCorrectionCount);
        Assert.True(File.Exists(errorPath));

        // Zweites, anderes Fehlerbild: fachlich unvollständiger Abschluss.
        await File.WriteAllTextAsync(completePath, JsonSerializer.Serialize(
            new ScmExchangeComplete(1, eventId, delivered.DeliveryAttemptId!.Value, runId, []), TestJson.Options),
            TestContext.Current.CancellationToken);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);
        item = await fixture.EventAsync(eventId);
        Assert.Equal(2, item.ExchangeCorrectionCount);
        Assert.NotEqual(ScmIncomingEventStatus.VerarbeitungUngeklärt, item.Status);

        // Drittes, wieder anderes Fehlerbild (fremde Korrelation): Die Runden sind
        // erschöpft und das Ereignis endet ungeklärt mit dem letzten Fehler als Grund.
        await File.WriteAllTextAsync(completePath, JsonSerializer.Serialize(
            new ScmExchangeComplete(1, Guid.NewGuid(), delivered.DeliveryAttemptId!.Value, runId, [], false, Report: "fertig."), TestJson.Options),
            TestContext.Current.CancellationToken);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.VerarbeitungUngeklärt, item.Status);
        Assert.True(item.ExchangeCorrectionCount > 2);
        Assert.Contains("complete.json", item.Reason);
        Assert.Contains("Korrekturrunden", item.Reason);
        var exhaustedReason = item.Reason;
        var exhaustedCount = item.ExchangeCorrectionCount;

        // Folge-Abgleich bei unverändert gültiger accepted.json und unverändertem letztem
        // Fehlerbild: Der erschöpfte Endzustand ist terminal — keine Rücknahme auf
        // InBearbeitung, Grund und Zählerstand bleiben unverändert.
        await fixture.DispatchAsync(eventId);
        item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.VerarbeitungUngeklärt, item.Status);
        Assert.Equal(exhaustedReason, item.Reason);
        Assert.Equal(exhaustedCount, item.ExchangeCorrectionCount);
    }

    /// <summary>Pflichtszenario: Eine fachlich ungültige Aktionsdatei wird als schema-Fehler
    /// der benannten Datei gemeldet — nicht als Fehlschlag in <c>results/{id}.json</c>.
    /// Die korrigierte Ablage wird regulär ausgeführt.</summary>
    [Fact]
    public async Task Reconcile_InvalidAction_ReportsError_NotAResult()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        var delivered = await SeedEventWithExchangeAsync(fixture, eventId);
        var directory = delivered.ExchangePath!;
        var actionId = Guid.NewGuid();
        var resultFile = Path.Combine(directory, "results", actionId + ".json");
        var responsesBefore = fixture.Responses.Count;

        await WriteAcceptedAsync(delivered);
        await WriteActionAsync(delivered, actionId, "bogusKind", "x");

        // Erster Abgleich stabilisiert die Dateibeobachtung, zweiter liest den Fehler.
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.InBearbeitung, item.Status);
        Assert.Equal(1, item.ExchangeCorrectionCount);
        var report = await ReadErrorReportAsync(delivered);
        var fileError = Assert.Single(report.Errors);
        Assert.Equal("actions/" + actionId + ".json", fileError.File);
        Assert.Equal("schema", fileError.Kind);
        // Ungültige Aktionsablage ist kein ausgeführtes Ergebnis — keine results-Datei
        // und keine Remote-Ausführung.
        Assert.False(File.Exists(resultFile));
        Assert.Equal(responsesBefore, fixture.Responses.Count);

        // Korrigierte Neuablage im selben Versuch: Aktion wird ausgeführt und bestätigt.
        await WriteActionAsync(delivered, actionId, "comment", "Bearbeitungsstand gemeldet.");
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Null(item.ExchangeErrorJson);
        Assert.False(File.Exists(Path.Combine(directory, "error.json")));
        var response = Assert.Single(fixture.Responses, x => x.ActionId == actionId.ToString("D"));
        Assert.Equal(ScmResponseKind.Comment, response.Kind);
        Assert.True(File.Exists(resultFile));
        var result = JsonSerializer.Deserialize<ScmExchangeActionResult>(
            await File.ReadAllTextAsync(resultFile, TestContext.Current.CancellationToken), TestJson.Options)!;
        Assert.True(result.Success);
    }

    /// <summary>Pflichtszenario: Die Korrekturwartung verbraucht keinen neuen Zustellversuch —
    /// <see cref="ScmIncomingEvent.Attempts"/>, <see cref="ScmIncomingEvent.DeliveryAttemptId"/>
    /// und die Annahme bleiben unverändert. Ein kanalweiter Integritätsfehler (verändertes
    /// <c>request.json</c>) bleibt dagegen sofort terminal, ohne <c>error.json</c>.</summary>
    [Fact]
    public async Task Reconcile_CorrectionKeepsAttempt_IntegrityStaysTerminal()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        var delivered = await SeedEventWithExchangeAsync(fixture, eventId);
        var directory = delivered.ExchangePath!;
        var errorPath = Path.Combine(directory, "error.json");

        await File.WriteAllTextAsync(Path.Combine(directory, "accepted.json"),
            "{\"protocolVersion\":", TestContext.Current.CancellationToken);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);
        var item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.Zugestellt, item.Status);
        Assert.Equal(1, item.ExchangeCorrectionCount);
        Assert.True(File.Exists(errorPath));
        var attempts = item.Attempts;
        var attemptId = item.DeliveryAttemptId;

        // Korrigierte Annahme im selben Versuch: keine neue Zustellung, kein neuer Versuch.
        await WriteAcceptedAsync(delivered);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);
        item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.InBearbeitung, item.Status);
        Assert.NotNull(item.AcceptedUtc);
        Assert.Equal(attempts, item.Attempts);
        Assert.Equal(attemptId, item.DeliveryAttemptId);
        Assert.Null(item.ExchangeErrorJson);
        Assert.False(File.Exists(errorPath));

        // Host-Integrität: Ein verändertes request.json bleibt eine kanalweite Diagnose —
        // sofort unklar, ohne korrigierbare Rückmeldung im Versuchsverzeichnis.
        var request = JsonSerializer.Deserialize<ScmExchangeRequest>(
            await File.ReadAllTextAsync(Path.Combine(directory, "request.json"), TestContext.Current.CancellationToken),
            TestJson.Options)!;
        await File.WriteAllTextAsync(Path.Combine(directory, "request.json"),
            JsonSerializer.Serialize(request with { Body = "manipulierter Auftrag" }, TestJson.Options),
            TestContext.Current.CancellationToken);
        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.VerarbeitungUngeklärt, item.Status);
        Assert.Contains("verändert", item.Reason);
        Assert.False(File.Exists(errorPath));
    }

    /// <summary>Pflichtszenario im Aufbereitungspfad: Eine ungültige <c>complete.json</c>
    /// hält das Aufbereitungs-Ereignis ebenfalls für die korrigierte Neuablage offen —
    /// die korrigierte Ablage (issueBodyUpdate + Kommentar + Abschluss) wird regulär verarbeitet.</summary>
    [Fact]
    public async Task ReconcilePreparation_InvalidComplete_WaitsForCorrection()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await EnableAsync(fixture);
        fixture.ConfigureIssue();
        var (_, eventId) = await fixture.AddPreparationAsync(ScmDispatchFixture.AiPrefix);
        var delivered = await SeedEventWithExchangeAsync(fixture, eventId);
        var directory = delivered.ExchangePath!;
        var runId = Guid.Parse(delivered.CliRunId!);
        var errorPath = Path.Combine(directory, "error.json");

        await WriteAcceptedAsync(delivered);
        await File.WriteAllTextAsync(Path.Combine(directory, "complete.json"),
            "{\"protocolVersion\":1,", TestContext.Current.CancellationToken);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.InBearbeitung, item.Status);
        Assert.Equal(1, item.ExchangeCorrectionCount);
        Assert.True(File.Exists(errorPath));
        var report = await ReadErrorReportAsync(delivered);
        var fileError = Assert.Single(report.Errors);
        Assert.Equal("complete.json", fileError.File);
        Assert.Equal("parse", fileError.Kind);

        // Korrigierte Neuablage: Aufbereitungs-Ergebnis als Kanalaktionen plus korrelierter Abschluss.
        var bodyActionId = Guid.NewGuid();
        var commentActionId = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(directory, "actions"));
        await File.WriteAllTextAsync(Path.Combine(directory, "actions", bodyActionId + ".json"), JsonSerializer.Serialize(
            new ScmExchangeAction(1, eventId, delivered.DeliveryAttemptId!.Value, runId, bodyActionId,
                "issueBodyUpdate", Body: "Optimierte Anforderungsbeschreibung."), TestJson.Options), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, "actions", commentActionId + ".json"), JsonSerializer.Serialize(
            new ScmExchangeAction(1, eventId, delivered.DeliveryAttemptId!.Value, runId, commentActionId,
                "comment", Body: "Analyse dokumentiert."), TestJson.Options), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, "complete.json"), JsonSerializer.Serialize(
            new ScmExchangeComplete(1, eventId, delivered.DeliveryAttemptId!.Value, runId,
                [bodyActionId, commentActionId], false, Report: "Beschreibung optimiert."), TestJson.Options),
            TestContext.Current.CancellationToken);

        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.Verarbeitet, item.Status);
        Assert.Null(item.Reason);
        Assert.False(File.Exists(errorPath));
        var update = Assert.Single(fixture.Responses, x => x.Kind == ScmResponseKind.IssueBodyUpdate);
        Assert.Equal("Optimierte Anforderungsbeschreibung.", update.Body);
    }

    /// <summary>Liefert ein zugestelltes Ereignis mit gesetztem Versuchskanal
    /// (<see cref="ScmIncomingEvent.DeliveryAttemptId"/>, <see cref="ScmIncomingEvent.CliRunId"/>,
    /// <see cref="ScmIncomingEvent.ExchangePath"/>); Kanaldateien schreiben die Aufrufer je Szenario.</summary>
    private static async Task<ScmIncomingEvent> SeedEventWithExchangeAsync(ScmDispatchFixture fixture, Guid eventId)
    {
        await fixture.DispatchAsync(eventId);
        var delivered = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.Zugestellt, delivered.Status);
        return delivered;
    }

    private static Task WriteAcceptedAsync(ScmIncomingEvent delivered)
        => File.WriteAllTextAsync(Path.Combine(delivered.ExchangePath!, "accepted.json"),
            JsonSerializer.Serialize(new ScmExchangeAccepted(1, delivered.Id,
                delivered.DeliveryAttemptId!.Value, Guid.Parse(delivered.CliRunId!)), TestJson.Options));

    private static Task WriteCompleteAsync(ScmIncomingEvent delivered, int? pullRequestNumber, Guid[]? actionIds = null)
        => File.WriteAllTextAsync(Path.Combine(delivered.ExchangePath!, "complete.json"),
            JsonSerializer.Serialize(new ScmExchangeComplete(1, delivered.Id,
                delivered.DeliveryAttemptId!.Value, Guid.Parse(delivered.CliRunId!),
                actionIds ?? [], false, Report: "PR angelegt.", PullRequestNumber: pullRequestNumber), TestJson.Options));

    private static Task WriteActionAsync(ScmIncomingEvent delivered, Guid actionId, string kind, string body)
        => File.WriteAllTextAsync(Path.Combine(delivered.ExchangePath!, "actions", actionId + ".json"),
            JsonSerializer.Serialize(new ScmExchangeAction(1, delivered.Id,
                delivered.DeliveryAttemptId!.Value, Guid.Parse(delivered.CliRunId!),
                actionId, kind, Body: body), TestJson.Options));

    private static async Task<ScmExchangeErrorReport> ReadErrorReportAsync(ScmIncomingEvent delivered)
        => JsonSerializer.Deserialize<ScmExchangeErrorReport>(
            await File.ReadAllTextAsync(Path.Combine(delivered.ExchangePath!, "error.json"), TestContext.Current.CancellationToken),
            ScmEventExchangeProtocol.Json)!;

    private static async Task EnableAsync(ScmDispatchFixture fixture)
        => await fixture.SetSettingAsync(AppSettingService.ScmIssuePreparationEnabledKey, "true");
}
