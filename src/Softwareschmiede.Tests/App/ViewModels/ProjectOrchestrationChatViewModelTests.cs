using FluentAssertions;
using Softwareschmiede.App.Localization;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Projektchat über der durable Transkriptquelle: dieselbe Chat-Aufbereitung wie die
/// Aufgabenansicht, aber ohne Live-Session-Semantik und mit ausschließlicher FIFO-Aufnahme.</summary>
public sealed class ProjectOrchestrationChatViewModelTests
{
    /// <summary>Alle fachlich relevanten durable Eintragsarten werden als zusammenhängende
    /// Chat-Karten dargestellt; eigenständige durable Agentenzeilen werden nicht erneut
    /// streamartig verschmolzen, und der Sessionbezug bleibt mehr-session-fest erhalten.</summary>
    [Fact]
    public void UpdateTranscript_RendersConsolidatedEntriesWithoutRemergingIndependentRows()
    {
        var projectId = Guid.NewGuid();
        var baseTime = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
        var transcript = new[]
        {
            Entry(projectId, "agent", "Erste vollständige Antwort.", baseTime, 1, "session-a"),
            Entry(projectId, "agent", "Zweite eigenständige Antwort.", baseTime.AddSeconds(2), 2, "session-a"),
            Entry(projectId, "thought", "Ich prüfe den Bestand.", baseTime.AddSeconds(3), 3, "session-a"),
            Entry(projectId, "tool", "Werkzeugaufruf: Dateien lesen — abgeschlossen", baseTime.AddSeconds(4), 4, "session-a", "tool-1"),
            Entry(projectId, "tool", "Werkzeugstatus aktualisiert: Tests ausführen — läuft", baseTime.AddSeconds(5), 5, "session-a", "tool-2"),
            Entry(projectId, "user", "Bitte korrigiere den Plan.", baseTime.AddSeconds(6), 6, "session-a"),
            Entry(projectId, "event", "Pull Request #17 aktualisiert.", baseTime.AddSeconds(7), 7, "session-a"),
            Entry(projectId, "error", "Sessionfehler.", baseTime.AddSeconds(8), 8, "session-a"),
        };
        var sut = new ProjectOrchestrationChatViewModel((_, _) => Task.CompletedTask, action => action());

        sut.UpdateTranscript(transcript, "Devin ACP");

        var agentEntries = sut.Entries.Where(x => x.Kind == AcpSessionEntryKind.AgentMessage).ToArray();
        agentEntries.Should().HaveCount(2, "durable konsolidierte Karten sind bereits vollständig und dürfen nicht erneut gemergt werden");
        agentEntries.Select(x => x.Text).Should().Equal("Erste vollständige Antwort.", "Zweite eigenständige Antwort.");
        sut.Entries.Should().Contain(x => x.Kind == AcpSessionEntryKind.Thought && x.Heading == "Devin ACP denkt");
        var completedTool = sut.Entries.Single(x => x.Kind == AcpSessionEntryKind.ToolCall && x.ToolCallId == "tool-1");
        completedTool.Status.Should().Be("completed");
        completedTool.StatusGlyph.Should().Be("✓");
        completedTool.ToolLine.Should().Be("Dateien lesen");
        var runningTool = sut.Entries.Single(x => x.Kind == AcpSessionEntryKind.ToolCall && x.ToolCallId == "tool-2");
        runningTool.Status.Should().Be("in_progress");
        runningTool.StatusGlyph.Should().Be("⟳");
        runningTool.ToolLine.Should().Be("Tests ausführen");
        sut.Entries.Should().Contain(x => x.Kind == AcpSessionEntryKind.UserMessage && x.Text == "Bitte korrigiere den Plan.");
        sut.Entries.Should().Contain(x => x.Kind == AcpSessionEntryKind.Notice && x.Text == "Pull Request #17 aktualisiert.");
        sut.Entries.Should().Contain(x => x.Kind == AcpSessionEntryKind.Error && x.Text == "Sessionfehler.");
        sut.Entries.Where(x => x.Kind != AcpSessionEntryKind.TimeMarker).Should().OnlyContain(x => x.SessionId == "session-a");
    }

