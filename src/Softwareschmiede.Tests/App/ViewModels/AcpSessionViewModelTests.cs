using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Infrastructure;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Terminal;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Unit-Tests für das Präsentationsmodell der strukturierten ACP-Ansicht.</summary>
public sealed class AcpSessionViewModelTests
{
    /// <summary>Live-session/update-Ereignisse werden als strukturierte Einträge sichtbar; Tool-Updates aktualisieren denselben Eintrag.</summary>
    [Fact]
    public async Task SessionUpdate_PopulatesEntries()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        await session.SendPromptAsync("Zeige Einträge", TestContext.Current.CancellationToken).TurnCompletion;

        viewModel.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.AgentMessage && e.Text == "Fake-Antwort");
        viewModel.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.Plan && e.Text.Contains("Fake-Plan"));
        var toolEntries = viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.ToolCall && e.ToolCallId == "tool-1").ToArray();
        toolEntries.Should().ContainSingle("tool_call_update muss den vorhandenen Tool-Eintrag aktualisieren statt ihn zu duplizieren");
        toolEntries[0].Status.Should().Be("completed");
    }

    /// <summary>Gestreamte Chunks derselben Nachricht werden als eine wachsende, lesbare Karte
    /// zusammengeführt; ein Wechsel der Sprecher-/Ereignisart beginnt korrekt einen neuen Eintrag.</summary>
    [Fact]
    public async Task SessionUpdate_MergesConsecutiveMessageChunks()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = "Hallo" } },
            new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = " zusammen" } },
            new { sessionUpdate = "agent_thought_chunk", content = new { type = "text", text = "Ich prüfe" } },
            new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = "Neue Antwort" } },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        await session.SendPromptAsync("Chunks", TestContext.Current.CancellationToken).TurnCompletion;

        var agentEntries = viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.AgentMessage).ToArray();
        agentEntries.Should().HaveCount(2);
        agentEntries[0].Text.Should().Be("Hallo zusammen");
        agentEntries[1].Text.Should().Be("Neue Antwort");
        viewModel.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.Thought && e.Text == "Ich prüfe");
    }

    /// <summary>Überlappende Berechtigungsanfragen werden als Warteschlange nacheinander angezeigt;
    /// die zweite Anfrage geht beim Beantworten der ersten nicht verloren.</summary>
    [Fact]
    public async Task PendingInteraction_OverlappingRequests_AreQueued()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.PermissionRequestCount = 2;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        _ = session.SendPromptAsync("Zwei Berechtigungen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteractions.Count == 2 && viewModel.PendingInteraction is not null);
        var firstShown = viewModel.PendingInteraction!;

        await ((AsyncRelayCommand<string>)viewModel.RespondToInteractionCommand).ExecuteAsync("allow_once");

        await WaitUntilAsync(() => viewModel.PendingInteraction is not null && viewModel.PendingInteraction.RequestId != firstShown.RequestId);
        viewModel.PendingInteraction!.Title.Should().NotBe(firstShown.Title);
        await ((AsyncRelayCommand<string>)viewModel.RespondToInteractionCommand).ExecuteAsync("reject_once");
        await WaitUntilAsync(() => viewModel.PendingInteraction is null);
        session.PendingInteractions.Should().BeEmpty();
    }

    /// <summary>Eine ausstehende Berechtigung wird als Kartenmodell sichtbar und über den Options-Command beantwortet.</summary>
    [Fact]
    public async Task PendingInteraction_RenderedThenAnswered()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        var promptTask = session.SendPromptAsync("Bitte berechtigen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => viewModel.PendingInteraction is not null);
        viewModel.HasPendingInteraction.Should().BeTrue();

        await ((AsyncRelayCommand<string>)viewModel.RespondToInteractionCommand).ExecuteAsync("allow_once");
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        viewModel.PendingInteraction.Should().BeNull();
        viewModel.HasPendingInteraction.Should().BeFalse();
    }

    /// <summary>Bei einer UI-Neuanbindung muss das Eventlog vollständig hydratisiert werden, ohne bei Live-Ereignissen Duplikate zu erzeugen.</summary>
    [Fact]
    public async Task Reattach_HydratesFromEventLog()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        await session.SendPromptAsync("Verlauf", TestContext.Current.CancellationToken).TurnCompletion;
        var expectedCount = session.EventLog.Count(e => e.Kind != AcpSessionEventKind.ToolCall || e.Status == "completed");

        using var reattached = new AcpSessionViewModel(session, action => action());
        reattached.Entries.Should().Contain(e => e.Text == "Fake-Antwort");
        reattached.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.Plan);
        reattached.Entries.Count.Should().Be(expectedCount);
    }

    /// <summary>Dispose meldet das ViewModel vollständig von der langlebigen Session ab; spätere
    /// Protokollereignisse dürfen die verworfene Ansicht nicht weiter am Leben halten oder aktualisieren.</summary>
    [Fact]
    public async Task Dispose_UnsubscribesFromSessionEvents()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        var viewModel = new AcpSessionViewModel(session, action => action());
        await session.SendPromptAsync("Vor Dispose", TestContext.Current.CancellationToken).TurnCompletion;
        var countBeforeDispose = viewModel.Entries.Count;

        viewModel.Dispose();
        await session.SendPromptAsync("Nach Dispose", TestContext.Current.CancellationToken).TurnCompletion;

        viewModel.Entries.Count.Should().Be(countBeforeDispose);
    }


    /// <summary>Empfangene Agenten-Ausgaben und Streaming-/Protokollereignisse besitzen keinen
    /// Aktivitätsaufrufpfad: Sie sind keine vom Benutzer bestätigt übergebene fachliche Prompts.</summary>
    [Fact]
    public void SessionUpdates_DoNotRecordActivity()
    {
        using var session = new ReplayableFakeAcpSession([]);
        var activityRecorder = new FakeWorkItemActivityRecorder();
        using var viewModel = new AcpSessionViewModel(session, action => action(), activityRecorder, Guid.NewGuid());

        session.FireUpdate(new AcpSessionEvent
        {
            Kind = AcpSessionEventKind.AgentMessage,
            Text = "Nur eine empfangene Antwort",
        });

        viewModel.Entries.Should().Contain(e => e.Text == "Nur eine empfangene Antwort");
        activityRecorder.Count.Should().Be(0);
    }

    /// <summary>Die Eingabezeile sendet ihren Text als session/prompt und wird danach geleert.</summary>
    [Fact]
    public async Task SendPrompt_EnqueuesSessionPrompt()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());
        viewModel.PromptInput = "Manueller Prompt";

        await ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();

        // Der Befehl endet vertragsgemäß mit der bestätigten Übergabe — die Verarbeitung des Frames
        // durch den Agenten läuft transportbedingt asynchron nach.
        await WaitForConditionAsync(() => agent.LastPrompt == "Manueller Prompt");
        viewModel.PromptInput.Should().BeEmpty();
    }

    /// <summary>Kernvertrag der sofortigen Leerung: Das Eingabefeld wird bereits mit der bestätigten
    /// Übergabe geleert — nicht erst am Turn-Ende. Solange die Übergabe nicht bestätigt ist, bleibt der
    /// formulierte Text dagegen vollständig erhalten.</summary>
    [Fact]
    public async Task SendPrompt_ClearsInputAtHandoverNotAtTurnEnd()
    {
        using var session = new ReplayableFakeAcpSession([]);
        var handover = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.PromptSubmissionFactory = (_, _) => new CliPromptSubmission(handover.Task, turn.Task);
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var workItemId = Guid.NewGuid();
        using var viewModel = new AcpSessionViewModel(session, action => action(), activityRecorder, workItemId);
        viewModel.PromptInput = "Prompt während eines langen Turns";

        var executeTask = ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();

        viewModel.PromptInput.Should().Be("Prompt während eines langen Turns",
            "vor der bestätigten Übergabe darf der Text nicht verloren gehen");

        handover.SetResult();
        await executeTask;

        viewModel.PromptInput.Should().BeEmpty(
            "mit der bestätigten Übergabe ist der Prompt beim Agenten wirksam und das Feld wird sofort frei — nicht erst am Turn-Ende");
        activityRecorder.RecordedWorkItemIds.Should().HaveCount(1, "die bestätigte Übergabe ist die fachliche Aktivität");
        activityRecorder.RecordedWorkItemIds[0].Should().Be(workItemId);
        turn.Task.IsCompleted.Should().BeFalse("der Turn läuft zu diesem Zeitpunkt noch");

        // Ein späterer Turn-Fehler darf den abgesendeten Text niemals zurückholen.
        turn.SetException(new InvalidOperationException("Turn fehlgeschlagen"));
        await WaitForConditionAsync(() => viewModel.ErrorMessage is not null);
        viewModel.PromptInput.Should().BeEmpty("Turn-Fehler nach bestätigter Übergabe dürfen den Eingabetext nicht wiederherstellen");
        activityRecorder.Count.Should().Be(1, "Turn-Fehler nach bestätigter Übergabe ändern die einmal erfolgte Aktivitätsaufzeichnung nicht");
        viewModel.ErrorMessage.Should().Contain("Antwortschritt");
    }


    /// <summary>Die sichtbare Übergabebestätigung darf nicht auf die best-effort Aktivitätspersistenz
    /// warten: Schon während der Recorder noch beschäftigt ist, ist das Eingabefeld frei.</summary>
    [Fact]
    public async Task SendPrompt_PendingActivityRecording_DoesNotDelayInputClearing()
    {
        using var session = new ReplayableFakeAcpSession([]);
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.PromptSubmissionFactory = (_, _) => new CliPromptSubmission(Task.CompletedTask, turn.Task);
        var recordingGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activityRecorder = new FakeWorkItemActivityRecorder
        {
            OnRecordAsync = _ => recordingGate.Task,
        };
        using var viewModel = new AcpSessionViewModel(session, action => action(), activityRecorder, Guid.NewGuid());
        viewModel.PromptInput = "Sofort frei nach der Übergabe";

        var executeTask = ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();

        await WaitForConditionAsync(() => viewModel.PromptInput.Length == 0);
        executeTask.IsCompleted.Should().BeFalse("die Aktivitätsaufzeichnung ist zu diesem Zeitpunkt bewusst noch nicht abgeschlossen");
        activityRecorder.Count.Should().Be(1);

        recordingGate.SetResult();
        await executeTask;
    }

    /// <summary>Bei fehlgeschlagener Übergabe (fehlerhafter Handover-Task) bleibt der Eingabetext
    /// erhalten und eine verständliche Fehlermeldung wird gezeigt.</summary>
    [Fact]
    public async Task SendPrompt_FailedHandover_PreservesInput()
    {
        using var session = new ReplayableFakeAcpSession([]);
        session.PromptSubmissionFactory = (_, _) => new CliPromptSubmission(
            Task.FromException(new InvalidOperationException("Transportkanal gebrochen")),
            Task.FromException(new InvalidOperationException("Transportkanal gebrochen")));
        var activityRecorder = new FakeWorkItemActivityRecorder();
        using var viewModel = new AcpSessionViewModel(session, action => action(), activityRecorder, Guid.NewGuid());
        viewModel.PromptInput = "Wichtiger nicht zugestellter Text";

        await ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();

        viewModel.PromptInput.Should().Be("Wichtiger nicht zugestellter Text",
            "eine nicht bestätigte Übergabe darf den formulierten Text nicht zerstören");
        activityRecorder.Count.Should().Be(0, "eine fehlgeschlagene Übergabe darf keine Aktivität aufzeichnen");
        viewModel.ErrorMessage.Should().Contain("konnte nicht gesendet werden");
    }

    /// <summary>Die synchron geworfene vertragsseitige Busy-Ablehnung der Session (Race-Fall) wird
    /// ebenfalls als nicht bestätigte Übergabe behandelt: Text bleibt erhalten, Fehlermeldung erscheint.</summary>
    [Fact]
    public async Task SendPrompt_SynchronousRejection_PreservesInput()
    {
        using var session = new ReplayableFakeAcpSession([]);
        session.PromptSubmissionFactory = (_, _) => throw new InvalidOperationException("Die ACP-Session verarbeitet noch den vorherigen Prompt.");
        var activityRecorder = new FakeWorkItemActivityRecorder();
        using var viewModel = new AcpSessionViewModel(session, action => action(), activityRecorder, Guid.NewGuid());
        viewModel.PromptInput = "Text im Race-Fall";

        await ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();

        viewModel.PromptInput.Should().Be("Text im Race-Fall");
        activityRecorder.Count.Should().Be(0, "die synchrone Busy-Ablehnung ist keine bestätigte Übergabe");
        viewModel.ErrorMessage.Should().Contain("konnte nicht gesendet werden");
    }

    /// <summary>Während eines offenen Turns ist das geleerte Feld sofort wieder beschreibbar: Neu
    /// formulierter Text bleibt über den Turn-Abschluss hinweg unangetastet erhalten.</summary>
    [Fact]
    public async Task SendPrompt_InputEditableDuringOpenTurn()
    {
        using var session = new ReplayableFakeAcpSession([]);
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.PromptSubmissionFactory = (_, _) => new CliPromptSubmission(Task.CompletedTask, turn.Task);
        using var viewModel = new AcpSessionViewModel(session, action => action());
        viewModel.PromptInput = "Erster Prompt";

        await ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();
        viewModel.PromptInput.Should().BeEmpty("Prüfbedingung: das Feld ist nach der Übergabe geleert");

        viewModel.PromptInput = "Neuer Entwurf während des Turns";
        turn.SetResult();
        await Task.Delay(50, TestContext.Current.CancellationToken);

        viewModel.PromptInput.Should().Be("Neuer Entwurf während des Turns",
            "der Turn-Abschluss darf einen bereits begonnenen Folgeprompt niemals verwerfen");
        viewModel.ErrorMessage.Should().BeNull();
    }

    /// <summary>Bei bekanntem in-flight Turn gibt die Oberfläche eine frühe verständliche Rückmeldung,
    /// ohne den Versand überhaupt zu versuchen — der formulierte Text bleibt erhalten.</summary>
    [Fact]
    public async Task SendPrompt_WhileTurnInFlight_EarlyFeedbackWithoutSendAttempt()
    {
        using var session = new ReplayableFakeAcpSession([]);
        var sendAttempts = 0;
        session.PromptSubmissionFactory = (_, _) =>
        {
            sendAttempts++;
            return CliPromptSubmission.CreateCompleted();
        };
        session.IsTurnInFlight = true;
        using var viewModel = new AcpSessionViewModel(session, action => action());
        viewModel.PromptInput = "Wartet auf Turn-Ende";

        await ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();

        sendAttempts.Should().Be(0, "bei bekanntem in-flight-Zustand darf gar nicht erst versucht werden zu senden");
        viewModel.PromptInput.Should().Be("Wartet auf Turn-Ende", "der Text bleibt für den erneuten Versand erhalten");
        viewModel.ErrorMessage.Should().Contain("verarbeitet noch den vorherigen Prompt");
    }

    private static async Task WaitForConditionAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (condition())
                return;
            await Task.Delay(20);
        }
        condition().Should().BeTrue("die Bedingung muss innerhalb des Zeitbudgets eintreten");
    }

    /// <summary>Der Laufzeitstatus der Session steuert die Arbeitsanzeige: Nur ein aktiver
    /// Agenten-Turn gilt als arbeitend; Eingabewarten und Turn-Ende blenden die Anzeige wieder aus.</summary>
    [Fact]
    public void RuntimeStatus_Running_TogglesAgentWorking()
    {
        using var session = new ReplayableFakeAcpSession([]);
        using var viewModel = new AcpSessionViewModel(session, action => action());
        viewModel.IsAgentWorking.Should().BeFalse();

        session.SetRuntimeStatus(CliRuntimeStatus.Running);
        viewModel.IsAgentWorking.Should().BeTrue();

        session.SetRuntimeStatus(CliRuntimeStatus.WaitingForInput);
        viewModel.IsAgentWorking.Should().BeFalse();
    }

    /// <summary>Das Hydratisierungs-Überlappungsfenster (erst abonnieren, dann EventLog-Snapshot lesen) kann
    /// dieselben Ereignisse doppelt zuspielen. Bereits in eine wachsende Karte eingeschmolzene Chunk-Sequenzen
    /// müssen trotzdem als Duplikat erkannt werden — sonst erscheinen sie als separate Doppelkarten.</summary>
    [Fact]
    public void Reattach_MergedChunks_ReplayedLive_AreDeduplicated()
    {
        var hydratedEvents = new[]
        {
            new AcpSessionEvent { Sequence = 1, Kind = AcpSessionEventKind.AgentMessage, Text = "Hallo" },
            new AcpSessionEvent { Sequence = 2, Kind = AcpSessionEventKind.AgentMessage, Text = " zusammen" },
        };
        using var session = new ReplayableFakeAcpSession(hydratedEvents);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.AgentMessage).Should().ContainSingle()
            .Which.Text.Should().Be("Hallo zusammen", "die Hydratisierung muss die Folgechunks weiterhin mergen");

        // Überlappungsfenster: Dieselben beiden Ereignisse treffen nun zusätzlich live ein.
        session.FireUpdate(hydratedEvents[0]);
        session.FireUpdate(hydratedEvents[1]);

        var agentEntries = viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.AgentMessage).ToArray();
        agentEntries.Should().ContainSingle("eingeschmolzene Zwischensequenzen dürfen keine Doppelkarten erzeugen");
        agentEntries[0].Text.Should().Be("Hallo zusammen");
    }

    private static AcpSession CreateSession(AcpJsonRpcConnection connection)
        => new(new Process(), connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        condition().Should().BeTrue("der erwartete ViewModel-Zustand muss innerhalb des Zeitlimits erreicht werden");
    }

    /// <summary>Lange oder mehrzeilige Prompts werden zugeklappt mit einzeiliger Vorschau gemappt;
    /// kurze Prompts bleiben unverändert vollständig sichtbar.</summary>
    [Fact]
    public void Map_UserMessage_CollapsibleOnlyWhenLong()
    {
        var longText = string.Join('\n', Enumerable.Range(1, 5).Select(i => $"Zeile {i} eines langen Prompts"));
        using var session = new ReplayableFakeAcpSession(
        [
            new AcpSessionEvent { Sequence = 1, Kind = AcpSessionEventKind.UserMessage, Text = "Kurzer Prompt" },
            new AcpSessionEvent { Sequence = 5, Kind = AcpSessionEventKind.UserMessage, Text = longText },
        ]);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        var shortEntry = viewModel.Entries.Single(e => e.Text == "Kurzer Prompt");
        shortEntry.IsCollapsible.Should().BeFalse("kurze Prompts werden vollständig und ohne Aufklapper dargestellt");
        shortEntry.CollapsedText.Should().BeNull();

        var longEntry = viewModel.Entries.Single(e => e.Text == longText);
        longEntry.IsCollapsible.Should().BeTrue("mehrzeilige Prompts starten zugeklappt");
        longEntry.CollapsedText.Should().NotBeNullOrWhiteSpace();
        longEntry.CollapsedText.Should().EndWith("…");
        longEntry.CollapsedText!.Length.Should().BeLessThan(longText.Length);
        longEntry.CollapsedText.Should().NotContain("\n", "die Vorschau ist eine einzelne Zeile");
    }

    /// <summary>Auch ein einzeiliger, aber überlanger Prompt wird zugeklappt.</summary>
    [Fact]
    public void Map_UserMessage_SingleLineOverThreshold_IsCollapsible()
    {
        var longLine = new string('x', 200);
        using var session = new ReplayableFakeAcpSession(
        [
            new AcpSessionEvent { Sequence = 1, Kind = AcpSessionEventKind.UserMessage, Text = longLine },
        ]);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        var entry = viewModel.Entries.Single();
        entry.IsCollapsible.Should().BeTrue();
        entry.CollapsedText.Should().StartWith(new string('x', 100));
    }

    /// <summary>Werkzeugaufrufe tragen ihre Ein-Zeilen-Darstellung und das Status-Symbol bereits im Eintrag;
    /// ein tool_call_update erhält die ursprüngliche Werkzeugzeile und aktualisiert nur das Symbol.</summary>
    [Fact]
    public void Map_ToolCall_CompactLineAndStatusGlyph()
    {
        using var session = new ReplayableFakeAcpSession(Array.Empty<AcpSessionEvent>());
        using var viewModel = new AcpSessionViewModel(session, action => action());

        session.FireUpdate(new AcpSessionEvent { Sequence = 1, Kind = AcpSessionEventKind.ToolCall, ToolCallId = "tool-1", Title = "Ran python build.py", Status = "in_progress" });
        session.FireUpdate(new AcpSessionEvent { Sequence = 2, Kind = AcpSessionEventKind.ToolCall, ToolCallId = "tool-1", Status = "completed" });

        var entry = viewModel.Entries.Should().ContainSingle().Subject;
        entry.ToolLine.Should().Be("Ran python build.py", "die Werkzeugzeile zeigt den Befehl aus dem Titel");
        entry.StatusGlyph.Should().Be("\u2713", "abgeschlossene Werkzeuge erhalten das Häkchen-Symbol");
        entry.StatusAutomationText.Should().Be("Status: abgeschlossen");
    }

    /// <summary>Mehrzeilige Werkzeugtitel werden auf die erste Zeile komprimiert; ohne Titel
    /// dient der Inhalt als Zeile.</summary>
    [Fact]
    public void Map_ToolCall_ToolLineFallsBackToFirstTextLine()
    {
        using var session = new ReplayableFakeAcpSession(
        [
            new AcpSessionEvent { Sequence = 1, Kind = AcpSessionEventKind.ToolCall, ToolCallId = "t1", Title = "Zeile1\nZeile2", Status = "running" },
            new AcpSessionEvent { Sequence = 2, Kind = AcpSessionEventKind.ToolCall, ToolCallId = "t2", Text = "Inhalt ohne Titel", Status = "running" },
        ]);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        viewModel.Entries.Single(e => e.ToolCallId == "t1").ToolLine.Should().Be("Zeile1");
        viewModel.Entries.Single(e => e.ToolCallId == "t2").ToolLine.Should().Be("Inhalt ohne Titel");
    }

    /// <summary>Status-Symbole: laufend ⟳, abgeschlossen ✓, fehlgeschlagen ✗, abgebrochen ⊘.</summary>
    [Theory]
    [InlineData("in_progress", "\u27F3")]
    [InlineData("pending", "\u27F3")]
    [InlineData("completed", "\u2713")]
    [InlineData("failed", "\u2717")]
    [InlineData("cancelled", "\u2298")]
    public void Map_ToolCall_StatusGlyphMapping(string status, string expectedGlyph)
    {
        using var session = new ReplayableFakeAcpSession(
        [
            new AcpSessionEvent { Sequence = 1, Kind = AcpSessionEventKind.ToolCall, ToolCallId = "t1", Title = "Werkzeug", Status = status },
        ]);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        viewModel.Entries.Single().StatusGlyph.Should().Be(expectedGlyph);
    }

    /// <summary>Minimale IAcpSession-Implementierung mit frei skriptierbarem Eventlog und manuell
    /// auslösbaren Live-Updates — für Hydratisierungs-/Deduplizierungstests ohne JSON-RPC-Stack.</summary>
    private sealed class ReplayableFakeAcpSession : IAcpSession
    {
        private readonly IReadOnlyList<AcpSessionEvent> _eventLog;

        public ReplayableFakeAcpSession(IReadOnlyList<AcpSessionEvent> eventLog) => _eventLog = eventLog;

        public Process Process { get; } = new();
        public string SessionId => "replay-fake-session";
        public string? AgentName => "Devin CLI";
        public string? AgentVersion => "3000.11.0";
        public int ProtocolVersion => 1;
        public CliRuntimeStatus RuntimeStatus { get; private set; } = CliRuntimeStatus.WaitingForInput;
        public int? ExitCode => null;
        public TerminalSessionFailedEventArgs? Failure => null;
        public IReadOnlyList<AcpSessionEvent> EventLog => _eventLog;
        public IReadOnlyList<AcpPendingInteraction> PendingInteractions => Array.Empty<AcpPendingInteraction>();
        public AcpPendingInteraction? PendingInteraction => null;

        public event EventHandler<TerminalSessionExitedEventArgs>? Exited;
        public event EventHandler<TerminalSessionFailedEventArgs>? Failed;
        public event EventHandler<CliRuntimeStatusChangedEventArgs>? RuntimeStatusChanged;
        public event Action<AcpSessionEvent>? SessionUpdate;
        public event Action<AcpPendingInteraction>? InteractionRequested;

        public void FireUpdate(AcpSessionEvent sessionEvent) => SessionUpdate?.Invoke(sessionEvent);

        public void SetRuntimeStatus(CliRuntimeStatus status)
        {
            RuntimeStatus = status;
            RuntimeStatusChanged?.Invoke(this, new CliRuntimeStatusChangedEventArgs(status));
        }

        /// <summary>Optional steuerbare Fabrik für das Versandergebnis einzelner Prompts; ohne Belegung
        /// gilt jeder Prompt als sofort vollständig übergeben und abgeschlossen.</summary>
        public Func<string, CancellationToken, CliPromptSubmission>? PromptSubmissionFactory { get; set; }

        public bool IsTurnInFlight { get; set; }

        public CliPromptSubmission WritePromptAsync(string prompt, CancellationToken ct) => SendPromptAsync(prompt, ct);

        public CliPromptSubmission SendPromptAsync(string prompt, CancellationToken ct = default) =>
            PromptSubmissionFactory?.Invoke(prompt, ct) ?? CliPromptSubmission.CreateCompleted();
        public Task CancelTurnAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RespondToInteractionAsync(string requestId, string optionId, CancellationToken ct = default) => Task.CompletedTask;

        public void Dispose()
        {
            _ = Exited;
            _ = Failed;
            _ = RuntimeStatusChanged;
            _ = InteractionRequested;
            Process.Dispose();
        }
    }
}
