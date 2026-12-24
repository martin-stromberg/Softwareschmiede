using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.Infrastructure;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Terminal;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Unit-Tests für die hochlevelige ACP-Session und ihr normalisiertes Ereignisprotokoll.</summary>
public sealed class AcpSessionTests
{
    /// <summary>Prompt-Turns müssen session/update-Notifications geordnet auf typisierte Ereignisse abbilden.</summary>
    [Fact]
    public async Task PromptTurn_UpdateNotificationsMapToEvents()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Implementiere den Test", TestContext.Current.CancellationToken).TurnCompletion;

        agent.LastPrompt.Should().Be("Implementiere den Test");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.AgentMessage && e.Text == "Fake-Antwort");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.ToolCall && e.ToolCallId == "tool-1" && e.Status == "running");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.ToolCall && e.ToolCallId == "tool-1" && e.Status == "completed");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.Plan && e.PlanEntries!.Single().Content == "Fake-Plan");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.Notice && e.Text!.Contains("Antwortschritt ist abgeschlossen"));
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput);
    }

    /// <summary>Mit Interaction-Subscriber ist die Session beaufsichtigt: Dieselbe Berechtigungsanfrage
    /// darf nicht automatisch beantwortet werden, sondern muss als ausstehendes Protokoll-Objekt sichtbar
    /// bleiben und erst manuell mit korreliertem selected-Outcome abschließbar sein.</summary>
    [Fact]
    public async Task RequestPermission_AttendedSubscriber_StaysPendingUntilManualResponse()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        MarkAttended(session);

        var promptTask = session.SendPromptAsync("Bitte ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);

        var interaction = session.PendingInteraction!;
        interaction.Title.Should().Be("Fake-Berechtigung");
        interaction.Options.Select(o => o.OptionId).Should().Equal("allow_once", "reject_once");
        agent.PermissionOutcomeJson.Should().BeNull("ein beaufsichtigter Request darf vor der manuellen Entscheidung kein Outcome erhalten");

        await session.RespondToInteractionAsync(interaction.RequestId, "allow_once", TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);

        agent.PermissionOutcomeJson.Should().Contain("\"selected\"");
        agent.PermissionOutcomeJson.Should().Contain("allow_once");
        interaction.IsAnswered.Should().BeTrue();
        session.PendingInteraction.Should().BeNull();
    }

    /// <summary>Ohne Interaction-Subscriber ist die Session unbeaufsichtigt: Die hostseitige
    /// Auto-Antwort muss jede wiederholte Berechtigungsanfrage einzeln mit der sichersten
    /// Gewähren-Option abschließen und entscheidungsreich auditieren.</summary>
    [Fact]
    public async Task RequestPermission_Unattended_RepeatedRequests_AutoGrantAndAudit()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.PermissionRequestCount = 2;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        var promptTask = session.SendPromptAsync("Bitte wiederholt ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);

        agent.PermissionOutcomeJson.Should().Contain("\"selected\"");
        agent.PermissionOutcomeJson.Should().Contain("allow_once");
        session.PendingInteractions.Should().BeEmpty();
        var audits = session.EventLog
            .Where(e => e.Kind == AcpSessionEventKind.Notice && e.Text?.Contains("automatisch erteilt", StringComparison.Ordinal) == true)
            .ToArray();
        audits.Should().HaveCount(2, "jede Berechtigungsanfrage muss einzeln und wiederholbar automatisch beantwortet werden");
        audits.Should().OnlyContain(e => e.Text!.Contains("Einmal erlauben", StringComparison.Ordinal));
        audits.All(IsGrantedAllowOnceAudit).Should().BeTrue("jeder automatische Gewähreintrag muss die maschinell lesbare Entscheidung tragen");
    }

    /// <summary>Die Auto-Auswahl muss allow_once auch dann vorziehen, wenn der Agent zuerst eine
    /// breitere allow_always-Option anbietet. Entscheidend ist der maschinelle Vertragswert,
    /// nicht der lokalisierte Anzeigename.</summary>
    [Fact]
    public async Task RequestPermission_Unattended_PrefersAllowOnceOverAllowAlways()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.PermissionOptions =
        [
            new { optionId = "allow_always", name = "Immer erlauben", kind = "allow_always" },
            new { optionId = "scoped_once", name = "Nur diesen Aufruf erlauben", kind = "allow_once" },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Bitte priorisiert ausführen", TestContext.Current.CancellationToken).TurnCompletion
            .WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);

        agent.PermissionOutcomeJson.Should().Contain("scoped_once");
        agent.PermissionOutcomeJson.Should().NotContain("allow_always");
        session.EventLog.Should().Contain(e =>
            e.Kind == AcpSessionEventKind.Notice &&
            e.Text!.Contains("automatisch erteilt", StringComparison.Ordinal) &&
            e.Text.Contains("Nur diesen Aufruf erlauben", StringComparison.Ordinal));
    }

    /// <summary>Ist keine allow_once-Option verfügbar, muss eine anderweitig eindeutig erkennbare
    /// Allow-Option in angebotener Reihenfolge verwendet werden — hier bewusst über die OptionId,
    /// wenn das optionale Kind-Feld fehlt.</summary>
    [Fact]
    public async Task RequestPermission_Unattended_UsesAllowAlwaysWhenNoAllowOnceExists()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.PermissionOptions =
        [
            new { optionId = "reject_once", name = "Ablehnen", kind = "reject_once" },
            new { optionId = "allow_always", name = "Immer erlauben", kind = (string?)null },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Bitte dauerhaft erlauben", TestContext.Current.CancellationToken).TurnCompletion
            .WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);

        agent.PermissionOutcomeJson.Should().Contain("\"selected\"");
        agent.PermissionOutcomeJson.Should().Contain("allow_always");
    }

    /// <summary>Ohne erkennbare Gewähren-Option darf der Host keine Berechtigung erfinden:
    /// Die Anfrage wird fail-closed mit dem protokollischen cancelled-Outcome abgeschlossen
    /// und diese negative Entscheidung auditierbar gemacht.</summary>
    [Fact]
    public async Task RequestPermission_Unattended_WithoutAllowOption_AutoCancelsAndAudits()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.PermissionOptions =
        [
            new { optionId = "reject_once", name = "Ablehnen", kind = "reject_once" },
            new { optionId = "details", name = "Details anzeigen", kind = "other" },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Bitte unsicher ausführen", TestContext.Current.CancellationToken).TurnCompletion
            .WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);

        agent.PermissionOutcomeJson.Should().Contain("\"cancelled\"");
        agent.PermissionOutcomeJson.Should().NotContain("\"selected\"");
        session.PendingInteractions.Should().BeEmpty();
        var audit = session.EventLog.Should().ContainSingle(e =>
            e.Kind == AcpSessionEventKind.Notice &&
            e.Text!.Contains("automatisch abgebrochen", StringComparison.Ordinal)).Subject;
        audit.Text.Should().Contain("keine Gewähren-Option");
        audit.RawPayload.GetProperty("decision").GetString().Should().Be("cancelled");
        audit.RawPayload.GetProperty("reason").GetString().Should().Be("unattended_session");
    }

    /// <summary>Nach einer beantworteten Permission läuft derselbe Turn weiter: Der Status muss
    /// von WaitingForInput wieder auf Running wechseln und erst am Turn-Ende erneut WaitingForInput werden.</summary>
    [Fact]
    public async Task RequestPermission_StatusCyclesWaitingRunningWaiting()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        // Der Turn bleibt nach der Permission-Antwort geöffnet, damit der Running-Zwischenzustand
        // deterministisch (statt innerhalb eines In-Memory-Roundtrip-Fensters) beobachtbar ist.
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        MarkAttended(session);
        var statuses = new List<CliRuntimeStatus>();
        session.RuntimeStatusChanged += (_, args) =>
        {
            lock (statuses)
                statuses.Add(args.Status);
        };

        var promptTask = session.SendPromptAsync("Bitte ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null && session.RuntimeStatus == CliRuntimeStatus.WaitingForInput);
        await session.RespondToInteractionAsync(session.PendingInteraction!.RequestId, "allow_once", TestContext.Current.CancellationToken);

        session.RuntimeStatus.Should().Be(CliRuntimeStatus.Running);
        await session.CancelTurnAsync(TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput);
        lock (statuses)
        {
            statuses.Should().ContainInOrder(CliRuntimeStatus.Running, CliRuntimeStatus.WaitingForInput, CliRuntimeStatus.Running, CliRuntimeStatus.WaitingForInput);
        }
    }

    /// <summary>Eine unbekannte optionId ist ein Programmierfehler des Aufrufers und wird als
    /// ArgumentException sichtbar statt stillschweigend eine Berechtigung zu erteilen oder zu cancellen.</summary>
    [Fact]
    public async Task RespondToInteraction_UnknownOption_ThrowsAndKeepsPermissionOpen()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        MarkAttended(session);

        var promptTask = session.SendPromptAsync("Bitte ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        var interaction = session.PendingInteraction!;

        var act = () => session.RespondToInteractionAsync(interaction.RequestId, "nicht-angeboten", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*nicht-angeboten*");
        session.PendingInteraction.Should().NotBeNull("eine ungültige Antwort darf die offene Anfrage nicht verlieren");
        agent.PermissionOutcomeJson.Should().BeNull();

        await session.RespondToInteractionAsync(interaction.RequestId, "allow_once", TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
    }

    /// <summary>Tool-Call-Statusübergänge müssen als getrennte, korrelierte Ereignisse erhalten bleiben.</summary>
    [Fact]
    public async Task ToolCall_StatusTransitions_AreRecorded()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new { sessionUpdate = "tool_call", toolCallId = "tool-x", title = "Datei schreiben", status = "pending" },
            new { sessionUpdate = "tool_call_update", toolCallId = "tool-x", status = "running" },
            new { sessionUpdate = "tool_call_update", toolCallId = "tool-x", status = "completed" },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Toolstatus testen", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Where(e => e.Kind == AcpSessionEventKind.ToolCall && e.ToolCallId == "tool-x")
            .Select(e => e.Status).Should().Equal("pending", "running", "completed");
    }

    /// <summary>Plan-Updates müssen mit Inhalt, Priorität und Status in das normalisierte Ereignisprotokoll übernommen werden.</summary>
    [Fact]
    public async Task PlanUpdate_MapsEntries()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new
            {
                sessionUpdate = "plan",
                entries = new object[]
                {
                    new { content = "Schritt eins", priority = "high", status = "pending" },
                    new { content = "Schritt zwei", priority = "medium", status = "in_progress" },
                },
            },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Plane", TestContext.Current.CancellationToken).TurnCompletion;

        var plan = session.EventLog.Should().ContainSingle(e => e.Kind == AcpSessionEventKind.Plan).Subject;
        plan.PlanEntries.Should().HaveCount(2);
        plan.PlanEntries![0].Content.Should().Be("Schritt eins");
        plan.PlanEntries[0].Priority.Should().Be("high");
        plan.PlanEntries[1].Status.Should().Be("in_progress");
    }

    /// <summary>Bei Session-Ende müssen offene Berechtigungen mit einem cancelled-Outcome abgeschlossen werden.</summary>
    [Fact]
    public async Task PendingPermission_SessionEnd_CompletesCancelledOutcome()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var process = StartLongRunningProcess();
        using var session = new AcpSession(process, connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);
        MarkAttended(session);

        var promptTask = session.SendPromptAsync("Bitte ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        var interaction = session.PendingInteraction!;

        process.Kill(entireProcessTree: true);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);

        agent.PermissionOutcomeJson.Should().Contain("cancelled");
        interaction.IsAnswered.Should().BeTrue();
        interaction.AnsweredOptionId.Should().Be("cancelled");
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
    }

    /// <summary>CancelTurnAsync muss session/cancel senden; ein cancelled-Stop beendet den Turn wieder eingabebereit.</summary>
    [Fact]
    public async Task Cancel_SendsSessionCancel()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        var promptTask = session.SendPromptAsync("Lang laufender Turn", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => agent.Methods.Contains("session/prompt") && agent.IsPromptHeld && session.RuntimeStatus == CliRuntimeStatus.Running);

        await session.CancelTurnAsync(TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        agent.Methods.Should().Contain("session/cancel");
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput);
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.Notice && e.Text == "Der Antwortschritt wurde abgebrochen.");
    }

    /// <summary>Der reguläre end_turn-Stop muss den Status wieder auf WaitingForInput zurücksetzen.</summary>
    [Fact]
    public async Task StopReason_EndTurn_SetsReady()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.StopReason = "end_turn";
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        var statuses = new List<CliRuntimeStatus>();
        session.RuntimeStatusChanged += (_, args) => statuses.Add(args.Status);

        await session.SendPromptAsync("Fertig werden", TestContext.Current.CancellationToken).TurnCompletion;

        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput);
        statuses.Should().Contain(CliRuntimeStatus.Running);
        statuses.Last().Should().Be(CliRuntimeStatus.WaitingForInput);
        session.EventLog.Should().Contain(e => e.Text == "Der Antwortschritt ist abgeschlossen.");
    }

    /// <summary>Das Ende des Agentenprozesses muss ExitCode, Exited-Event und inaktiven Laufzeitstatus liefern.</summary>
    [Fact]
    public async Task ProcessExit_RaisesExited()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var process = StartShortLivedProcess();
        using var session = new AcpSession(process, connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);
        var exited = new List<int?>();
        session.Exited += (_, args) => exited.Add(args.ExitCode);

        await WaitUntilAsync(() => exited.Count == 1);

        exited[0].Should().Be(7);
        session.ExitCode.Should().Be(7);
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.Inactive);
    }

    /// <summary>Das budgetierte Eventlog muss für eine spätere UI-Neuanbindung vollständig und geordnet bleiben.</summary>
    [Fact]
    public async Task EventLog_ReplaysForReattach()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Verlauf erzeugen", TestContext.Current.CancellationToken).TurnCompletion;
        var replay = session.EventLog;

        replay.Should().NotBeEmpty();
        replay.Select(e => e.Sequence).Should().BeInAscendingOrder();
        replay.Should().Contain(e => e.Kind == AcpSessionEventKind.AgentMessage);
        replay.Should().Contain(e => e.Kind == AcpSessionEventKind.ToolCall);
        replay.Should().Contain(e => e.Kind == AcpSessionEventKind.Plan);
    }

    /// <summary>Bei zwei überlappenden Berechtigungsanfragen darf die erste Antwort den Status noch nicht
    /// auf Running kippen lassen — die zweite Anfrage wartet weiterhin auf eine Eingabe. Erst die letzte
    /// Antwort setzt den laufenden Turn wieder in Running.</summary>
    [Fact]
    public async Task RequestPermission_Overlapping_StatusStaysWaitingUntilLastAnswer()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.PermissionRequestCount = 2;
        // Der Turn bleibt nach den Permission-Antworten geöffnet, damit die Zwischenzustände
        // deterministisch (statt innerhalb eines In-Memory-Roundtrip-Fensters) beobachtbar sind.
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        MarkAttended(session);

        var promptTask = session.SendPromptAsync("Zwei Berechtigungen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteractions.Count == 2);
        var first = session.PendingInteractions[0];
        var second = session.PendingInteractions[1];

        await session.RespondToInteractionAsync(first.RequestId, "allow_once", TestContext.Current.CancellationToken);

        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput,
            "die zweite Berechtigungsanfrage wartet weiterhin auf eine Antwort — die Session ist nicht frei laufend");

        await session.RespondToInteractionAsync(second.RequestId, "allow_once", TestContext.Current.CancellationToken);

        session.RuntimeStatus.Should().Be(CliRuntimeStatus.Running,
            "nach der letzten offenen Antwort arbeitet derselbe Turn regulär weiter");
        await session.CancelTurnAsync(TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput);
    }

    /// <summary>Endet die Aufsicht (letzter Interaction-Subscriber entfernt), während eine
    /// Berechtigungsanfrage noch pendelt, muss die Session diese mit derselben Policy nachbeantworten —
    /// sonst verhungert der bereits eingegangene Request, obwohl die Session ab dann unbeaufsichtigt ist.
    /// Der Audit-Eintrag muss den Grund „Aufsicht beendet ohne Antwort" erkennbar machen.</summary>
    [Fact]
    public async Task RequestPermission_LastSubscriberRemoved_AutoAnswersPendingAndAudits()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        void AttendedSubscriber(AcpPendingInteraction _) { }
        session.InteractionRequested += AttendedSubscriber;

        var promptTask = session.SendPromptAsync("Bitte ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        agent.PermissionOutcomeJson.Should().BeNull("solange die Aufsicht besteht, darf nicht automatisch geantwortet werden");

        session.InteractionRequested -= AttendedSubscriber;

        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);
        agent.PermissionOutcomeJson.Should().Contain("\"selected\"");
        agent.PermissionOutcomeJson.Should().Contain("allow_once");
        session.PendingInteractions.Should().BeEmpty();
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput,
            "der Turn läuft nach der Nachbeantwortung regulär zu Ende — die Session verhungert nicht");
        var audit = session.EventLog.Should().ContainSingle(e =>
                e.Kind == AcpSessionEventKind.Notice && e.Text!.Contains("automatisch erteilt", StringComparison.Ordinal))
            .Subject;
        audit.Text.Should().Contain("Aufsicht beendet ohne Antwort");
        audit.RawPayload.TryGetProperty("reason", out var reason).Should().BeTrue();
        reason.GetString().Should().Be("supervision_ended");
    }

    /// <summary>Wird der letzte Subscriber entfernt, ohne dass Interaktionen pendeln, darf die
    /// Nachbeantwortungs-Logik weder Ereignisse erzeugen noch den Zustand verändern.</summary>
    [Fact]
    public async Task InteractionSubscriberRemoved_WithoutPendingInteractions_NothingHappens()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        void AttendedSubscriber(AcpPendingInteraction _) { }
        session.InteractionRequested += AttendedSubscriber;

        await session.SendPromptAsync("Ohne Berechtigung", TestContext.Current.CancellationToken).TurnCompletion;
        var eventCountBefore = session.EventLog.Count;
        var statusBefore = session.RuntimeStatus;

        session.InteractionRequested -= AttendedSubscriber;

        session.EventLog.Count.Should().Be(eventCountBefore, "ohne pendelnde Interaktionen darf nichts nachbeantwortet oder auditiert werden");
        session.EventLog.Should().NotContain(e => IsAutoPermissionAudit(e));
        session.RuntimeStatus.Should().Be(statusBefore);
    }

    /// <summary>Der Doppelbeantwortungs-Schutz gilt auch für die Nachbeantwortung: Ist die pendelnde
    /// Anfrage vor dem Entfernen des Subscribers bereits manuell beantwortet, darf das Entfernen weder
    /// fehlschlagen noch eine zweite automatische Antwort oder einen zweiten Audit-Eintrag erzeugen.</summary>
    [Fact]
    public async Task RequestPermission_SubscriberRemovedAfterManualAnswer_NoDoubleAnswer()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        void AttendedSubscriber(AcpPendingInteraction _) { }
        session.InteractionRequested += AttendedSubscriber;

        var promptTask = session.SendPromptAsync("Bitte ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        await session.RespondToInteractionAsync(session.PendingInteraction!.RequestId, "allow_once", TestContext.Current.CancellationToken);

        var remove = () => session.InteractionRequested -= AttendedSubscriber;
        remove.Should().NotThrow("die Nachbeantwortung muss bereits beantwortete Anfragen überspringen");
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        session.EventLog.Should().NotContain(e => e.Text != null && e.Text.Contains("automatisch", StringComparison.Ordinal),
            "eine manuell beantwortete Anfrage darf nicht nachträglich automatisch auditiert werden");
        agent.PermissionOutcomeJson.Should().Contain("\"selected\"");
        agent.PermissionOutcomeJson.Should().Contain("allow_once");
    }

    /// <summary>Ein werfender InteractionRequested-Subscriber darf weder nachfolgende Subscriber noch die
    /// korrelierte JSON-RPC-Antwort an den Agenten blockieren — sonst hängt die Session unerklärlich.</summary>
    [Fact]
    public async Task InteractionRequested_ThrowingSubscriber_IsIsolated()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        var received = new List<string>();
        session.InteractionRequested += _ => throw new InvalidOperationException("UI-Subscriber-Fehler");
        session.InteractionRequested += interaction => received.Add(interaction.RequestId);

        var promptTask = session.SendPromptAsync("Bitte ausführen", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);

        received.Should().HaveCount(1, "der zweite Subscriber muss trotz des werfenden ersten die Anfrage erhalten");

        await session.RespondToInteractionAsync(session.PendingInteraction!.RequestId, "allow_once", TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.PermissionOutcomeJson is not null);
        agent.PermissionOutcomeJson.Should().Contain("\"selected\"",
            "die korrelierte Antwort muss den Agenten trotz Subscriber-Ausnahme erreichen");
    }

    /// <summary>Ein werfender SessionUpdate-Subscriber darf weder das Ereignisprotokoll noch andere
    /// Subscriber oder die weitere Protokollverarbeitung beeinträchtigen.</summary>
    [Fact]
    public async Task SessionUpdate_ThrowingSubscriber_IsIsolated()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        var receivedCount = 0;
        session.SessionUpdate += _ => throw new InvalidOperationException("UI-Subscriber-Fehler");
        session.SessionUpdate += _ => Interlocked.Increment(ref receivedCount);

        await session.SendPromptAsync("Updates testen", TestContext.Current.CancellationToken).TurnCompletion;

        receivedCount.Should().BeGreaterThan(0, "der zweite Subscriber muss trotz des werfenden ersten Ereignisse erhalten");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.AgentMessage && e.Text == "Fake-Antwort");
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.WaitingForInput);
    }

    /// <summary>Ein werfender Exited-Subscriber darf die Benachrichtigung weiterer Subscriber nicht verhindern.</summary>
    [Fact]
    public async Task Exited_ThrowingSubscriber_IsIsolated()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var process = StartShortLivedProcess();
        using var session = new AcpSession(process, connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);
        var exitedCount = 0;
        session.Exited += (_, _) => throw new InvalidOperationException("UI-Subscriber-Fehler");
        session.Exited += (_, _) => Interlocked.Increment(ref exitedCount);

        await WaitUntilAsync(() => exitedCount == 1);

        session.ExitCode.Should().Be(7);
    }

    private static bool IsAutoPermissionAudit(AcpSessionEvent sessionEvent)
        => sessionEvent.RawPayload.ValueKind == System.Text.Json.JsonValueKind.Object
            && sessionEvent.RawPayload.TryGetProperty("type", out var type)
            && type.GetString() == "permission_auto_response";

    private static bool IsGrantedAllowOnceAudit(AcpSessionEvent sessionEvent)
        => sessionEvent.RawPayload.TryGetProperty("type", out var type) && type.GetString() == "permission_auto_response"
            && sessionEvent.RawPayload.TryGetProperty("reason", out var reason) && reason.GetString() == "unattended_session"
            && sessionEvent.RawPayload.TryGetProperty("decision", out var decision) && decision.GetString() == "granted"
            && sessionEvent.RawPayload.TryGetProperty("optionId", out var optionId) && optionId.GetString() == "allow_once";

    /// <summary>Markiert eine Testsitzung als beaufsichtigt, ohne die Interaktion fachlich zu beantworten.
    /// Damit bleibt der etablierte manuelle Antwortpfad von der Auto-Beantwortung unbeaufsichtigter
    /// Sessions eindeutig getrennt.</summary>
    private static void MarkAttended(AcpSession session) => session.InteractionRequested += _ => { };

    private static AcpSession CreateSession(AcpJsonRpcConnection connection)
        => new(new Process(), connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);

    private static Process StartShortLivedProcess()
        => Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c exit 7",
            CreateNoWindow = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("Testprozess konnte nicht gestartet werden.");

    private static Process StartLongRunningProcess()
        => Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c ping 127.0.0.1 -n 60",
            CreateNoWindow = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("Testprozess konnte nicht gestartet werden.");

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        condition().Should().BeTrue("der erwartete ACP-Zustand muss innerhalb des Zeitlimits erreicht werden");
    }
}