    /// <summary>Ein Refresh mit unverändertem Präfix hängt neue Karten append-only an; eine an
    /// derselben durable Id fortgeschriebene Karte wird aktualisiert, ohne die Liste vollständig
    /// neu aufzubauen oder den Eingabetext zu verlieren.</summary>
    [Fact]
    public void UpdateTranscript_AppendAndInPlaceGrowth_PreserveStablePrefixAndInput()
    {
        var projectId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var baseTime = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
        var first = Entry(projectId, "agent", "Teilantwort", baseTime, 1, "session-a", id: rowId);
        var sut = new ProjectOrchestrationChatViewModel((_, _) => Task.CompletedTask, action => action());
        sut.UpdateTranscript([first], "Devin ACP");
        var originalTimeMarker = sut.Entries.Single(x => x.Kind == AcpSessionEntryKind.TimeMarker);
        sut.PromptInput = "unverändert zu erhaltender Entwurf";

        var grown = Entry(projectId, "agent", "Teilantwort vollständig", baseTime, 1, "session-a", id: rowId);
        var second = Entry(projectId, "user", "Nachfrage", baseTime.AddSeconds(1), 2, "session-a");
        sut.UpdateTranscript([grown, second], "Devin ACP");

        var updatedAgentCard = sut.Entries.First(x => x.Kind == AcpSessionEntryKind.AgentMessage);
        updatedAgentCard.Text.Should().Be("Teilantwort vollständig");
        sut.Entries.Should().Contain(x => x.Kind == AcpSessionEntryKind.UserMessage && x.Text == "Nachfrage");
        sut.PromptInput.Should().Be("unverändert zu erhaltender Entwurf");
        sut.Entries.Count(x => x.Kind == AcpSessionEntryKind.AgentMessage).Should().Be(1);
        sut.Entries.First(x => x.Kind == AcpSessionEntryKind.TimeMarker).Should().BeSameAs(originalTimeMarker,
            "die unveränderte Zeitmarke bleibt objektstabil; nur die fortgeschriebene Karte und neue Endelemente verändern die Sammlung");
    }

    /// <summary>Die Eingabe wird ausschließlich an den injizierten durable FIFO-Pfad übergeben
    /// und erst nach erfolgreicher Aufnahme geleert.</summary>
    [Fact]
    public async Task SendPrompt_EnqueuesIntoFifoAndClearsOnlyAfterSuccess()
    {
        string? captured = null;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sut = new ProjectOrchestrationChatViewModel((prompt, _) =>
        {
            captured = prompt;
            return completion.Task;
        }, action => action());
        sut.UpdateAvailability(inputEnabled: true, isAgentWorking: false);
        sut.PromptInput = "  Bitte prüfe das Ergebnis.  ";

        var execution = ((AsyncRelayCommand)sut.SendPromptCommand).ExecuteAsync();
        sut.PromptInput.Should().Be("  Bitte prüfe das Ergebnis.  ", "vor der durable bestätigten Aufnahme bleibt der Text erhalten");
        completion.SetResult();
        await execution;

        captured.Should().Be("Bitte prüfe das Ergebnis.");
        sut.PromptInput.Should().BeEmpty();
        sut.ErrorMessage.Should().BeNull();
    }

    /// <summary>Bei einem Aufnahmefehler bleibt der formulierte Zwischenprompt vollständig
    /// erhalten und der Fehler wird sichtbar statt lautlos verworfen.</summary>
    [Fact]
    public async Task SendPrompt_EnqueueFailurePreservesInputAndShowsError()
    {
        var sut = new ProjectOrchestrationChatViewModel(
            (_, _) => Task.FromException(new InvalidOperationException("Datenbank gesperrt")),
            action => action());
        sut.UpdateAvailability(inputEnabled: true, isAgentWorking: false);
        sut.PromptInput = "Wichtiger Prompt";

        await ((AsyncRelayCommand)sut.SendPromptCommand).ExecuteAsync();

        sut.PromptInput.Should().Be("Wichtiger Prompt");
        sut.ErrorMessage.Should().Contain("Datenbank gesperrt");
    }

    /// <summary>Ohne zustellfähige Session ist die Eingabe deaktiviert; das Modell besitzt keine
    /// Live-Berechtigungsinteraktion und keine Direktzustellungsabhängigkeit.</summary>
    [Fact]
    public void AvailabilityAndInteractionModel_AreHonestForDurableProjectChat()
    {
        var sut = new ProjectOrchestrationChatViewModel((_, _) => Task.CompletedTask, action => action());
        sut.PromptInput = "Prompt";
        sut.CanSendPrompt.Should().BeFalse();

        sut.UpdateAvailability(inputEnabled: true, isAgentWorking: true);

        sut.CanSendPrompt.Should().BeTrue();
        sut.IsAgentWorking.Should().BeTrue();
        sut.HasPendingInteraction.Should().BeFalse();
        sut.PendingInteraction.Should().BeNull();
        sut.RespondToInteractionCommand.CanExecute("allow").Should().BeFalse();
    }

