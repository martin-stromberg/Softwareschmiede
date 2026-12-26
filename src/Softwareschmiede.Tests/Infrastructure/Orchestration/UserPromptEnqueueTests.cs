using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Exceptions;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Direkte Tests der fachlichen Ablehnungsregeln des UI-seitigen Zwischenprompt-Dienstes
/// <see cref="ProjectOrchestrationUserPromptService.EnqueueAsync"/>: verständliche Ablehnung statt
/// Trunkierung bei der 64-KiB-Grenze, Grenzfall exakt 64 KiB ohne Abschneiden sowie die übrigen
/// Ablehnungsregeln (leer, klassischer Modus, fehlende Session). Der Session-Host-Hintergrundbetrieb
/// bleibt über das gemeinsame Harness real, nur gestartet zu sein ist hier nicht Prüfgegenstand.</summary>
public sealed class UserPromptEnqueueTests
{
    private static ProjectOrchestrationUserPromptService CreateService(IServiceScope scope, OrchestrationSessionHarness harness)
        => new(
            scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>(),
            scope.ServiceProvider.GetRequiredService<AppSettingService>(),
            harness.Manager);

    /// <summary>Ein Zwischenprompt oberhalb der 64-KiB-Grenze wird verständlich abgelehnt;
    /// es entsteht weder ein trunkierter noch sonst irgendein durable Datensatz.</summary>
    [Fact]
    public async Task EnqueueAsync_RejectsOversize_AndPersistsNothing()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetPersistedSessionIdAsync("session-fuer-groessenregel");
        var oversized = new string('x', OrchestrationPromptValidator.MaximumUtf8Bytes + 1);

