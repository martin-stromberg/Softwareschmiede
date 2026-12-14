using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.TestSupport;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>„Jetzt verarbeiten" (Issue #471): persistierte Einmal-Freischaltung — nur die
/// Zulassungs- und Verzögerungsgates werden überstimmt; Validierung, Bereitschafts- und
/// Schutzprüfungen sowie die Einmaligkeit der Freischaltung bleiben wirksam.</summary>
public sealed class ScmEventForceTests
{
    /// <summary>Ein hart gestoppter Wartedatensatz (NextAttemptUtc = long.MaxValue) wird nach
    /// dem Erzwingen regulär zugestellt; Flag und Fälligkeit sind verbraucht, das Protokoll
    /// benennt den überstimmten Grund.</summary>
    [Fact]
    public async Task Force_HardStoppedEvent_DeliversOnce_AndLogsOverriddenReason()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);
        await HardStopAsync(fixture, eventId, "Startfehler: kontrolliert.");

        // Regulärer Anlauf bewegt einen Hard-Stop nicht mehr.
        await fixture.DispatchAsync(eventId);
        Assert.Equal("Wartend", (await fixture.EventAsync(eventId)).Status);
        Assert.Empty(fixture.Sessions);

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Null(item.NextAttemptUtc);
        Assert.Single(fixture.Sessions);
        Assert.Single(fixture.Prompts);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var entries = await db.LogEntries.Where(x => x.WorkItemId == taskId).ToListAsync(TestContext.Current.CancellationToken);
            var forcedEntry = Assert.Single(entries, x => x.Type == LogEntryType.SystemMessage
                && x.Content.Contains("einmalig vom Anwender erzwungen", StringComparison.Ordinal));
            Assert.Contains("Startfehler: kontrolliert.", forcedEntry.Content);
        }
    }

    /// <summary>Die Vorgänger-Reihenfolge ist ein Zulassungsgate: Das Folgeereignis wird am
    /// noch unverarbeiteten ersten Ereignis derselben Aufgabe vorbei zugestellt.</summary>
    [Fact]
    public async Task Force_PendingPredecessor_DeliversPastQueueOrder()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, firstId) = await fixture.AddAsync(configured: true);
        var secondId = await AddEventAsync(fixture, taskId);
        await fixture.DispatchAsync(secondId);
        var waiting = await fixture.EventAsync(secondId);
        Assert.Equal("Wartend", waiting.Status);
        Assert.Contains("früheres Ereignis", waiting.Reason);

        await ForceAsync(fixture, secondId);

        var item = await fixture.EventAsync(secondId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Single(fixture.Prompts);
        // Der Vorgänger bleibt unberührt und wird nicht mitgeliefert.
        Assert.Equal("Aufgenommen", (await fixture.EventAsync(firstId)).Status);
    }

    /// <summary>Die Anwenderpause ist überstimmbar: das Ereignis läuft in die lebende Sitzung,
    /// während <c>PausedUntilUtc</c> unverändert für alle anderen Ereignisse weiter sperrt.</summary>
    [Fact]
    public async Task Force_UserPausedTask_DeliversThroughLiveSession_PauseKept()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, firstId) = await fixture.AddAsync(configured: true);
        await fixture.DispatchAsync(firstId);
        Assert.Equal("Zugestellt", (await fixture.EventAsync(firstId)).Status);
        fixture.SetPrompt(taskId, fixture.Prompt);
        await fixture.SetEventStatusAsync(firstId, ScmIncomingEventStatus.Verarbeitet);
        var secondId = await AddEventAsync(fixture, taskId);
        // SQLite speichert DateTimeOffset mit Millisekunden-Genauigkeit — der Vergleichswert
        // wird daher auf denselben Rundungsstand gebracht.
        var pausedUntil = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds());
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            await db.WorkItems.Where(x => x.Id == taskId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.PausedUntilUtc, (DateTimeOffset?)pausedUntil),
                    cancellationToken: TestContext.Current.CancellationToken);
        }
        await fixture.DispatchAsync(secondId);
        var waiting = await fixture.EventAsync(secondId);
        Assert.Equal("Wartend", waiting.Status);
        Assert.Contains("pausiert", waiting.Reason);

        IScmPromptSessionAdapter? handedSession = null;
        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(secondId, (_, session, _) =>
            {
                handedSession = session;
                return Task.FromResult<string?>(session?.PluginPrefix);
            }, TestContext.Current.CancellationToken);
        }

        Assert.NotNull(handedSession);
        var item = await fixture.EventAsync(secondId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Equal(2, fixture.Prompts.Count);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            Assert.Equal(pausedUntil,
                (await db.WorkItems.FindAsync(new object?[] { taskId }, TestContext.Current.CancellationToken))!.PausedUntilUtc);
        }
    }

    /// <summary>Die Anwenderpause wird auch ohne lebende Sitzung überstimmt: Der erzwungene
    /// Start läuft am pausiert geltenden Klonpfad (Restart-Pfad) durch, während
    /// <c>PausedUntilUtc</c> unverändert bleibt und nachfolgende Ereignisse weiter sperrt.</summary>
    [Fact]
    public async Task Force_UserPausedTask_DeliversThroughRestartPath_PauseKept()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);
        var pausedUntil = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds());
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            await db.WorkItems.Where(x => x.Id == taskId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.PausedUntilUtc, (DateTimeOffset?)pausedUntil),
                    cancellationToken: TestContext.Current.CancellationToken);
        }
        await fixture.DispatchAsync(eventId);
        var waiting = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", waiting.Status);
        Assert.Contains("pausiert", waiting.Reason);
        Assert.Empty(fixture.Sessions);

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Single(fixture.Sessions);
        Assert.Single(fixture.Prompts);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            Assert.Equal(pausedUntil,
                (await db.WorkItems.FindAsync(new object?[] { taskId }, TestContext.Current.CancellationToken))!.PausedUntilUtc);
        }
    }

    /// <summary>Ein <c>Verzögert</c>-Ereignis wird samt Direktivenfrist überstimmt; die daraus
    /// abgeleitete Aufgabenpause wird wie beim Abbruch zurückgestuft (ohne Folgeziel: aufgehoben).</summary>
    [Fact]
    public async Task Force_DeferredEvent_DowngradesDirectivePauseAndDelivers()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true,
            body: "$Softwareschmiede #verzögert 2h bitte übernehmen");
        var deferred = await fixture.EventAsync(eventId);
        Assert.Equal("Verzögert", deferred.Status);
        Assert.NotNull(deferred.NextAttemptUtc);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            Assert.NotNull((await db.WorkItems.FindAsync(new object?[] { taskId }, TestContext.Current.CancellationToken))!.PausedUntilUtc);
        }

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Single(fixture.Prompts);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            Assert.Null((await db.WorkItems.FindAsync(new object?[] { taskId }, TestContext.Current.CancellationToken))!.PausedUntilUtc);
        }
    }

    /// <summary>Die Startplatz-Reservierung der Ausführungsbegrenzung ist ein Zulassungsgate:
    /// Der erzwungene Start läuft ohne Reservierung trotz belegtem globalem Limit.</summary>
    [Fact]
    public async Task Force_GlobalLimitReached_StartsWithoutReservation()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await fixture.SetSettingAsync(ScmEventExecutionLimitService.GlobalLimitKey, "1");
        var (_, firstId) = await fixture.AddAsync(configured: true);
        var (_, secondId) = await fixture.AddAsync(configured: true);
        await fixture.DispatchAsync(firstId);
        Assert.Equal("Zugestellt", (await fixture.EventAsync(firstId)).Status);
        await fixture.DispatchAsync(secondId);
        var waiting = await fixture.EventAsync(secondId);
        Assert.Equal("Wartend", waiting.Status);
        Assert.Contains("Limit", waiting.Reason);
        Assert.Single(fixture.Sessions);

        await ForceAsync(fixture, secondId, (_, _, _) => Task.FromResult<string?>(ScmDispatchFixture.AiPrefix));

        Assert.Equal("Zugestellt", (await fixture.EventAsync(secondId)).Status);
        Assert.Equal(2, fixture.Sessions.Count);
        Assert.Equal(2, fixture.Prompts.Count);
    }

    /// <summary>Ein unbeantworteter Trust-Prompt ist eine Bereitschaftsprüfung, kein
    /// Zulassungsgate: Der erzwungene Start läuft, die Zustellung wartet ehrlich — und das
    /// einmalig verbrauchte Flag erzwingt danach nichts mehr.</summary>
    [Fact]
    public async Task Force_TrustPrompt_StillWaits_FlagConsumedOnce()
    {
        await using var fixture = new ScmDispatchFixture { Prompt = "Do you trust the contents of this directory?" };
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Contains("Vertrauenswürdigkeit", item.Reason);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Null(item.DeliveryAttemptId);
        Assert.Empty(fixture.Prompts);
        Assert.Single(fixture.Sessions);
        // Kein versteckter zweiter Freifahrtschein: der reguläre Anlauf hält denselben Grund.
        await fixture.DispatchAsync(eventId);
        item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Empty(fixture.Prompts);
    }

    /// <summary>Die Eingangs-Revalidierung bleibt wirksam: Eine gespeicherte Beobachtung mit
    /// Konto-Reaktion wird auch erzwungen nicht zugestellt.</summary>
    [Fact]
    public async Task Force_AlreadyReactedObservation_StillBlocked()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        Guid eventId;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var project = new Project { Id = Guid.NewGuid(), Name = "SCM" };
            var repository = new GitRepository { Id = Guid.NewGuid(), ProjectId = project.Id, RepositoryUrl = "https://github.com/owner/repo", PluginType = fixture.Repository.ProviderPrefix, RepositoryName = "repo" };
            var task = new WorkItem { Id = Guid.NewGuid(), Title = "SCM task", ProjectId = project.Id, GitRepositoryId = repository.Id, Status = WorkItemStatus.Started, AiPluginPrefix = ScmDispatchFixture.AiPrefix };
            var time = DateTimeOffset.UtcNow;
            var observation = new ScmEventObservation(new(fixture.Repository, ScmReferenceKind.Issue, 7), ScmContentKind.IssueComment,
                Guid.NewGuid().ToString(), "42", time, time, null, "U_1", "owner", null, null,
                "$Softwareschmiede test", "https://github.com/owner/repo/issues/7", time, ["EYES"]);
            var incomingEvent = new ScmIncomingEvent
            {
                WorkItemId = task.Id,
                EventKey = observation.EventKey,
                ObservationJson = JsonSerializer.Serialize(observation, ScmEventStore.JsonOptions),
                ReceivedUtc = time.ToUnixTimeMilliseconds()
            };
            db.AddRange(project, repository, task, incomingEvent);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            eventId = incomingEvent.Id;
        }

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Contains("bereits mit dem Ereignis-Konto reagiert", item.Reason);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Null(item.DeliveryAttemptId);
        Assert.Empty(fixture.Sessions);
        Assert.Empty(fixture.Prompts);
    }

    /// <summary>Die Schreibberechtigungsprüfung bleibt wirksam: ein Token ohne Schreibzugriff
    /// hält das erzwungene Ereignis am umsetzbaren Einstellungspfad fest.</summary>
    [Fact]
    public async Task Force_CanWriteDenied_StillBlocked()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        fixture.Git.As<IScmEventSource>().Setup(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(fixture.Repository with { CanWrite = false });

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Contains("Schreibberechtigung", item.Reason);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Empty(fixture.Sessions);
        Assert.Empty(fixture.Prompts);
    }

    /// <summary>Die Fremd-CLI-Klärung bleibt wirksam: Eine lebende Sitzung mit abweichendem
    /// Plugin wird auch erzwungen nicht still übernommen.</summary>
    [Fact]
    public async Task Force_OtherCliRunning_StillClarifies()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, firstId) = await fixture.AddAsync(configured: true);
        await fixture.DispatchAsync(firstId);
        Assert.Equal("Zugestellt", (await fixture.EventAsync(firstId)).Status);
        fixture.SetPrompt(taskId, fixture.Prompt);
        await fixture.SetEventStatusAsync(firstId, ScmIncomingEventStatus.Verarbeitet);
        var secondId = await AddEventAsync(fixture, taskId);

        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(secondId, (_, _, _)
                => Task.FromResult<string?>("Softwareschmiede.Devin"), TestContext.Current.CancellationToken);
        }

        var item = await fixture.EventAsync(secondId);
        Assert.Equal("Wartend", item.Status);
        Assert.Contains("andere CLI", item.Reason);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Single(fixture.Prompts);
    }

    /// <summary>Strukturell unzustellbare Aufgaben bleiben es auch beim Erzwingen: der
    /// Auswahl-Callback läuft gar nicht erst, das Ereignis wird terminal geklärt.</summary>
    [Fact]
    public async Task Force_CompletedTask_MarkedUndeliverable_WithoutSelection()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(WorkItemStatus.Completed, configured: true);

        var selectCalled = false;
        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(eventId, (_, _, _) =>
            {
                selectCalled = true;
                return Task.FromResult<string?>(ScmDispatchFixture.AiPrefix);
            }, TestContext.Current.CancellationToken);
        }

        Assert.False(selectCalled);
        var item = await fixture.EventAsync(eventId);
        Assert.Equal("VerarbeitungUngeklärt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Empty(fixture.Sessions);
    }

    /// <summary>Eine gelöschte Aufgabe markiert das Ereignis ebenso terminal — kein Auswahldialog.</summary>
    [Fact]
    public async Task Force_RemovedTask_MarkedUndeliverable_WithoutSelection()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);
        using (var scope = fixture.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>().WorkItems
                .Where(x => x.Id == taskId).ExecuteDeleteAsync(cancellationToken: TestContext.Current.CancellationToken);
        }

        var selectCalled = false;
        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(eventId, (_, _, _) =>
            {
                selectCalled = true;
                return Task.FromResult<string?>(ScmDispatchFixture.AiPrefix);
            }, TestContext.Current.CancellationToken);
        }

        Assert.False(selectCalled);
        var item = await fixture.EventAsync(eventId);
        Assert.Equal("VerarbeitungUngeklärt", item.Status);
        Assert.Contains("entfernt", item.Reason);
        Assert.Null(item.ForceRequestedUtc);
    }

    /// <summary>Auch der terminale Unzustellbar-Pfad konsumiert die Verzögerungsdirektive:
    /// Wird die Aufgabe nach der Verzögerung unzustellbar (Repository-Zuordnung entfernt),
    /// stuft das Erzwingen die davon gesetzte Aufgabenpause wie beim Abbruch zurück.</summary>
    [Fact]
    public async Task Force_DeferredEvent_UndeliverableTask_DowngradesDirectivePause()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true,
            body: "$Softwareschmiede #verzögert 2h bitte übernehmen");
        Assert.Equal("Verzögert", (await fixture.EventAsync(eventId)).Status);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            Assert.NotNull((await db.WorkItems.FindAsync(new object?[] { taskId }, TestContext.Current.CancellationToken))!.PausedUntilUtc);
            await db.WorkItems.Where(x => x.Id == taskId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.GitRepositoryId, (Guid?)null),
                    cancellationToken: TestContext.Current.CancellationToken);
        }

        var selectCalled = false;
        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(eventId, (_, _, _) =>
            {
                selectCalled = true;
                return Task.FromResult<string?>(ScmDispatchFixture.AiPrefix);
            }, TestContext.Current.CancellationToken);
        }

        Assert.False(selectCalled);
        var item = await fixture.EventAsync(eventId);
        Assert.Equal("VerarbeitungUngeklärt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Empty(fixture.Sessions);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            Assert.Null((await db.WorkItems.FindAsync(new object?[] { taskId }, TestContext.Current.CancellationToken))!.PausedUntilUtc);
        }
    }

    /// <summary>Ein begonnener Versuch gehört dem regulären Abgleich: „Jetzt verarbeiten"
    /// setzt weder Flag noch Auswahl an, der Dispatch läuft ohne Force-Semantik.</summary>
    [Fact]
    public async Task Force_EventWithStartedAttempt_UsesRegularReconcile()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        await fixture.DispatchAsync(eventId);
        Assert.Equal("Zugestellt", (await fixture.EventAsync(eventId)).Status);

        var selectCalled = false;
        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(eventId, (_, _, _) =>
            {
                selectCalled = true;
                return Task.FromResult<string?>(ScmDispatchFixture.AiPrefix);
            }, TestContext.Current.CancellationToken);
        }

        Assert.False(selectCalled);
        var item = await fixture.EventAsync(eventId);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Single(fixture.Prompts);
    }

    /// <summary>Verlässt die Auswahl ohne Plugin (Dialog-Abbruch auf Callback-Ebene), bleibt
    /// der Datensatz unverändert — kein Flag, keine Statusberührung.</summary>
    [Fact]
    public async Task Force_SelectionAborted_LeavesEventUntouched()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        await HardStopAsync(fixture, eventId, "Startfehler: kontrolliert.");

        using (var scope = fixture.Services.CreateScope())
        {
            var orchestrator = scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>();
            await orchestrator.ForceFromQueueAsync(eventId, (_, _, _)
                => Task.FromResult<string?>(null), TestContext.Current.CancellationToken);
        }

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Equal(long.MaxValue, item.NextAttemptUtc);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Empty(fixture.Sessions);
    }

    /// <summary>Die manuelle Einzelaktion ist unabhängig vom Überwachungsschalter: auch bei
    /// deaktivierter SCM-Ereignisüberwachung läuft das Erzwingen durch.</summary>
    [Fact]
    public async Task Force_MonitoringDisabled_StillDelivers()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        await fixture.SetSettingAsync(AppSettingService.ScmMonitoringEnabledKey, "false");
        await HardStopAsync(fixture, eventId, "Startfehler: kontrolliert.");

        await ForceAsync(fixture, eventId);

        Assert.Equal("Zugestellt", (await fixture.EventAsync(eventId)).Status);
        Assert.Single(fixture.Prompts);
    }

    /// <summary>Die Stabilisierungsfrist ist ein Zulassungsgate: Obwohl die lebende Sitzung zum
    /// Erzwingzeitpunkt kürzer als <see cref="ScmEventOrchestrator.DeliveryStabilityPeriod"/>
    /// eingabebereit ist, wird ohne Verschiebung über <c>NextAttemptUtc</c> zugestellt.</summary>
    [Fact]
    public async Task Force_BypassesStabilityPeriod()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, firstId) = await fixture.AddAsync(configured: true);
        await fixture.DispatchAsync(firstId);
        Assert.Equal("Zugestellt", (await fixture.EventAsync(firstId)).Status);
        // Die lebende Sitzung wird soeben wieder eingabebereit — die Frist läuft noch.
        fixture.SetPrompt(taskId, fixture.Prompt);
        var secondId = await AddEventAsync(fixture, taskId);

        DateTimeOffset? readySince = null;
        await ForceAsync(fixture, secondId, (_, session, _) =>
        {
            readySince = session?.ReadySinceUtc;
            return Task.FromResult<string?>(session?.PluginPrefix ?? ScmDispatchFixture.AiPrefix);
        });

        var item = await fixture.EventAsync(secondId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.NextAttemptUtc);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Equal(2, fixture.Prompts.Count);
        // Nachweis, dass die Frist zum Erzwingzeitpunkt tatsächlich noch lief — der reguläre
        // Anlauf desselben Zustands würde in die Stabilisierungsphase zurückgestellt.
        Assert.NotNull(readySince);
        Assert.True(fixture.Time.GetUtcNow() - readySince.Value < ScmEventOrchestrator.DeliveryStabilityPeriod);
    }

    /// <summary>Eine beschäftigte CLI ist eine Bereitschaftsprüfung, kein Zulassungsgate:
    /// Das erzwungene Ereignis wartet ehrlich auf Eingabebereitschaft; erst nach Ende des
    /// Turns liefert der reguläre Weg — ohne zweite Freischaltung.</summary>
    [Fact]
    public async Task Force_BusySession_StillWaits_ThenDeliversRegularly()
    {
        var activityRecorder = new FakeWorkItemActivityRecorder();
        await using var fixture = new ScmDispatchFixture(activityRecorder: activityRecorder);
        await fixture.InitializeAsync();
        var (taskId, firstId) = await fixture.AddAsync(configured: true);
        await fixture.DispatchAsync(firstId);
        Assert.Equal("Zugestellt", (await fixture.EventAsync(firstId)).Status);
        Assert.Equal(1, activityRecorder.Count);
        fixture.SetPrompt(taskId, "SCM_BUSY_V1");
        var secondId = await AddEventAsync(fixture, taskId);

        await ForceAsync(fixture, secondId);

        var item = await fixture.EventAsync(secondId);
        Assert.Equal("Wartend", item.Status);
        Assert.Contains("beschäftigt", item.Reason);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Null(item.DeliveryAttemptId);
        Assert.Single(fixture.Prompts);
        Assert.Equal(1, activityRecorder.Count);

        fixture.SetPrompt(taskId, fixture.Prompt);
        await fixture.SetEventStatusAsync(firstId, ScmIncomingEventStatus.Verarbeitet);
        await fixture.DispatchAsync(secondId);

        item = await fixture.EventAsync(secondId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Equal(2, fixture.Prompts.Count);
        Assert.Equal(2, activityRecorder.Count);
    }

    /// <summary>Die Dateitool-Kanalprobe ist eine physikalische Vorbedingung: Solange ihr
    /// Nachweis aussteht, wartet auch die erzwungene Zustellung ehrlich; der abgeschlossene
    /// Probe-Nachweis lässt den regulären Wiederanlauf zustellen.</summary>
    [Fact]
    public async Task Force_ExchangeProbePending_StillWaits_ThenDeliversRegularly()
    {
        var prompts = new List<string>();
        var fixture = default(ScmDispatchFixture);
        fixture = new ScmDispatchFixture(ai: ScmAiProfile.Devin(onWritePrompt: async prompt =>
        {
            if (prompt.Contains("challengePath", StringComparison.Ordinal)) await ScmDispatchFixture.CompleteProbeAsync(prompt);
            else prompts.Add(prompt);
            fixture!.Sessions.Values.Single().Raise(x => x.BufferChanged += null, EventArgs.Empty);
        }));
        try
        {
            await fixture.InitializeAsync();
            var (_, eventId) = await fixture.AddAsync(configured: true);

            await ForceAsync(fixture, eventId, (_, _, _)
                => Task.FromResult<string?>(fixture.AiProfile.Prefix));

            var item = await fixture.EventAsync(eventId);
            Assert.Equal("Wartend", item.Status);
            Assert.Contains("Antwortkanal", item.Reason);
            Assert.Contains("Dateitool-Zugriff", item.Reason);
            Assert.Null(item.ForceRequestedUtc);
            Assert.Null(item.DeliveryAttemptId);
            Assert.Empty(prompts);

            await fixture.DispatchAsync(eventId);

            item = await fixture.EventAsync(eventId);
            Assert.Equal("Zugestellt", item.Status);
            Assert.Single(prompts);
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    /// <summary>Die Aufbereitungs-Schalter bleiben physikalische Vorbedingungen: Weder ein
    /// global deaktivierter noch ein repositoryseitig abgeschalteter Aufbereitungsauftrag
    /// wird durch das Erzwingen ausgeführt.</summary>
    [Theory]
    [InlineData(false, true, "Die Issue-Aufbereitung ist in den Einstellungen deaktiviert.")]
    [InlineData(true, false, "Die Issue-Aufbereitung ist für dieses Repository deaktiviert.")]
    public async Task Force_PreparationEvent_DisabledSwitches_StillWait(bool globalEnabled, bool repositoryEnabled, string reason)
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await fixture.SetSettingAsync(AppSettingService.ScmIssuePreparationEnabledKey, globalEnabled ? "true" : "false");
        var (_, eventId) = await fixture.AddPreparationAsync(ScmDispatchFixture.AiPrefix, repositoryEnabled);

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Equal(reason, item.Reason);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Null(item.DeliveryAttemptId);
        Assert.Empty(fixture.Sessions);
        Assert.Empty(fixture.Prompts);
    }

    /// <summary>Die Anwenderpause wird auch auf dem Erststart-Pfad überstimmt: Ohne Klonpfad
    /// läuft das Erzwingen über <c>StartProcessAndCliAsync</c> (inkl. Klon) an der Pause vorbei;
    /// <c>PausedUntilUtc</c> bleibt für alle anderen Ereignisse unverändert wirksam.</summary>
    [Fact]
    public async Task Force_UserPausedTask_DeliversThroughFreshStartPath_PauseKept()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true, cloned: false);
        var pausedUntil = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds());
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            await db.WorkItems.Where(x => x.Id == taskId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.PausedUntilUtc, (DateTimeOffset?)pausedUntil),
                    cancellationToken: TestContext.Current.CancellationToken);
        }
        await fixture.DispatchAsync(eventId);
        var waiting = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", waiting.Status);
        Assert.Contains("pausiert", waiting.Reason);
        Assert.Empty(fixture.Sessions);

        await ForceAsync(fixture, eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Null(item.ForceRequestedUtc);
        Assert.Single(fixture.Sessions);
        Assert.Single(fixture.Prompts);
        // Der Erststart hat das Repository tatsächlich geklont — es war kein Restart am Klonpfad.
        fixture.Git.Verify(x => x.CloneRepositoryAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            Assert.Equal(pausedUntil,
                (await db.WorkItems.FindAsync(new object?[] { taskId }, TestContext.Current.CancellationToken))!.PausedUntilUtc);
        }
    }

    /// <summary>Ein hart gestoppter Wartedatensatz: <see cref="ScmIncomingEventStatus.Wartend"/>
    /// plus <see cref="ScmIncomingEvent.NextAttemptUtc"/> = <see cref="long.MaxValue"/>.</summary>
    private static async Task HardStopAsync(ScmDispatchFixture fixture, Guid eventId, string reason)
    {
        using var scope = fixture.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>().ScmIncomingEvents
            .Where(x => x.Id == eventId)
            .ExecuteUpdateAsync(x => x
                .SetProperty(e => e.Status, ScmIncomingEventStatus.Wartend)
                .SetProperty(e => e.Reason, reason)
                .SetProperty(e => e.NextAttemptUtc, (long?)long.MaxValue),
                cancellationToken: TestContext.Current.CancellationToken);
    }

    /// <summary>Fügt ein zweites Ereignis derselben Aufgabe hinzu (höhere <c>Sequence</c>).</summary>
    private static async Task<Guid> AddEventAsync(ScmDispatchFixture fixture, Guid taskId)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var first = await db.ScmIncomingEvents.AsNoTracking()
            .SingleAsync(x => x.WorkItemId == taskId, TestContext.Current.CancellationToken);
        var observation = ScmEventStore.Observation(first) with { RemoteNodeId = "node-" + Guid.NewGuid().ToString("N") };
        var time = DateTimeOffset.UtcNow;
        await scope.ServiceProvider.GetRequiredService<ScmEventStore>().AcceptBatchAsync(taskId, "second-source",
            new(new(observation.Reference, observation.ContentKind, null, time), [observation]),
            ct: TestContext.Current.CancellationToken);
        return await db.ScmIncomingEvents.Where(x => x.WorkItemId == taskId && x.Id != first.Id)
            .Select(x => x.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Ruft den Force-Einstieg mit dem Standard-Plugin-Callback auf.</summary>
    private static async Task ForceAsync(ScmDispatchFixture fixture, Guid eventId,
        Func<WorkItem, IScmPromptSessionAdapter?, CancellationToken, Task<string?>>? select = null)
    {
        using var scope = fixture.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().ForceFromQueueAsync(eventId,
            select ?? ((_, session, _) => Task.FromResult<string?>(session?.PluginPrefix ?? ScmDispatchFixture.AiPrefix)),
            TestContext.Current.CancellationToken);
    }
}
