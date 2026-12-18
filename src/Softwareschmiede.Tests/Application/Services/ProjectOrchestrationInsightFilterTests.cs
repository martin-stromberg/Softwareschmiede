using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Verbindlicher Nachweis der Auditfilter-Übersetzungslücke: Der Freitextfilter muss
/// dieselben deutschen Werkzeug- und Ergebnisbegriffe finden, die die Anzeige aus denselben
/// Rohwerten erzeugt — zusätzlich zu den rohen technischen Schlüsseln des Supports.</summary>
public sealed class ProjectOrchestrationInsightFilterTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), "sws-insight-filter-" + Guid.NewGuid().ToString("N") + ".db");

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Die Anwenderin tippt den in der Liste angezeigten deutschen Ergebnisbegriff —
    /// der Filter muss den Eintrag mit dem englischen Rohwert finden, sonst erlebt sie die
    /// Suche als defekt.</summary>
    [Fact]
    public async Task ListAudit_FilterByGermanOutcomeLabel_FindsRawOutcomeEntry()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId,
            ("complete_work_item", "Success"),
            ("start_issue_task", "Error"));

        var result = await CreateService().ListAuditAsync(projectId, "erfolgreich", ct: TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].ToolName.Should().Be("complete_work_item");
        result[0].Outcome.Should().Be("Success");
    }

    /// <summary>Der angezeigte deutsche Werkzeugname führt zum technischen Rohschlüssel —
    /// auch in anderer Groß-/Kleinschreibung, wie sie die Anwenderin natürlich tippt.</summary>
    [Fact]
    public async Task ListAudit_FilterByGermanToolLabel_FindsRawToolEntry()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId,
            ("complete_work_item", "Success"),
            ("start_issue_task", "Error"));

        var result = await CreateService().ListAuditAsync(projectId, "aufgabe abschließen", ct: TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].ToolName.Should().Be("complete_work_item");
    }

    /// <summary>Die Rohwelt des technischen Supports bleibt unverändert filterbar: exakte
    /// technische Schlüssel und englische Ergebniswerte finden ihre Einträge weiterhin.</summary>
    [Fact]
    public async Task ListAudit_FilterByRawTechnicalValues_StillFindsEntries()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId,
            ("complete_work_item", "Success"),
            ("start_issue_task", "Error"));

        var byToolKey = await CreateService().ListAuditAsync(projectId, "start_issue_task", ct: TestContext.Current.CancellationToken);
        byToolKey.Should().HaveCount(1);
        byToolKey[0].ToolName.Should().Be("start_issue_task");

        var byRawOutcome = await CreateService().ListAuditAsync(projectId, "Error", ct: TestContext.Current.CancellationToken);
        byRawOutcome.Should().HaveCount(1);
        byRawOutcome[0].Outcome.Should().Be("Error");
    }

    /// <summary>Ein Begriff, der weder Rohwert noch deutschen Anzeigenamen noch Repository
    /// berührt, bleibt ehrlich leer — keine Scheintreffer durch die Übersetzungserweiterung.</summary>
    [Fact]
    public async Task ListAudit_FilterWithoutAnyMatch_ReturnsEmpty()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId, ("complete_work_item", "Success"));

        var result = await CreateService().ListAuditAsync(projectId, "deniseingabenichtgibt", ct: TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    /// <summary>Teilbegriffe der deutschen Anzeigenamen werden gefunden (Live-Filter während
    /// der Eingabe): „fehlgeschlag" findet den Ergebniswert „fehlgeschlagen"/Error.</summary>
    [Fact]
    public async Task ListAudit_FilterByPartialGermanLabel_FindsEntry()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId,
            ("complete_work_item", "Success"),
            ("start_issue_task", "Error"));

        var result = await CreateService().ListAuditAsync(projectId, "fehlgeschlag", ct: TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].Outcome.Should().Be("Error");
    }

    /// <summary>Unbekannte Rohwerte werden in der Anzeige ehrlich unverändert durchgereicht —
    /// keine erfundene Übersetzung zukünftiger Werkzeuge; die inverse Filterabbildung bleibt
    /// leer und verfälscht keine Treffer.</summary>
    [Fact]
    public void DisplayNames_UnknownValuesPassThroughUnchanged()
    {
        ProjectOrchestrationAuditDisplayNames.FormatToolName("kuenftiges_werkzeug").Should().Be("kuenftiges_werkzeug");
        ProjectOrchestrationAuditDisplayNames.FormatOutcome("UnknownOutcome").Should().Be("UnknownOutcome");
        ProjectOrchestrationAuditDisplayNames.GetToolNameRawValuesMatchingDisplayFilter(string.Empty).Should().BeEmpty();
        ProjectOrchestrationAuditDisplayNames.GetOutcomeRawValuesMatchingDisplayFilter("  ").Should().BeEmpty();
    }

    /// <summary>Die Session-Lebenszykluswerte stehen produktiv im Ergebnisfeld von Einträgen
    /// des Werkzeugs „orchestration_session" — der deutsche Fachbegriff der Anzeige
    /// („Session für Pluginwechsel beendet") muss diese Einträge über die inverse
    /// Ergebnisabbildung finden, sonst bleibt genau die in der Liste sichtbare Welt unfilterbar.</summary>
    [Fact]
    public async Task ListAudit_FilterByGermanLifecycleLabel_FindsProductionShapedEntry()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId,
            ("orchestration_session", "session-terminated-plugin-switch"),
            ("complete_work_item", "Success"));

        var result = await CreateService().ListAuditAsync(projectId, "session für pluginwechsel", ct: TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].ToolName.Should().Be("orchestration_session");
        result[0].Outcome.Should().Be("session-terminated-plugin-switch");
    }

    /// <summary>Zusammengesetzte Ergebniswerte der produktiven Form „schlüssel:detail" —
    /// etwa ein Sessionfehler mit der Ausnahmeart als Anhang — werden über den deutschen
    /// Schlüsselbegriff gefunden: Der inverse Treffer vergleicht das Präfix „schlüssel:",
    /// nicht nur die exakte Zeichenfolge, die im Detailfall nie gespeichert wird.</summary>
    [Fact]
    public async Task ListAudit_FilterByGermanLifecycleLabel_FindsCompositeOutcomeEntry()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId,
            ("orchestration_session", "session-error:InvalidOperationException"),
            ("complete_work_item", "Success"));

        var result = await CreateService().ListAuditAsync(projectId, "sessionfehler", ct: TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].Outcome.Should().Be("session-error:InvalidOperationException");
    }

    /// <summary>Die inverse Präfixerweiterung erzeugt keine Scheintreffer: Ein anderer
    /// Lebenszykluswert, der zwar mit „session-" beginnt, aber einen anderen Schlüssel trägt,
    /// bleibt beim Filtern nach einem bestimmten deutschen Lebenszyklusbegriff ausgeschlossen.</summary>
    [Fact]
    public async Task ListAudit_FilterByGermanLifecycleLabel_ExcludesOtherLifecycleKeys()
    {
        var projectId = Guid.NewGuid();
        await SeedAsync(projectId,
            ("orchestration_session", "session-started"),
            ("orchestration_session", "session-error:TimeoutException"));

        var result = await CreateService().ListAuditAsync(projectId, "session gestartet", ct: TestContext.Current.CancellationToken);

        result.Should().HaveCount(1);
        result[0].Outcome.Should().Be("session-started");
    }

    private async Task SeedAsync(Guid projectId, params (string ToolName, string Outcome)[] entries)
    {
        await using var db = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}");
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        db.Projects.Add(new Project { Id = projectId, Name = "Filter-Testprojekt", CreatedAt = DateTimeOffset.UtcNow });
        foreach (var (toolName, outcome) in entries)
        {
            db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
            {
                ProjectId = projectId,
                CanonicalRepositoryAddress = "github.com/example/repo",
                ToolName = toolName,
                Outcome = outcome,
                CorrelationId = Guid.NewGuid().ToString(),
                TimestampUtc = DateTimeOffset.UtcNow,
            });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private ProjectOrchestrationInsightService CreateService()
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}");
        // Der Sessionmanager wird ausschließlich in GetAsync (Session-Einsicht) benötigt;
        // der hier geprüfte Auditfilter berührt ihn nicht.
        return new ProjectOrchestrationInsightService(db, null!);
    }
}