        using var scope = harness.Provider.CreateScope();
        var sut = CreateService(scope, harness);
        var act = () => sut.EnqueueAsync(harness.ProjectId, oversized, TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<PromptTooLongException>()).Which;
        ex.Message.Should().Contain("64 KiB", "die Ablehnung benennt die verbindliche Grenze verständlich");
        ex.Message.Should().Contain("nicht", "die Ablehnung erklärt, dass nichts gespeichert oder abgeschnitten wird");

        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ProjectOrchestrationUserPrompts.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "die Größenablehnung hinterlässt keinen (trunkierten) Warteschlangeneintrag");
    }

    /// <summary>Der Grenzfall exakt 64 KiB wird vollständig und unverkürzt durable aufgenommen.</summary>
    [Fact]
    public async Task EnqueueAsync_AcceptsExactly64KiB_WithoutTruncation()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetPersistedSessionIdAsync("session-fuer-grenzfall");
        var exactly = new string('a', OrchestrationPromptValidator.MaximumUtf8Bytes);

        using var scope = harness.Provider.CreateScope();
        var sut = CreateService(scope, harness);
        var prompt = await sut.EnqueueAsync(harness.ProjectId, exactly, TestContext.Current.CancellationToken);

        prompt.PromptText.Should().Be(exactly, "exakt 64 KiB werden nicht abgeschnitten");

        // Persistenz direkt aus der Datenbank prüfen statt nur über das Rückgabeobjekt.
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var persisted = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
            .SingleAsync(x => x.Id == prompt.Id, TestContext.Current.CancellationToken);
        persisted.PromptText.Should().HaveLength(OrchestrationPromptValidator.MaximumUtf8Bytes,
            "der durable Datensatz enthält den vollständigen Grenzfall-Text ohne Trunkierung");
        persisted.PromptText.Should().Be(exactly);
    }

    /// <summary>Ein leerer Zwischenprompt wird verständlich abgelehnt und nicht gespeichert.</summary>
    [Fact]
    public async Task EnqueueAsync_RejectsEmpty_PersistingNothing()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetPersistedSessionIdAsync("session-fuer-leerregel");

        using var scope = harness.Provider.CreateScope();
        var sut = CreateService(scope, harness);
        var act = () => sut.EnqueueAsync(harness.ProjectId, "   ", TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.Message.Should().Contain("darf nicht leer sein");
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ProjectOrchestrationUserPrompts.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Im klassischen Modus werden Zwischenprompts grundsätzlich abgelehnt.</summary>
    [Fact]
    public async Task EnqueueAsync_RejectsInClassicMode()
    {
        await using var harness = new OrchestrationSessionHarness();

        using var scope = harness.Provider.CreateScope();
        var sut = CreateService(scope, harness);
        var act = () => sut.EnqueueAsync(harness.ProjectId, "zulässiger text", TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.Message.Should().Contain("smart");
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ProjectOrchestrationUserPrompts.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Ohne jede bestehende Orchestrierungs-Session wird verständlich abgelehnt,
    /// damit kein unzustellbarer Warteschlangenrest entsteht.</summary>
    [Fact]
    public async Task EnqueueAsync_RejectsWithoutAnySession()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        using var scope = harness.Provider.CreateScope();
        var sut = CreateService(scope, harness);
        var act = () => sut.EnqueueAsync(harness.ProjectId, "zulässiger text", TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.Message.Should().Contain("keine aktive Orchestrierungs-Session");
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ProjectOrchestrationUserPrompts.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Die Warteschlangenabfrage filtert bereits zugestellte Aufnahmen vor der
    /// Ergebnisbegrenzung. Dadurch kann selbst ein langer abgeschlossener Verlauf niemals den
    /// aktuell wartenden FIFO-Kopf aus der Anzeige verdrängen.</summary>
    [Fact]
    public async Task ListQueueVisibleAsync_ExcludesCompletedBacklogBeforeLimit()
    {
        await using var harness = new OrchestrationSessionHarness();
        using var scope = harness.Provider.CreateScope();
        var sut = CreateService(scope, harness);
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var baseTime = DateTimeOffset.UtcNow.AddHours(-2);
        for (var i = 0; i < 105; i++)
        {
            db.ProjectOrchestrationUserPrompts.Add(new()
            {
                ProjectId = harness.ProjectId,
                PromptText = "abgeschlossen " + i,
                CreatedUtc = baseTime.AddSeconds(i),
                Status = ProjectOrchestrationUserPromptStatus.Completed,
            });
        }
        db.ProjectOrchestrationUserPrompts.Add(new()
        {
            ProjectId = harness.ProjectId,
            PromptText = "aktuell wartend",
            CreatedUtc = baseTime.AddMinutes(3),
            Status = ProjectOrchestrationUserPromptStatus.Pending,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var visible = await sut.ListQueueVisibleAsync(harness.ProjectId, ct: TestContext.Current.CancellationToken);

        visible.Should().ContainSingle(x => x.PromptText == "aktuell wartend");
        visible.Should().NotContain(x => x.Status == ProjectOrchestrationUserPromptStatus.Completed);
    }

    /// <summary>Die Löschung ist durable und atomar auf den noch wartenden Stand begrenzt: Ein
    /// Pending-Prompt verschwindet vollständig aus der FIFO, während bereits begonnene oder
    /// abgeschlossene Zustellungen erhalten bleiben und ehrlich als nicht mehr löschbar gemeldet werden.</summary>
    [Fact]
    public async Task DeletePendingAsync_RemovesOnlyPendingPrompts()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetPersistedSessionIdAsync("session-fuer-loeschregel");

        using var scope = harness.Provider.CreateScope();
        var sut = CreateService(scope, harness);
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();

        // Die drei Ausgangszustände werden direkt durable hergestellt statt über EnqueueAsync:
        // Jeder Einreihe-Aufruf weckt den realen Session-Host des Harness, der den ältesten
        // wartenden Prompt zeitabhängig bereits in die Zustellung übernommen haben kann — die
        // Löschregel-Abnahme wäre dann eine reine Timingfrage des parallelen Regressionslaufs
        // ohne fachlichen Gehalt. Die Annahme- und Validierungslogik von EnqueueAsync selbst
        // ist durch die übrigen Tests dieser Datei gedeckt und hier nicht Prüfgegenstand.
        var baseTime = DateTimeOffset.UtcNow;
        var pending = new Softwareschmiede.Domain.Entities.ProjectOrchestrationUserPrompt
        {
            ProjectId = harness.ProjectId,
            PromptText = "wartender prompt",
            Status = ProjectOrchestrationUserPromptStatus.Pending,
            CreatedUtc = baseTime,
        };
        var processing = new Softwareschmiede.Domain.Entities.ProjectOrchestrationUserPrompt
        {
            ProjectId = harness.ProjectId,
            PromptText = "zustellung begonnen",
            Status = ProjectOrchestrationUserPromptStatus.Processing,
            CreatedUtc = baseTime.AddSeconds(1),
        };
        var completed = new Softwareschmiede.Domain.Entities.ProjectOrchestrationUserPrompt
        {
            ProjectId = harness.ProjectId,
            PromptText = "bereits zugestellt",
            Status = ProjectOrchestrationUserPromptStatus.Completed,
            CreatedUtc = baseTime.AddSeconds(2),
        };
        db.ProjectOrchestrationUserPrompts.AddRange(pending, processing, completed);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await sut.DeletePendingAsync(harness.ProjectId, pending.Id, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await sut.DeletePendingAsync(harness.ProjectId, processing.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await sut.DeletePendingAsync(harness.ProjectId, completed.Id, TestContext.Current.CancellationToken)).Should().BeFalse();

        var remaining = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
            .Where(x => x.ProjectId == harness.ProjectId)
            .OrderBy(x => x.CreatedUtc)
            .ToListAsync(TestContext.Current.CancellationToken);
        remaining.Select(x => x.Id).Should().BeEquivalentTo([processing.Id, completed.Id]);
        remaining.Should().NotContain(x => x.Id == pending.Id,
            "ein erfolgreich gelöschter wartender Prompt kann vom Host nicht mehr ausgewählt und daher niemals zugestellt werden");
    }
}