    /// <summary>Die Warteschlange sammelt fachlich getrennte durable Zustände in einer
    /// chatnahen Reihenfolge: zuerst aktuell laufende Benutzerzustellung, dann aktive
    /// Ereignisverarbeitung, dann fehlerhafte/erneut wartende Prompts, dann FIFO-Wartung
    /// und schließlich wartende Ereignisse in ihrer lokalen Sequenz. Nur echte
    /// Pending-Prompts sind entfernbar; Ereignisse bleiben unveränderliche Dokumentation.</summary>
    [Fact]
    public void UpdateQueue_GroupsPromptsAndEventsInUserFacingOrder()
    {
        var now = DateTimeOffset.UtcNow;
        var activePrompt = Prompt(Guid.Parse("11111111-1111-1111-1111-111111111111"), ProjectOrchestrationUserPromptStatus.Processing, now.AddMinutes(-8), "aktiver prompt");
        var failedPrompt = Prompt(Guid.Parse("22222222-2222-2222-2222-222222222222"), ProjectOrchestrationUserPromptStatus.Pending, now.AddMinutes(-7), "erneut wartend", deliveryError: "nicht eindeutig quittiert");
        var waitingPrompt = Prompt(Guid.Parse("33333333-3333-3333-3333-333333333333"), ProjectOrchestrationUserPromptStatus.Pending, now.AddMinutes(-6), "wartender prompt");
        var processingEvent = Event(1, ProjectOrchestrationEventStatus.Processing, now.AddMinutes(-5));
        var deliveredEvent = Event(2, ProjectOrchestrationEventStatus.Delivered, now.AddMinutes(-4));
        var pendingEvent = Event(3, ProjectOrchestrationEventStatus.Pending, now.AddMinutes(-3));
        var vm = new ProjectOrchestrationChatViewModel((_, _) => Task.CompletedTask, action => action());

        vm.UpdateQueue([waitingPrompt, failedPrompt, activePrompt], [pendingEvent, deliveredEvent, processingEvent]);

        vm.HasQueueItems.Should().BeTrue();
        vm.QueueItems.Select(x => (x.Kind, x.PromptId, x.Text)).Should().Equal(
            (OrchestrationQueueEntryKind.UserPrompt, (Guid?)activePrompt.Id, "aktiver prompt"),
            (OrchestrationQueueEntryKind.Event, null, "Issue erstellt: Issue #41 „Titel“ in owner/repo — 01.02.2026 12:00:00 UTC — ausgelöst von alice"),
            (OrchestrationQueueEntryKind.Event, null, "Issue erstellt: Issue #41 „Titel“ in owner/repo — 01.02.2026 12:00:00 UTC — ausgelöst von alice"),
            (OrchestrationQueueEntryKind.UserPrompt, (Guid?)failedPrompt.Id, "erneut wartend"),
            (OrchestrationQueueEntryKind.UserPrompt, (Guid?)waitingPrompt.Id, "wartender prompt"),
            (OrchestrationQueueEntryKind.Event, null, "Issue erstellt: Issue #41 „Titel“ in owner/repo — 01.02.2026 12:00:00 UTC — ausgelöst von alice"));
        vm.QueueItems[0].StatusLabel.Should().Be(UiStrings.Get("Orch_QueueStatusDelivering"));
        vm.QueueItems[1].StatusLabel.Should().Be(UiStrings.Get("Orch_QueueStatusProcessing"));
        vm.QueueItems[2].StatusLabel.Should().Be(UiStrings.Get("Orch_QueueStatusDelivering"));
        vm.QueueItems[3].StatusLabel.Should().Be(UiStrings.Get("Orch_QueueStatusRetryPending"));
        vm.QueueItems[4].StatusLabel.Should().Be(UiStrings.Get("Orch_QueueStatusWaiting"));
        vm.QueueItems[5].StatusLabel.Should().Be(UiStrings.Get("Orch_QueueStatusWaiting"));
        // Bereits laufende Zustellungen dürfen nicht entfernt werden; durable wartende Prompts bleiben
        // dagegen auch nach einem unklar quittierten Versuch ehrlich entfernbar.
        vm.QueueItems.Where(x => x.Kind == OrchestrationQueueEntryKind.UserPrompt).Select(x => x.CanDelete).Should().Equal(false, true, true);
        vm.QueueItems.Where(x => x.Kind == OrchestrationQueueEntryKind.Event).Should().OnlyContain(x => !x.CanDelete,
            "Ereignisse sind Teil des batchsequenzierten durable Verarbeitungsstands und keine frei editierbare UI-Liste");
    }

