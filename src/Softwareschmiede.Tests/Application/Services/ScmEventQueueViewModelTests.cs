using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>User-visible loading failures, source recovery and truthful queue commands.</summary>
public sealed class ScmEventQueueViewModelTests
{
    /// <summary>Fehler beim initialen Laden und beim Filterwechsel werden nie als erfolgreiches Leer-/Neu-Filter-Ergebnis ausgegeben.</summary>
    [Fact]
    public async Task LoadingFailure_ExplainsInitialFailureAndClearsOldFilterRows_ThenRecovers()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await fixture.AddAsync();
        var scopes = new FailingScopes(fixture.Services.GetRequiredService<IServiceScopeFactory>()) { Fail = true };
        using var view = View(scopes, fixture);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Contains("erneut laden", view.LoadError);
        Assert.False(view.IsEmpty);
        Assert.False(view.IsLoading);
        scopes.Fail = false;
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Null(view.LoadError);
        Assert.Single(view.Events);
        scopes.Fail = true;
        view.SelectedFilter = "Verarbeitet";
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Empty(view.Events);
        Assert.False(view.IsEmpty);
        Assert.NotNull(view.LoadError);
        scopes.Fail = false;
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Null(view.LoadError);
        Assert.True(view.IsEmpty);
        Assert.Empty(view.Events);
    }

    /// <summary>Die CLI-Auswahl ist nur aktiviert, solange eine echte Auswahl oder Übergabe noch stattfinden kann.</summary>
    [Theory]
    [InlineData("Wartend", false, true)]
    [InlineData("Zugestellt", true, false)]
    [InlineData("InBearbeitung", true, false)]
    [InlineData("ZustellungUngewiss", true, false)]
    [InlineData("VerarbeitungUngeklärt", true, false)]
    public async Task OpenCommand_MatchesUndeliveredSelectionSemantics(string status, bool attempt, bool enabled)
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        view.SelectedEvent = new(Guid.NewGuid(), Guid.NewGuid(), "task", "owner/repo", "Issue #1", "Kommentar", "now", status,
            status, "body", "origin", null, null, attempt ? Guid.NewGuid() : null, false, false, false);
        Assert.Equal(enabled, view.OpenEventCommand.CanExecute(null));
        Assert.True(view.NavigateToTaskCommand.CanExecute(null));
        Assert.Equal(attempt, view.CheckStatusCommand.CanExecute(null));
    }

    /// <summary>Final states disable every mutating command; all other states stay cancellable.</summary>
    [Theory]
    [InlineData("Aufgenommen", true)]
    [InlineData("Wartend", true)]
    [InlineData("Zugestellt", true)]
    [InlineData("VerarbeitungUngeklärt", true)]
    [InlineData("Verarbeitet", false)]
    [InlineData("Abgebrochen", false)]
    public async Task CancelCommand_EnabledOnlyForNonFinalEvents(string status, bool enabled)
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        view.SelectedEvent = new(Guid.NewGuid(), Guid.NewGuid(), "task", "owner/repo", "Issue #1", "Kommentar", "now", status,
            status, "body", "origin", null, null, null, false, false, false);
        Assert.Equal(enabled, view.CancelCommand.CanExecute(null));
        Assert.Equal(enabled, view.RetryCommand.CanExecute(null));
        Assert.Equal(enabled, view.OpenEventCommand.CanExecute(null));
    }

    /// <summary>„Erneut prüfen" bleibt an einem „Verarbeitet"-Ereignis nur verfügbar, solange
    /// eine Outbox-Aktion (z. B. Screenshot-Nachweis) unvollendet ist; „Abgebrochen" bleibt
    /// auch mit offener Aktion gesperrt, alle anderen Endzustände ohnehin.</summary>
    [Theory]
    [InlineData("Verarbeitet", true, true)]
    [InlineData("Verarbeitet", false, false)]
    [InlineData("Abgebrochen", true, false)]
    [InlineData("Abgebrochen", false, false)]
    [InlineData("Wartend", false, true)]
    [InlineData("VerarbeitungUngeklärt", true, true)]
    public async Task RetryCommand_ProcessedEvent_RequiresOpenOutboxAction(string status, bool openActions, bool enabled)
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        view.SelectedEvent = new(Guid.NewGuid(), Guid.NewGuid(), "task", "owner/repo", "Issue #1", "Kommentar", "now", status,
            status, "body", "origin", null, null, null, false, openActions, false);
        Assert.Equal(enabled, view.RetryCommand.CanExecute(null));
    }

    /// <summary>Eine permanent gescheiterte attachments-Aktion an einem „Verarbeitet"-Ereignis
    /// ist aus der Queue bewusst erneut auslösbar: Die Projektion meldet die offene Aktion und
    /// der Klick führt sie tatsächlich erneut aus.</summary>
    [Fact]
    public async Task ProcessedEvent_WithFailedAttachmentsAction_OffersWorkingRetry()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var attempts = 0;
        fixture.Git.As<IScmEventResponder>().Setup(x => x.ExecuteResponseAsync(
            It.Is<ScmResponseRequest>(r => r.Attachments != null && r.Attachments.Count > 0), It.IsAny<CancellationToken>()))
            .Returns((ScmResponseRequest request, CancellationToken _) =>
            {
                if (++attempts == 1) throw new ScmProviderException(ScmProviderFailureKind.Permanent, "Upload wird nicht unterstützt.");
                fixture.Responses.Add(request);
                return Task.FromResult(new ScmResponseResult("remote", null, false));
            });
        var (_, eventId) = await fixture.AddAsync(configured: true);
        await fixture.DispatchAsync(eventId);
        var delivered = await fixture.EventAsync(eventId);
        var runId = Guid.Parse(delivered.CliRunId!);
        var directory = delivered.ExchangePath!;
        await File.WriteAllBytesAsync(Path.Combine(directory, "screenshots", "nachweis.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, "accepted.json"), JsonSerializer.Serialize(new ScmExchangeAccepted(1, eventId, delivered.DeliveryAttemptId!.Value, runId)), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, "complete.json"), JsonSerializer.Serialize(new ScmExchangeComplete(1, eventId, delivered.DeliveryAttemptId!.Value, runId,
                [], false, Report: "fertig.")), TestContext.Current.CancellationToken);
        await fixture.DispatchAsync(eventId);
        await fixture.DispatchAsync(eventId);

        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        view.SelectedFilter = "Verarbeitet";
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        var item = Assert.Single(view.Events);
        Assert.True(item.HasOpenActions);
        Assert.Equal(1, attempts);
        view.SelectedEvent = item;
        Assert.True(view.RetryCommand.CanExecute(null));

        await view.RetryCommand.ExecuteAsync();

        Assert.Equal(2, attempts);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        Assert.Equal("Succeeded", (await db.ScmOutgoingActions.SingleAsync(x => x.Purpose == "attachments", cancellationToken: TestContext.Current.CancellationToken)).Status);
    }

    /// <summary>Eine gesperrte Outbox-Aktion benennt in den Integrationshinweisen das betroffene
    /// Ereignis und den heilsamen Weg über das ereignisbezogene „Erneut prüfen" — nicht die
    /// wirkungslose Quellen-Schaltfläche.</summary>
    [Fact]
    public async Task FailedOutgoingAction_DiagnosticNameEventAndEventRetry()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ScmOutgoingActions.Add(new ScmOutgoingAction
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                Purpose = "attachments",
                Status = "Failed",
                Error = "Upload fehlgeschlagen.",
                ErrorCode = "Permanent",
                NextAttemptUtc = long.MaxValue,
                RequestJson = "{}"
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Screenshot-Nachweis", view.Diagnostics);
        Assert.Contains("owner/repo Issue #7", view.Diagnostics);
        Assert.Contains("Erneut prüfen", view.Diagnostics);
    }

    /// <summary>Der Hard-Stop-Hinweis passt zum Ereignisstatus: An „Verarbeitet" sagt er den
    /// Filterweg („Verarbeitet" oder „Alle" → „Erneut prüfen"), an „Abgebrochen" verweist er
    /// nicht auf eine deaktivierte Schaltfläche, an offenen Stati bleibt die direkte Anweisung.</summary>
    [Theory]
    [InlineData("Verarbeitet", "Filter „Verarbeitet“", "Erneut prüfen")]
    [InlineData("Abgebrochen", "keine Wiederholung verfügbar", null)]
    [InlineData("Wartend", "beim Ereignis „Erneut prüfen“ wählen", "Erneut prüfen")]
    public async Task FailedOutgoingAction_DiagnosticMatchesEventStatus(string status, string hint, string? retry)
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            (await db.ScmIncomingEvents.SingleAsync(x => x.Id == eventId, cancellationToken: TestContext.Current.CancellationToken)).Status = status;
            db.ScmOutgoingActions.Add(new ScmOutgoingAction
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                Purpose = "attachments",
                Status = "Failed",
                Error = "Upload fehlgeschlagen.",
                ErrorCode = "Permanent",
                NextAttemptUtc = long.MaxValue,
                RequestJson = "{}"
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Contains(hint, view.Diagnostics);
        if (retry is null) Assert.DoesNotContain("Erneut prüfen", view.Diagnostics);
        else Assert.Contains(retry, view.Diagnostics);
    }

    /// <summary>Eine ungewisse Folgeaktion am Wiederholungsende darf nicht als einfach
    /// retrybar verkauft werden: Sie wird nur noch remote abgeglichen; die Diagnose weist
    /// deshalb auf die manuelle GitHub-Prüfung statt auf einen automatischen Neuversand.</summary>
    [Fact]
    public async Task UncertainOutgoingAction_DiagnosticAdvisesManualGitHubCheck()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            (await db.ScmIncomingEvents.SingleAsync(x => x.Id == eventId, cancellationToken: TestContext.Current.CancellationToken)).Status = "Verarbeitet";
            db.ScmOutgoingActions.Add(new ScmOutgoingAction
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                Purpose = "attachments",
                Status = "Uncertain",
                Error = "Ausgang ungewiss; Remoteergebnis noch nicht wiedergefunden.",
                ErrorCode = "Permanent",
                NextAttemptUtc = long.MaxValue,
                RequestJson = "{}"
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Ausgang ungewiss", view.Diagnostics);
        Assert.Contains("GitHub", view.Diagnostics);
        Assert.Contains("kein automatischer Neuversand", view.Diagnostics);
        Assert.DoesNotContain("Erneut prüfen", view.Diagnostics);
    }

    /// <summary>A cancelled event keeps its attempt identity but disables check, retry, open and cancel.</summary>
    [Fact]
    public async Task CancelledEvent_DisablesAllMutatingCommands()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        view.SelectedEvent = new(Guid.NewGuid(), Guid.NewGuid(), "task", "owner/repo", "Issue #1", "Kommentar", "now", "Abgebrochen",
            "Abgebrochen", "body", "origin", "Vom Anwender abgebrochen.", Guid.NewGuid().ToString("D"), Guid.NewGuid(), false, false, false);
        Assert.False(view.CancelCommand.CanExecute(null));
        Assert.False(view.CheckStatusCommand.CanExecute(null));
        Assert.False(view.RetryCommand.CanExecute(null));
        Assert.False(view.OpenEventCommand.CanExecute(null));
        Assert.False(view.ResendCommand.CanExecute(null));
        Assert.False(view.ForceCommand.CanExecute(null));
    }

    /// <summary>The dedicated filter and "Alle" keep cancelled entries visible; "Wartend" hides them.</summary>
    [Fact]
    public async Task CancelledEvent_ListsAndCancelledAndAll_NotWaiting()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync();
        using (var scope = fixture.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().CancelAsync(eventId, TestContext.Current.CancellationToken);
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        view.SelectedFilter = "Wartend";
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Empty(view.Events);
        view.SelectedFilter = "Abgebrochen";
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        var item = Assert.Single(view.Events);
        Assert.Equal("Abgebrochen", item.Status);
        view.SelectedFilter = "Alle";
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Single(view.Events);
    }

    /// <summary>Eine angehaltene Quelle ist auch ohne Ereignis sichtbar; das Korrigieren der Quelle räumt den Hinweis ab.</summary>
    [Fact]
    public async Task SourceAuthenticationFailure_IsVisibleWithoutEvents_AndClearsAfterRecovery()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ScmObservationCheckpoints.Add(new ScmObservationCheckpoint
            {
                SourceKey = "owner/repo",
                ErrorCode = "Authentication",
                Diagnostic = "GitHub-Anmeldung ungültig. Bitte erneut anmelden und anschließend Quellen erneut prüfen.",
                NextAttemptUtc = long.MaxValue
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Empty(view.Events);
        Assert.Contains("neue Anfragen können fehlen", view.MonitoringNotice);
        Assert.Contains("erneut anmelden", view.MonitoringNotice);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var source = (await db.ScmObservationCheckpoints.FindAsync(new object?[] { "owner/repo" }, TestContext.Current.CancellationToken))!;
            source.Diagnostic = null; source.ErrorCode = null; source.NextAttemptUtc = null;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Null(view.MonitoringNotice);
    }

    /// <summary>Unzugeordnete Referenzen sind der erwartete repo-weite Zustand: kein Unterbrechungsbanner und kein Diagnoseeintrag, während echte Beobachtungsfehler anderer Quellen weiterhin alarmieren.</summary>
    [Fact]
    public async Task UnassignedSources_NeitherBannerNorDiagnostics_RealErrorsStillAlert()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ScmObservationCheckpoints.Add(new ScmObservationCheckpoint
            {
                SourceKey = "github/github.com/owner%2Frepo/Issue/1/Description",
                Diagnostic = ScmEventStore.UnassignedDiagnostic
            });
            db.ScmObservationCheckpoints.Add(new ScmObservationCheckpoint
            {
                SourceKey = "github/github.com/owner%2Frepo/PullRequest/2/ReviewComment",
                Diagnostic = ScmEventStore.UnassignedDiagnostic
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Null(view.MonitoringNotice);
        Assert.DoesNotContain(ScmEventStore.UnassignedDiagnostic, view.Diagnostics ?? string.Empty);
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ScmObservationCheckpoints.Add(new ScmObservationCheckpoint
            {
                SourceKey = "repository/github/owner%2Frepo",
                ErrorCode = "Authentication",
                Diagnostic = "GitHub-Anmeldung ungültig. Bitte erneut anmelden und anschließend Quellen erneut prüfen.",
                NextAttemptUtc = long.MaxValue
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Contains("neue Anfragen können fehlen", view.MonitoringNotice);
        Assert.Contains("erneut anmelden", view.MonitoringNotice);
        Assert.DoesNotContain(ScmEventStore.UnassignedDiagnostic, view.Diagnostics ?? string.Empty);
        Assert.Contains("GitHub-Anmeldung ungültig", view.Diagnostics);
    }

    /// <summary>Die Inbox-Verwerfungsdiagnose bleibt unter Integrationshinweise sichtbar, löst aber
    /// keinen Unterbrechungshinweis aus; echte Fehler anderer Quellen alarmieren weiterhin.</summary>
    [Fact]
    public async Task InboxDiscardDiagnostic_VisibleWithoutMonitoringNotice()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ScmObservationCheckpoints.Add(new ScmObservationCheckpoint
            {
                SourceKey = "notifications/softwareschmiede.github/github.com",
                Diagnostic = ScmEventStore.InboxDiscardDiagnosticPrefix + " 1 verarbeitet, 2 verworfen (Repository nicht registriert)."
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Null(view.MonitoringNotice);
        Assert.Contains("verworfen", view.Diagnostics);
        Assert.Contains("notifications/", view.Diagnostics);
    }

    /// <summary>„Quellen erneut prüfen" stößt den eigenständigen Backmerge-Prüfzyklus auch bei
    /// deaktivierter Ereignisüberwachung an; die Ereignisquellen selbst bleiben ungelesen.</summary>
    [Fact]
    public async Task RetrySourcesCommand_MonitoringDisabled_StillRunsBackmergeCycle()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await fixture.AddAsync(configured: true);
        using (var scope = fixture.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetBoolSettingAsync(AppSettingService.ScmMonitoringEnabledKey, false, TestContext.Current.CancellationToken);
            await settings.SetScmBackmergeModeAsync(ScmBackmergeMode.Global, TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);

        await view.RetrySourcesCommand.ExecuteAsync();

        // Der Backmerge-Prüfzyklus lief: Repository-Auflösung und repository-weite Enumeration.
        fixture.Git.As<IScmEventSource>().Verify(x => x.EnumerateReferencesAsync(
            It.IsAny<ScmEventRepository>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()), Times.Once);
        // Die Ereignisüberwachung blieb dagegen abgeschaltet: kein Quellen-Read.
        fixture.Git.As<IScmEventSource>().Verify(x => x.ReadEventsAsync(
            It.IsAny<ScmEventReadRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Contains("deaktiviert", view.Message);
    }

    /// <summary>„Quellen erneut prüfen" löst echte Warte- und Fehlersperren, aber keine terminalen
    /// Backmerge-Bewertungen: Bereits entschiedene oder gemergte Pull Requests dürfen nicht wieder
    /// in die Remote-Bewertung zurückfallen.</summary>
    [Fact]
    public async Task RetrySourcesCommand_TerminalBackmergeDecisions_AreNotReopened()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        const string decidedKey = "backmerge/softwareschmiede.github/github.com/owner%2Frepo/1";
        const string mergedKey = "backmerge/softwareschmiede.github/github.com/owner%2Frepo/2";
        const string waitingKey = "backmerge/softwareschmiede.github/github.com/owner%2Frepo/3";
        const string sourceKey = "repository/softwareschmiede.github/github.com%2Fowner%2Frepo";
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ScmObservationCheckpoints.AddRange(
                new ScmObservationCheckpoint { SourceKey = decidedKey, ErrorCode = "Decided", NextAttemptUtc = long.MaxValue },
                new ScmObservationCheckpoint { SourceKey = mergedKey, ErrorCode = "Merged", NextAttemptUtc = long.MaxValue },
                new ScmObservationCheckpoint { SourceKey = waitingKey, ErrorCode = "WaitingForMergeable", NextAttemptUtc = long.MaxValue },
                new ScmObservationCheckpoint { SourceKey = sourceKey, ErrorCode = "Authentication", NextAttemptUtc = long.MaxValue });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);

        await view.RetrySourcesCommand.ExecuteAsync();

        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var checkpoints = await db.ScmObservationCheckpoints.ToDictionaryAsync(x => x.SourceKey,
                TestContext.Current.CancellationToken);
            Assert.Equal(long.MaxValue, checkpoints[decidedKey].NextAttemptUtc);
            Assert.Equal(long.MaxValue, checkpoints[mergedKey].NextAttemptUtc);
            Assert.Null(checkpoints[waitingKey].NextAttemptUtc);
            Assert.Null(checkpoints[sourceKey].NextAttemptUtc);
        }
    }

    /// <summary>„Quellen erneut prüfen" stößt auch den Aufbereitungs-Entdeckungszyklus an —
    /// unabhängig vom Ereignisüberwachungs-Schalter; der Dienst prüft seinen eigenen Schalter.</summary>
    [Fact]
    public async Task RetrySourcesCommand_StillRunsPreparationCycle()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await fixture.SetSettingAsync(AppSettingService.ScmMonitoringEnabledKey, "false");
        await fixture.SetSettingAsync(AppSettingService.ScmIssuePreparationEnabledKey, "true");
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var project = new Project { Id = Guid.NewGuid(), Name = "Aufbereitung" };
            var repository = new GitRepository
            {
                Id = Guid.NewGuid(),
                Project = project,
                RepositoryUrl = "https://github.com/owner/repo",
                RepositoryName = "repo",
                PluginType = fixture.Repository.ProviderPrefix,
                Active = true,
                IssuePreparationEnabled = true
            };
            db.AddRange(project, repository);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var view = View(fixture.Services.GetRequiredService<IServiceScopeFactory>(), fixture);

        await view.RetrySourcesCommand.ExecuteAsync();

        // Der Aufbereitungs-Entdeckungszyklus lief: Repository-Auflösung und repository-weite Enumeration.
        fixture.Git.As<IScmEventSource>().Verify(x => x.EnumerateReferencesAsync(
            It.IsAny<ScmEventRepository>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()), Times.Once);
        // Die Ereignisüberwachung blieb dagegen abgeschaltet: kein Quellen-Read.
        fixture.Git.As<IScmEventSource>().Verify(x => x.ReadEventsAsync(
            It.IsAny<ScmEventReadRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Contains("deaktiviert", view.Message);
    }

    /// <summary>„Neu senden" gegen einen veralteten Versuchszustand meldet die Ablehnung
    /// sichtbar statt stiller Nullwirkung; der persistierte Zustand bleibt unverändert.</summary>
    [Fact]
    public async Task ResendCommand_WhenAttemptNoLongerMatches_ShowsExplainingMessage()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync();
        var displayedAttemptId = Guid.NewGuid();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var item = await db.ScmIncomingEvents.SingleAsync(x => x.Id == eventId, cancellationToken: TestContext.Current.CancellationToken);
            item.Status = ScmIncomingEventStatus.ZustellungUngewiss;
            item.DeliveryAttemptId = displayedAttemptId;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(d => d.ConfirmDialog(It.IsAny<string>(), It.IsAny<string>())).Returns(true);
        using var view = new ScmEventQueueViewModel(
            fixture.Services.GetRequiredService<IServiceScopeFactory>(),
            fixture.Services.GetRequiredService<ScmEventChangeNotifier>(),
            dialogs.Object,
            NullLogger<ScmEventQueueViewModel>.Instance);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        view.SelectedEvent = Assert.Single(view.Events);
        Assert.True(view.ResendCommand.CanExecute(null));

        // Der Versuchszustand ändert sich zwischen Anzeige-Snapshot und bestätigtem Klick.
        var mutatedAttemptId = (Guid?)Guid.NewGuid();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            await db.ScmIncomingEvents.Where(x => x.Id == eventId)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.DeliveryAttemptId, mutatedAttemptId),
                    cancellationToken: TestContext.Current.CancellationToken);
        }

        await view.ResendCommand.ExecuteAsync();

        Assert.Contains("Versuchszustand hat sich geändert", view.Message);
        var persisted = await fixture.EventAsync(eventId);
        Assert.Equal(ScmIncomingEventStatus.ZustellungUngewiss, persisted.Status);
        Assert.NotEqual(displayedAttemptId, persisted.DeliveryAttemptId);
    }

    /// <summary>„Jetzt verarbeiten" folgt der am Snapshot berechneten Freigabe: nicht final,
    /// kein begonnener Versuch und keine strukturell unzustellbare Aufgabe. Eine anwenderpausierte
    /// Aufgabe bleibt erzwingbar, beendete/archivierte/entfernte nicht.</summary>
    [Theory]
    [InlineData("Aufgenommen", false, true)]
    [InlineData("Verzögert", false, true)]
    [InlineData("Wartend", false, true)]
    [InlineData("ZustellungUngewiss", false, true)]
    [InlineData("VerarbeitungUngeklärt", false, true)]
    [InlineData("Zugestellt", true, false)]
    [InlineData("ZustellungUngewiss", true, false)]
    [InlineData("Verarbeitet", false, false)]
    [InlineData("Abgebrochen", false, false)]
    public void From_ComputesCanForce_ByStatusAndAttempt(string status, bool attempt, bool expected)
    {
        var item = QueueItemFixture.CreateEvent(status, attempt ? Guid.NewGuid() : null);
        var task = new WorkItem { Id = item.WorkItemId, Title = "task", Status = WorkItemStatus.Started, GitRepositoryId = Guid.NewGuid() };
        Assert.Equal(expected, ScmEventQueueItem.From(item, task, false).CanForce);
    }

    /// <summary>Die Aufgabenseite der Freigabe: pausiert bleibt erzwingbar (Pause ist ein
    /// überstimmbares Gate), beendet/archiviert/entfernt nicht; eine Aufgabe ohne
    /// Repository-Zuordnung ist strukturell unzustellbar und bietet die Aktion nicht an.</summary>
    [Theory]
    [InlineData(WorkItemStatus.New, null, true, true)]
    [InlineData(WorkItemStatus.Started, null, true, true)]
    [InlineData(WorkItemStatus.Started, 2, true, true)]
    [InlineData(WorkItemStatus.Started, null, false, false)]
    [InlineData(WorkItemStatus.Completed, null, true, false)]
    [InlineData(WorkItemStatus.Archived, null, true, false)]
    [InlineData(null, null, false, false)]
    public void From_ComputesCanForce_ByTaskState(WorkItemStatus? status, int? pauseHours, bool repository, bool expected)
    {
        var item = QueueItemFixture.CreateEvent("Wartend");
        var task = status is null ? null : new WorkItem
        {
            Id = item.WorkItemId,
            Title = "task",
            Status = status.Value,
            GitRepositoryId = repository ? Guid.NewGuid() : null,
            PausedUntilUtc = pauseHours is { } hours ? DateTimeOffset.UtcNow.AddHours(hours) : null
        };
        Assert.Equal(expected, ScmEventQueueItem.From(item, task, false).CanForce);
    }

    /// <summary>Der Abbruch im Bestätigungsdialog ist wirkungslos: kein Orchestrator-Aufruf,
    /// kein Flag und kein Statuswechsel am persistierten Ereignis.</summary>
    [Fact]
    public async Task ForceCommand_DialogAborted_LeavesEventUntouched()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(d => d.ConfirmDialog(It.IsAny<string>(), It.IsAny<string>())).Returns(false);
        using var view = new ScmEventQueueViewModel(
            fixture.Services.GetRequiredService<IServiceScopeFactory>(),
            fixture.Services.GetRequiredService<ScmEventChangeNotifier>(),
            dialogs.Object,
            NullLogger<ScmEventQueueViewModel>.Instance);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        view.SelectedEvent = Assert.Single(view.Events);
        Assert.True(view.SelectedEvent.CanForce);
        Assert.True(view.ForceCommand.CanExecute(null));

        await view.ForceCommand.ExecuteAsync();

        dialogs.Verify(d => d.ConfirmDialog(It.IsAny<string>(), "SCM-Ereignis jetzt verarbeiten"), Times.Once);
        dialogs.Verify(d => d.ShowPluginSelectionDialogAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        var persisted = await fixture.EventAsync(eventId);
        Assert.Null(persisted.ForceRequestedUtc);
        Assert.Equal("Aufgenommen", persisted.Status);
        Assert.Empty(fixture.Sessions);
        Assert.Empty(fixture.Prompts);
    }

    /// <summary>Der bestätigte Dialog benennt den überstimmten Wartegrund und ruft den
    /// Orchestrator auf: Einmal-Freischaltung wird gesetzt, vom Dispatch konsumiert und der
    /// hart gestoppte Datensatz läuft bis zur Zustellung durch.</summary>
    [Fact]
    public async Task ForceCommand_Confirmed_ForcesHardStoppedEventToDelivery()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);
        using (var scope = fixture.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>().ScmIncomingEvents
                .Where(x => x.Id == eventId)
                .ExecuteUpdateAsync(x => x
                    .SetProperty(e => e.Status, "Wartend")
                    .SetProperty(e => e.Reason, "Startfehler: kontrolliert.")
                    .SetProperty(e => e.NextAttemptUtc, (long?)long.MaxValue),
                    cancellationToken: TestContext.Current.CancellationToken);
        var dialogs = new Mock<IDialogService>();
        string? dialogMessage = null;
        dialogs.Setup(d => d.ConfirmDialog(It.IsAny<string>(), It.IsAny<string>()))
            .Returns((string message, string _) => { dialogMessage = message; return true; });
        dialogs.Setup(d => d.ShowPluginSelectionDialogAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PluginSelectionResult(ScmDispatchFixture.AiPrefix, false));
        using var view = new ScmEventQueueViewModel(
            fixture.Services.GetRequiredService<IServiceScopeFactory>(),
            fixture.Services.GetRequiredService<ScmEventChangeNotifier>(),
            dialogs.Object,
            NullLogger<ScmEventQueueViewModel>.Instance);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        view.SelectedEvent = Assert.Single(view.Events);
        Assert.True(view.SelectedEvent.CanForce);

        await view.ForceCommand.ExecuteAsync();

        Assert.NotNull(dialogMessage);
        Assert.Contains("Startfehler: kontrolliert.", dialogMessage);
        var persisted = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", persisted.Status);
        Assert.Null(persisted.ForceRequestedUtc);
        Assert.Null(persisted.NextAttemptUtc);
        Assert.Single(fixture.Prompts);
    }

    /// <summary>Verliert die Aufgabe zwischen Anzeige-Snapshot und bestätigtem Klick ihre
    /// Repository-Zuordnung, läuft der Auswahl-Callback gar nicht — die Queue meldet den
    /// ehrlichen Ist-Stand (terminal unzustellbar mit Grund) statt wirkungslos zu enden.</summary>
    [Fact]
    public async Task ForceCommand_TaskLostRepository_ReportsUndeliverableOutcome()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);
        var dialogs = new Mock<IDialogService>();
        dialogs.Setup(d => d.ConfirmDialog(It.IsAny<string>(), It.IsAny<string>())).Returns(true);
        using var view = new ScmEventQueueViewModel(
            fixture.Services.GetRequiredService<IServiceScopeFactory>(),
            fixture.Services.GetRequiredService<ScmEventChangeNotifier>(),
            dialogs.Object,
            NullLogger<ScmEventQueueViewModel>.Instance);
        await view.RefreshAsync(TestContext.Current.CancellationToken);
        view.SelectedEvent = Assert.Single(view.Events);
        Assert.True(view.SelectedEvent.CanForce);
        // Die Repository-Zuordnung geht zwischen Anzeige-Snapshot und bestätigtem Klick verloren.
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            await db.WorkItems.Where(x => x.Id == taskId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.GitRepositoryId, (Guid?)null),
                    cancellationToken: TestContext.Current.CancellationToken);
        }

        await view.ForceCommand.ExecuteAsync();

        dialogs.Verify(d => d.ConfirmDialog(It.IsAny<string>(), "SCM-Ereignis jetzt verarbeiten"), Times.Once);
        dialogs.Verify(d => d.ShowPluginSelectionDialogAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        var persisted = await fixture.EventAsync(eventId);
        Assert.Equal("VerarbeitungUngeklärt", persisted.Status);
        Assert.Null(persisted.ForceRequestedUtc);
        Assert.Contains("nicht erzwungen", view.Message);
        Assert.Contains("Git-Repository", view.Message);
        Assert.Empty(fixture.Prompts);
    }

    private static class QueueItemFixture
    {
        internal static ScmIncomingEvent CreateEvent(string status, Guid? attempt = null)
        {
            var time = DateTimeOffset.UtcNow;
            var observation = new ScmEventObservation(
                new ScmEventReference(new ScmEventRepository("test", "github.com", "R_1", "owner", "repo", "U_1", "U_1", "owner", true), ScmReferenceKind.Issue, 7),
                ScmContentKind.IssueComment, "K_1", "42", time, time, null, "U_1", "owner", null, null,
                "body", "https://github.com/owner/repo/issues/1", time);
            return new ScmIncomingEvent
            {
                WorkItemId = Guid.NewGuid(),
                EventKey = "k_" + status,
                ObservationJson = JsonSerializer.Serialize(observation, ScmEventStore.JsonOptions),
                ReceivedUtc = time.ToUnixTimeMilliseconds(),
                Status = status,
                DeliveryAttemptId = attempt
            };
        }
    }

    private static ScmEventQueueViewModel View(IServiceScopeFactory scopes, ScmDispatchFixture fixture)
        => new(scopes, fixture.Services.GetRequiredService<ScmEventChangeNotifier>(), Mock.Of<IDialogService>(),
            NullLogger<ScmEventQueueViewModel>.Instance);

    private sealed class FailingScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        internal bool Fail { get; set; }
        public IServiceScope CreateScope() => Fail ? throw new IOException("Fixture storage is unavailable") : inner.CreateScope();
    }
}
