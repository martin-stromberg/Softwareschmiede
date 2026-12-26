using FluentAssertions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Domain.Entities;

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