    /// <summary>Die Ereignisdarstellung bleibt strikt kuratiert: Selbst wenn Rohpayload,
    /// technische Begrenzungsmarker oder Geheimnis-ähnliche Zeichenfolgen im durable Datensatz
    /// vorhanden sind, erreichen sie die Chat-Warteschlange nicht. Die Anzeige besteht aus der
    /// zentralen Transkriptkuratierung plus gegebenenfalls einem ehrlichen Wiederherstellungshinweis.</summary>
    [Fact]
    public void UpdateQueue_UsesOnlyCuratedSecretFreeEventText()
    {
        var secret = "ghp_geheim_123456789";
        var marker = "--- BEGIN SECRET HOST PROMPT ---";
        var orchestrationEvent = Event(7, ProjectOrchestrationEventStatus.Pending, DateTimeOffset.UtcNow);
        orchestrationEvent.RawPayload = secret + "\n" + marker;
        orchestrationEvent.ProcessingError = "Uncertain ack with internals";
        var vm = new ProjectOrchestrationChatViewModel((_, _) => Task.CompletedTask, action => action());

        vm.UpdateQueue([], [orchestrationEvent]);

        var item = vm.QueueItems.Should().ContainSingle().Which;
        item.Kind.Should().Be(OrchestrationQueueEntryKind.Event);
        item.Text.Should().Be("Issue erstellt: Issue #41 „Titel“ in owner/repo — 01.02.2026 12:00:00 UTC — ausgelöst von alice");
        item.Text.Should().NotContain(secret).And.NotContain(marker).And.NotContain("NormalizedPayload").And.NotContain("RawPayload");
        item.ErrorText.Should().Be(UiStrings.Get("Orch_QueueEventRedeliveryHint"));
        item.ErrorText.Should().NotContain("Uncertain").And.NotContain("internals");
    }

    /// <summary>Regression der realen FlaUI-Abnahme: WPF ruft CanExecute beim erstmaligen
    /// Aktivieren/Aufräumen einer Vorlage auch mit null auf, bevor CommandParameter an eine konkrete
    /// Prompt-ID gebunden ist. Der Löschcommand muss diesen normalen UI-Zwischenzustand als nicht
    /// ausführbar behandeln statt eine Ausnahme im UI-Thread auszulösen.</summary>
    [Fact]
    public async Task DeletePromptCommand_NullParameterIsSafeAndValidIdUsesInjectedDurablePath()
    {
        Guid? deleted = null;
        var validId = Guid.NewGuid();
        var vm = new ProjectOrchestrationChatViewModel(
            (_, _) => Task.CompletedTask,
            action => action(),
            (id, _) =>
            {
                deleted = id;
                return Task.CompletedTask;
            });

        vm.DeletePromptCommand.CanExecute(null).Should().BeFalse();
        vm.DeletePromptCommand.CanExecute(validId).Should().BeTrue();
        await ((AsyncRelayCommand<Guid?>)vm.DeletePromptCommand).ExecuteAsync(validId);

        deleted.Should().Be(validId);
    }

    private static ProjectOrchestrationUserPrompt Prompt(Guid id, ProjectOrchestrationUserPromptStatus status, DateTimeOffset createdUtc, string text, string? deliveryError = null)
        => new()
        {
            Id = id,
            ProjectId = Guid.NewGuid(),
            PromptText = text,
            CreatedUtc = createdUtc,
            Status = status,
            DeliveryError = deliveryError,
        };

    private static ProjectOrchestrationEvent Event(long sequence, ProjectOrchestrationEventStatus status, DateTimeOffset ingestedUtc)
        => new()
        {
            Id = Guid.NewGuid(),
            ProjectId = Guid.NewGuid(),
            LocalSequence = sequence,
            EventKey = "key-" + sequence,
            EventType = "issues.opened",
            Kind = "issueOpened",
            NormalizedPayload = """{"Reference":{"Kind":"Issue","Number":41,"TitleOrName":"Titel"},"Repository":{"FullName":"owner/repo"},"Sender":{"Login":"alice"}}""",
            OccurredUtc = new DateTimeOffset(2026, 2, 1, 12, 0, 0, TimeSpan.Zero),
            IngestedUtc = ingestedUtc,
            Status = status,
        };

    private static ProjectOrchestrationTranscriptEntry Entry(
        Guid projectId,
        string entryType,
        string text,
        DateTimeOffset timestamp,
        long sequence,
        string sessionId,
        string? correlationId = null,
        Guid? id = null)
        => new()
        {
            Id = id ?? Guid.NewGuid(),
            ProjectId = projectId,
            EntryType = entryType,
            Text = text,
            TimestampUtc = timestamp,
            Sequence = sequence,
            TurnId = "turn-" + sequence,
            GroupId = "group-" + sequence,
            CorrelationId = correlationId,
            SessionId = sessionId,
        };
}
