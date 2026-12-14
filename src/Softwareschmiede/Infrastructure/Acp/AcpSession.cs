using System.Diagnostics;
using System.Text.Json;
using Softwareschmiede.Infrastructure.Acp.Protocol;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Infrastructure.Acp;

/// <summary><see cref="IAcpSession"/>-Implementierung über eine <see cref="AcpJsonRpcConnection"/>:
/// mappt <c>session/update</c>-Notifications auf das geordnete Ereignisprotokoll, verwaltet den
/// Laufzeitstatus und beantwortet eingehende Berechtigungsanfragen als korrelierte JSON-RPC-Results.</summary>
public sealed class AcpSession : IAcpSession
{
    private const int MaxEventLogEntries = 4096;
    private readonly AcpJsonRpcConnection _connection;
    private readonly AcpTranscriptRecorder? _transcriptRecorder;
    private readonly TimeProvider _timeProvider;
    private readonly object _sync = new();
    private readonly List<AcpSessionEvent> _events = [];
    private readonly Dictionary<string, PendingPermission> _pendingPermissions = new(StringComparer.Ordinal);
    private readonly List<string> _pendingPermissionOrder = [];
    private long _nextSequence;
    private string? _pendingUserEcho;
    private CliRuntimeStatus _runtimeStatus = CliRuntimeStatus.WaitingForInput;
    private bool _turnInFlight;
    private bool _disposed;
    private bool _exitedRaised;
    private bool _failureRaised;
    private int? _exitCode;
    private TerminalSessionFailedEventArgs? _failure;

    /// <summary>Erstellt eine neue ACP-Session nach erfolgreichem <c>session/new</c> oder <c>session/load</c>.</summary>
    /// <param name="process">Der verwaltete Agentenprozess.</param>
    /// <param name="connection">Die JSON-RPC-Verbindung zum Agenten.</param>
    /// <param name="sessionId">Die ausgehandelte ACP-Session-ID.</param>
    /// <param name="agentName">Agentenname aus dem Handshake.</param>
    /// <param name="agentVersion">Agentenversion aus dem Handshake.</param>
    /// <param name="protocolVersion">Ausgehandelte Protokollversion.</param>
    /// <param name="transcriptRecorder">Optionaler Transkript-Recorder, der bei Sessionende abgeschlossen wird.</param>
    /// <param name="timeProvider">Zeitquelle für Ereignisstempel.</param>
    public AcpSession(
        Process process,
        AcpJsonRpcConnection connection,
        string sessionId,
        string? agentName,
        string? agentVersion,
        int protocolVersion,
        AcpTranscriptRecorder? transcriptRecorder = null,
        TimeProvider? timeProvider = null)
    {
        Process = process;
        _connection = connection;
        SessionId = sessionId;
        AgentName = agentName;
        AgentVersion = agentVersion;
        ProtocolVersion = protocolVersion;
        _transcriptRecorder = transcriptRecorder;
        _timeProvider = timeProvider ?? TimeProvider.System;

        _connection.NotificationReceived += OnNotification;
        _connection.ProtocolError += OnProtocolError;
        _connection.ConnectionClosed += OnConnectionClosed;
        _connection.IncomingRequestHandler = HandleIncomingRequestAsync;

        try
        {
            Process.EnableRaisingEvents = true;
            Process.Exited += OnProcessExited;
            if (Process.HasExited)
                MarkExited(TryGetExitCode());
        }
        catch (InvalidOperationException)
        {
            // Ein nicht-assoziiertes Test-Process-Objekt hat keinen beobachtbaren Exit; die Session
            // bleibt in diesem Fall rein streambasiert.
        }
    }

    /// <inheritdoc/>
    public Process Process { get; }

    /// <inheritdoc/>
    public string SessionId { get; }

    /// <inheritdoc/>
    public string? AgentName { get; }

    /// <inheritdoc/>
    public string? AgentVersion { get; }

    /// <inheritdoc/>
    public int ProtocolVersion { get; }

    /// <inheritdoc/>
    public CliRuntimeStatus RuntimeStatus { get { lock (_sync) return _runtimeStatus; } }

    /// <inheritdoc/>
    public int? ExitCode { get { lock (_sync) return _exitCode; } private set { lock (_sync) _exitCode = value; } }

    /// <inheritdoc/>
    public TerminalSessionFailedEventArgs? Failure { get { lock (_sync) return _failure; } private set { lock (_sync) _failure = value; } }

    /// <inheritdoc/>
    public event EventHandler<TerminalSessionExitedEventArgs>? Exited;

    /// <inheritdoc/>
    public event EventHandler<TerminalSessionFailedEventArgs>? Failed;

    /// <inheritdoc/>
    public event EventHandler<CliRuntimeStatusChangedEventArgs>? RuntimeStatusChanged;

    /// <inheritdoc/>
    public event Action<AcpSessionEvent>? SessionUpdate;

    /// <inheritdoc/>
    public event Action<AcpPendingInteraction>? InteractionRequested;

    /// <inheritdoc/>
    public IReadOnlyList<AcpSessionEvent> EventLog
    {
        get { lock (_sync) return _events.ToArray(); }
    }

    /// <inheritdoc/>
    public IReadOnlyList<AcpPendingInteraction> PendingInteractions
    {
        get
        {
            lock (_sync)
            {
                return _pendingPermissionOrder
                    .Select(id => _pendingPermissions.TryGetValue(id, out var pending) ? pending.Interaction : null)
                    .Where(interaction => interaction is not null && !interaction.IsAnswered)
                    .Cast<AcpPendingInteraction>()
                    .ToArray();
            }
        }
    }

    /// <inheritdoc/>
    public AcpPendingInteraction? PendingInteraction
    {
        get
        {
            lock (_sync)
            {
                foreach (var requestId in _pendingPermissionOrder)
                {
                    if (_pendingPermissions.TryGetValue(requestId, out var pending) && !pending.Interaction.IsAnswered)
                        return pending.Interaction;
                }
                return null;
            }
        }
    }

    /// <inheritdoc/>
    /// <summary>Überträgt den Prompt technisch in die ACP-Session und kehrt danach zurück. Das
    /// protokollbedingt erst mit der <c>stopReason</c> endende Turn-Ende wird intern weiterverfolgt;
    /// im Gegensatz zu <see cref="SendPromptAsync"/> ist diese Methode damit kein synchroner
    /// Remote-Procedure-Call über die gesamte Agentenbearbeitung.</summary>
    public async Task WritePromptAsync(string prompt, CancellationToken ct)
    {
        StartPromptTurn(prompt);
        Task<JsonElement> response;
        try
        {
            response = (await _connection.SubmitRequestAsync(
                "session/prompt",
                AcpProtocol.SessionPromptParams(SessionId, prompt),
                ct).ConfigureAwait(false)).Response;
        }
        catch
        {
            EndPromptTurn(promptResponseReceived: false);
            throw;
        }

        _ = ObserveSubmittedPromptTurnAsync(response);
    }

    /// <inheritdoc/>
    public async Task SendPromptAsync(string prompt, CancellationToken ct = default)
    {
        StartPromptTurn(prompt);
        var promptResponseReceived = false;
        try
        {
            var result = await _connection.SendRequestAsync(
                "session/prompt",
                AcpProtocol.SessionPromptParams(SessionId, prompt),
                ct).ConfigureAwait(false);
            promptResponseReceived = true;
            AppendPromptStopNotice(result);
        }
        finally
        {
            EndPromptTurn(promptResponseReceived);
        }
    }

    /// <summary>Validiert den Prompt, markiert den Turn als laufend und protokolliert das lokale
    /// Benutzer-Echo. Diese Schritte gehören zur synchronen Vorphase beider Prompt-APIs.</summary>
    private void StartPromptTurn(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            throw new ArgumentException("Der ACP-Prompt darf nicht leer sein.", nameof(prompt));
        ObjectDisposedException.ThrowIf(_disposed, this);

        CliRuntimeStatusChangedEventArgs? statusChanged;
        lock (_sync)
        {
            _turnInFlight = true;
            statusChanged = SetRuntimeStatusLocked(CliRuntimeStatus.Running);
        }
        RaiseRuntimeStatusChanged(statusChanged);

        // Lokales Echo: Das ACP-Protokoll sieht zwar user_message_chunk-Echos des Agenten vor,
        // viele Agenten (u. a. die Devin CLI) senden sie jedoch nicht. Damit der eigene Prompt
        // im Verlauf sichtbar bleibt, wird er hier clientseitig protokolliert; ein dann doch
        // eintreffendes Agenten-Echo wird über den Präfix-Abgleich in TryConsumeUserEcho verschluckt.
        lock (_sync)
            _pendingUserEcho = prompt;
        AppendEvent(new AcpSessionEvent
        {
            Kind = AcpSessionEventKind.UserMessage,
            Text = prompt,
        });
    }

    /// <summary>Verfolgt einen bereits vollständig übertragenen Prompt bis zur späten JSON-RPC-Response.
    /// Die Methode ist die beobachtende Hintergrundfortsetzung von <see cref="WritePromptAsync"/>:
    /// Sie darf selbst nie fehlerhaft enden, damit kein Agentenfehler unbeobachtet bleibt.</summary>
    private async Task ObserveSubmittedPromptTurnAsync(Task<JsonElement> response)
    {
        var promptResponseReceived = false;
        try
        {
            var result = await response.ConfigureAwait(false);
            promptResponseReceived = true;
            AppendPromptStopNotice(result);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // Beim Session-Dispose werden ausstehende Responses abgebrochen; das ist ein erwarteter
            // Shutdown und kein zusätzlich meldepflichtiger Agentenfehler.
        }
        catch (Exception ex)
        {
            AppendEvent(new AcpSessionEvent
            {
                Kind = AcpSessionEventKind.Error,
                Text = $"Der Antwortschritt konnte nicht abgeschlossen werden: {ex.Message}",
                RawPayload = default,
            });
        }
        finally
        {
            EndPromptTurn(promptResponseReceived);
        }
    }

    private void AppendPromptStopNotice(JsonElement result)
    {
        AcpProtocol.TryDeserialize<AcpSessionPromptResult>(result, out var promptResult);
        var stopReason = promptResult?.StopReason;
        AppendEvent(new AcpSessionEvent
        {
            Kind = AcpSessionEventKind.Notice,
            Text = TranslateStopReason(stopReason),
            RawPayload = result.ValueKind == JsonValueKind.Undefined ? default : result,
        });
    }

    /// <summary>Beendet die buchhalterische Turn-Phase nach Response, Fehler oder abgebrochenem Versand.</summary>
    private void EndPromptTurn(bool promptResponseReceived)
    {
        CliRuntimeStatusChangedEventArgs? finallyStatusChanged;
        lock (_sync)
        {
            _turnInFlight = false;
            // Berechtigungsanfragen sind an ihren Agenten-Turn gebunden. Endet der Turn ohne
            // Antwort auf eine noch offene Anfrage (z. B. bei überlappenden oder vom Agenten
            // verworfenen Tool-Aufrufen), ist sie protokollisch veraltet und darf die Sitzung
            // nicht dauerhaft als eingabewartend/blockiert markieren.
            var cancelledPendingInteractions = promptResponseReceived && CancelPendingInteractionsLocked();
            finallyStatusChanged = ExitCode.HasValue ? null : SetRuntimeStatusLocked(CliRuntimeStatus.WaitingForInput);
            if (cancelledPendingInteractions && finallyStatusChanged is null && !ExitCode.HasValue)
            {
                // Der numerische Laufzeitstatus war durch die Permission bereits WaitingForInput,
                // ändert sich also nicht. Die effektive Eingabebereitschaft ändert sich aber sehr
                // wohl: Die zuvor blockierende Interaktion ist mit dem Turn-Ende entfallen. Das
                // Ereignis dient hier als erneutes Bewertungssignal für Ready-/Busy-Beobachter.
                finallyStatusChanged = new CliRuntimeStatusChangedEventArgs(CliRuntimeStatus.WaitingForInput);
            }
        }
        RaiseRuntimeStatusChanged(finallyStatusChanged);
    }

    /// <inheritdoc/>
    public Task CancelTurnAsync(CancellationToken ct = default)
        => _connection.SendNotificationAsync("session/cancel", AcpProtocol.SessionCancelParams(SessionId), ct);

    /// <inheritdoc/>
    public async Task RespondToInteractionAsync(string requestId, string optionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        PendingPermission? pending;
        CliRuntimeStatusChangedEventArgs? statusChanged = null;
        lock (_sync)
        {
            if (!_pendingPermissions.TryGetValue(requestId, out pending) || pending.Interaction.IsAnswered)
                throw new InvalidOperationException($"Die ACP-Interaktionsanfrage '{requestId}' ist nicht ausstehend.");
            if (!string.Equals(optionId, "cancelled", StringComparison.Ordinal) &&
                pending.Interaction.Options.All(option => !string.Equals(option.OptionId, optionId, StringComparison.Ordinal)))
            {
                throw new ArgumentException(
                    $"Die Option '{optionId}' gehört nicht zu den vom Agenten angebotenen Berechtigungsoptionen.",
                    nameof(optionId));
            }

            pending.Interaction.IsAnswered = true;
            pending.Interaction.AnsweredOptionId = optionId;
            _pendingPermissions.Remove(requestId);
            _pendingPermissionOrder.Remove(requestId);

            // Während der Permission ist der sichtbare Zustand WaitingForInput. Sobald die Antwort
            // korreliert wurde, arbeitet derselbe Turn regulär weiter; bis zur finalen
            // session/prompt-Response ist der effektive Laufzeitstatus deshalb wieder Running.
            // Ausnahme: Weitere überlappende Berechtigungsanfragen sind noch unbeantwortet — dann
            // wartet die Sitzung weiterhin auf eine Eingabe und der Status darf nicht auf Running kippen.
            if (_turnInFlight && !ExitCode.HasValue && _pendingPermissions.Count == 0)
                statusChanged = SetRuntimeStatusLocked(CliRuntimeStatus.Running);
        }

        RaiseRuntimeStatusChanged(statusChanged);
        var outcome = string.Equals(optionId, "cancelled", StringComparison.Ordinal)
            ? AcpProtocol.PermissionCancelledOutcome()
            : AcpProtocol.PermissionSelectedOutcome(optionId);
        pending.Completion.TrySetResult(outcome);
        // Die Antwort wird erst wirksam, wenn der Antwortframe tatsächlich geschrieben ist — er läuft
        // auf einer Threadpool-Fortsetzung der Verbindung. Ohne diesen begrenzten Flush kann ein direkt
        // anschließendes geordnetes Session-Ende (stdin-Close im Stop-Pfad) die Antwort unter sich
        // begraben; die ordering-Zusage „Berechtigung zuerst beantwortet" wäre sonst transportseitig hohl.
        await _connection.WaitForIncomingResponseFlushAsync(requestId, TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
    }

    private Task<object?> HandleIncomingRequestAsync(string method, string requestId, JsonElement parameters, CancellationToken ct)
    {
        if (!string.Equals(method, "session/request_permission", StringComparison.Ordinal))
            throw new AcpJsonRpcException($"Methode '{method}' ist nicht implementiert.", -32601);

        var interaction = CreatePendingInteraction(requestId, parameters);
        var pending = new PendingPermission(interaction, new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously));
        CliRuntimeStatusChangedEventArgs? statusChanged;
        lock (_sync)
        {
            _pendingPermissions[requestId] = pending;
            if (!_pendingPermissionOrder.Contains(requestId))
                _pendingPermissionOrder.Add(requestId);
            statusChanged = SetRuntimeStatusLocked(CliRuntimeStatus.WaitingForInput);
        }
        RaiseRuntimeStatusChanged(statusChanged);

        AppendEvent(new AcpSessionEvent
        {
            Kind = AcpSessionEventKind.Notice,
            Text = interaction.Title is null ? "Berechtigungsanfrage eingegangen." : $"Berechtigungsanfrage: {interaction.Title}",
            ToolCallId = interaction.ToolCallId,
            RawPayload = parameters,
        });
        RaiseInteractionRequested(interaction);
        return pending.Completion.Task;
    }

    private static AcpPendingInteraction CreatePendingInteraction(string requestId, JsonElement parameters)
    {
        AcpProtocol.TryDeserialize<AcpRequestPermissionRequest>(parameters, out var request);
        var toolCallId = request?.ToolCall?.EffectiveToolCallId;
        var title = request?.ToolCall?.EffectiveTitle;
        var options = (request?.Options ?? [])
            .Where(option => !string.IsNullOrWhiteSpace(option.EffectiveId))
            .Select(option => new AcpPermissionOption(
                option.EffectiveId!,
                option.EffectiveName ?? option.EffectiveId!,
                option.Kind))
            .ToArray();

        return new AcpPendingInteraction(requestId, toolCallId, title, options, AcpProtocol.Clone(parameters));
    }

    private void OnNotification(string method, JsonElement parameters)
    {
        if (!string.Equals(method, "session/update", StringComparison.Ordinal))
        {
            // ACP-Extensions beginnen mit Unterstrich. Die Spezifikation verlangt für solche
            // unbekannten Notifications stilles Ignorieren; sie sind Diagnose-/Implementierungsdetails
            // des Agenten und kein chatfähiger Sitzungsinhalt.
            if (!method.StartsWith('_'))
            {
                AppendEvent(new AcpSessionEvent
                {
                    Kind = AcpSessionEventKind.Notice,
                    Text = "Der Agent hat eine Benachrichtigung gesendet, die diese Version nicht kennt.",
                    RawPayload = parameters,
                });
            }
            return;
        }

        var update = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("update", out var updateElement)
            ? updateElement
            : parameters;
        var kind = AcpProtocol.GetString(update, "sessionUpdate", "type") ?? string.Empty;
        switch (kind)
        {
            case "agent_message_chunk":
                if (AcpProtocol.TryDeserialize<AcpAgentMessageChunkUpdate>(update, out var agentMessage))
                    AppendTextEvent(AcpSessionEventKind.AgentMessage, update, agentMessage);
                else
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                break;
            case "agent_thought_chunk":
                if (AcpProtocol.TryDeserialize<AcpAgentThoughtChunkUpdate>(update, out var thought))
                    AppendTextEvent(AcpSessionEventKind.Thought, update, thought);
                else
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                break;
            case "user_message_chunk":
                if (AcpProtocol.TryDeserialize<AcpUserMessageChunkUpdate>(update, out var userMessage))
                {
                    if (!TryConsumeUserEcho(ExtractChunkText(userMessage) ?? string.Empty))
                        AppendTextEvent(AcpSessionEventKind.UserMessage, update, userMessage);
                }
                else
                {
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                }
                break;
            case "tool_call":
            case "tool_call_update":
                if (!AcpProtocol.TryDeserialize<AcpToolCallUpdateDto>(update, out var toolCall))
                {
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                    break;
                }
                AppendEvent(new AcpSessionEvent
                {
                    Kind = AcpSessionEventKind.ToolCall,
                    ToolCallId = toolCall!.EffectiveToolCallId,
                    Title = toolCall.EffectiveTitle,
                    Status = toolCall.Status,
                    Text = toolCall.Kind,
                    RawPayload = AcpProtocol.Clone(update),
                });
                break;
            case "plan":
                if (!AcpProtocol.TryDeserialize<AcpPlanUpdateDto>(update, out var plan))
                {
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                    break;
                }
                AppendEvent(new AcpSessionEvent
                {
                    Kind = AcpSessionEventKind.Plan,
                    PlanEntries = ParsePlanEntries(plan!),
                    RawPayload = AcpProtocol.Clone(update),
                });
                break;
            case "available_commands_update":
                if (!HasRequiredArray(update, "availableCommands"))
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                break;
            case "config_option_update":
                if (!HasRequiredArray(update, "configOptions"))
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                break;
            case "session_info_update":
                if (!HasOptionalString(update, "title") || !HasOptionalString(update, "updatedAt"))
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                break;
            case "usage_update":
                if (!HasRequiredUInt64(update, "used") || !HasRequiredUInt64(update, "size"))
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                break;
            case "current_mode_update":
                if (!AcpProtocol.TryDeserialize<AcpCurrentModeUpdateDto>(update, out var modeUpdate))
                {
                    OnProtocolError($"session/update '{kind}' hatte keine gültige typisierte ACP-Nutzlast.");
                    break;
                }
                AppendEvent(new AcpSessionEvent
                {
                    Kind = AcpSessionEventKind.Notice,
                    Text = $"Agent-Modus: {modeUpdate!.EffectiveModeId ?? "unbekannt"}",
                    RawPayload = AcpProtocol.Clone(update),
                });
                break;
            default:
                AppendEvent(new AcpSessionEvent
                {
                    Kind = AcpSessionEventKind.Notice,
                    Text = "Der Agent hat eine Sitzungsaktualisierung gesendet, die diese Version nicht kennt.",
                    RawPayload = AcpProtocol.Clone(update),
                });
                break;
        }
    }

    private static bool HasRequiredArray(JsonElement update, string propertyName)
        => update.ValueKind == JsonValueKind.Object
           && update.TryGetProperty(propertyName, out var property)
           && property.ValueKind == JsonValueKind.Array;

    private static bool HasRequiredUInt64(JsonElement update, string propertyName)
        => update.ValueKind == JsonValueKind.Object
           && update.TryGetProperty(propertyName, out var property)
           && property.ValueKind == JsonValueKind.Number
           && property.TryGetUInt64(out _);

    private static bool HasOptionalString(JsonElement update, string propertyName)
        => update.ValueKind == JsonValueKind.Object
           && (!update.TryGetProperty(propertyName, out var property)
               || property.ValueKind is JsonValueKind.String or JsonValueKind.Null);

    private static string TranslateStopReason(string? stopReason) => stopReason switch
    {
        null or "" or "end_turn" => "Der Antwortschritt ist abgeschlossen.",
        "cancelled" or "canceled" => "Der Antwortschritt wurde abgebrochen.",
        "max_tokens" => "Der Antwortschritt wurde wegen des Token-Limits beendet.",
        "refusal" => "Der Agent hat den Antwortschritt abgelehnt.",
        _ => "Der Antwortschritt wurde beendet.",
    };

    /// <summary>Verbraucht ein agentenseitiges user_message-Echo gegen das clientseitig protokollierte
    /// lokale Echo. Chunks können aufgeteilt eintreffen; solange sie eine Präfix-Folge des ausstehenden
    /// Echos bilden, werden sie verschluckt, damit der Prompt nicht doppelt im Verlauf erscheint.
    /// Bei Abweichung wird das Echo-Verhalten aufgegeben und der Chunk regulär dargestellt.</summary>
    private bool TryConsumeUserEcho(string text)
    {
        if (text.Length == 0)
            return false;

        lock (_sync)
        {
            if (_pendingUserEcho is null)
                return false;

            if (_pendingUserEcho.StartsWith(text, StringComparison.Ordinal))
            {
                _pendingUserEcho = _pendingUserEcho[text.Length..];
                if (_pendingUserEcho.Length == 0)
                    _pendingUserEcho = null;
                return true;
            }

            _pendingUserEcho = null;
            return false;
        }
    }

    private static string? ExtractChunkText<T>(T? dto)
        where T : IAcpTextChunkUpdate
    {
        string? text = dto?.Text;
        if (text is null && dto is not null && dto.Content.ValueKind != JsonValueKind.Undefined)
        {
            text = dto.Content.ValueKind == JsonValueKind.String
                ? dto.Content.GetString()
                : AcpProtocol.GetString(dto.Content, "text");
        }
        return text;
    }

    private void AppendTextEvent<T>(AcpSessionEventKind kind, JsonElement update, T? dto)
        where T : IAcpTextChunkUpdate
    {
        AppendEvent(new AcpSessionEvent
        {
            Kind = kind,
            Text = ExtractChunkText(dto) ?? string.Empty,
            RawPayload = AcpProtocol.Clone(update),
        });
    }

    private static IReadOnlyList<AcpPlanEntry> ParsePlanEntries(AcpPlanUpdateDto plan)
        => (plan.Entries ?? [])
            .Select(entry => new AcpPlanEntry(entry.EffectiveContent ?? string.Empty, entry.Priority, entry.Status))
            .ToArray();

    private void AppendEvent(AcpSessionEvent template)
    {
        AcpSessionEvent sessionEvent;
        lock (_sync)
        {
            sessionEvent = template with
            {
                Sequence = ++_nextSequence,
                TimestampUtc = _timeProvider.GetUtcNow(),
            };
            _events.Add(sessionEvent);
            if (_events.Count > MaxEventLogEntries)
                _events.RemoveRange(0, _events.Count - MaxEventLogEntries);
        }

        try
        {
            _transcriptRecorder?.OnFrame("event", sessionEvent.Kind.ToString(), sessionEvent.RawPayload.ValueKind == JsonValueKind.Undefined ? "{}" : sessionEvent.RawPayload.GetRawText());
        }
        catch (Exception)
        {
            // Der Mitschnitt ist Diagnosezusatz und darf die Session-Verarbeitung nie brechen.
        }

        RaiseSessionUpdate(sessionEvent);
    }

    private void OnProtocolError(string message)
    {
        // Ein einzelner nicht parsebarer Frame ist kein fataler Protokollbruch: Der JSON-RPC-Loop
        // kann die nächste Zeile wieder korrekt verarbeiten. Solche Frames werden als sichtbarer
        // Fehlereintrag diagnostiziert, ohne die intakte Session samt Bereitschaftszustand zu killen.
        AppendEvent(new AcpSessionEvent
        {
            Kind = AcpSessionEventKind.Error,
            Text = $"Ein einzelner ACP-Protokollrahmen konnte nicht verarbeitet werden. Die Sitzung läuft weiter. Details: {message}",
            RawPayload = default,
        });
    }

    private void OnConnectionClosed(string message)
    {
        if (HasProcessExited())
        {
            // EOF auf stdout ist beim regulären Prozessende erwartbar; der Exit-Pfad meldet den
            // Endzustand. Nur ein Verbindungsabbruch bei weiterlaufendem Agentenprozess ist fatal.
            return;
        }

        TerminalSessionFailedEventArgs failure;
        var shouldRaise = false;
        lock (_sync)
        {
            if (!_failureRaised)
            {
                _failureRaised = true;
                _failure ??= new TerminalSessionFailedEventArgs(new InvalidOperationException($"[Acp-Diagnose] {message}"), "Protocol");
                shouldRaise = true;
            }
            failure = _failure!;
        }

        AppendEvent(new AcpSessionEvent
        {
            Kind = AcpSessionEventKind.Error,
            Text = failure.Error.Message,
            RawPayload = default,
        });
        if (shouldRaise)
            RaiseFailed(failure);
    }

    private bool HasProcessExited()
    {
        try { return Process.HasExited; }
        catch (InvalidOperationException) { return false; }
    }

    private void OnProcessExited(object? sender, EventArgs args) => MarkExited(TryGetExitCode());

    private int? TryGetExitCode()
    {
        try { return Process.HasExited ? Process.ExitCode : null; }
        catch { return null; }
    }

    private void MarkExited(int? exitCode)
    {
        CliRuntimeStatusChangedEventArgs? statusChanged;
        lock (_sync)
        {
            if (_exitedRaised)
                return;
            _exitedRaised = true;
            ExitCode = exitCode;
            CancelPendingInteractionsLocked();
            statusChanged = SetRuntimeStatusLocked(CliRuntimeStatus.Inactive);
        }

        RaiseRuntimeStatusChanged(statusChanged);
        _transcriptRecorder?.Complete();
        RaiseExited(new TerminalSessionExitedEventArgs(exitCode));
    }

    private bool CancelPendingInteractionsLocked()
    {
        var hadPendingInteractions = _pendingPermissions.Count != 0;
        foreach (var pair in _pendingPermissions)
        {
            pair.Value.Interaction.IsAnswered = true;
            pair.Value.Interaction.AnsweredOptionId = "cancelled";
            pair.Value.Completion.TrySetResult(AcpProtocol.PermissionCancelledOutcome());
        }
        _pendingPermissions.Clear();
        _pendingPermissionOrder.Clear();
        return hadPendingInteractions;
    }

    /// <summary>Aktualisiert den Laufzeitstatus unter bereits gehaltenem <see cref="_sync"/>-Lock und liefert
    /// die auszulösenden Ereignisargumente zurück. Das Ereignis selbst muss zwingend außerhalb des Locks über
    /// <see cref="RaiseRuntimeStatusChanged"/> ausgelöst werden: Handler marshallen synchron auf den UI-Thread,
    /// der seinerseits Session-Properties unter demselben Lock lesen kann — ein Invoke unter dem Lock wäre ein
    /// klassischer Lock-Ordering-Deadlock (eingefrorene UI, siehe Issue-525-E2E-Diagnose).</summary>
    private CliRuntimeStatusChangedEventArgs? SetRuntimeStatusLocked(CliRuntimeStatus status)
    {
        if (_runtimeStatus == status)
            return null;
        _runtimeStatus = status;
        return new CliRuntimeStatusChangedEventArgs(status);
    }

    private void RaiseRuntimeStatusChanged(CliRuntimeStatusChangedEventArgs? args)
    {
        if (args is null)
            return;
        var handlers = RuntimeStatusChanged;
        if (handlers is null)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<CliRuntimeStatusChangedEventArgs>>())
        {
            try { handler(this, args); }
            catch (Exception) { }
        }
    }

    // Alle übrigen Session-Events werden pro Subscriber isoliert ausgelöst: Ein werfender
    // UI-/Verarbeitungs-Subscriber darf weder nachfolgende Subscriber noch den protokollseitigen
    // Fortschritt blockieren — bei InteractionRequested hängt unmittelbar danach die korrelierte
    // JSON-RPC-Antwort an den Agenten am selben Rückgabepfad, ein ungeschützter Wurf würde den
    // Agenten unerklärlich auf seine Berechtigungsanfrage warten lassen.
    private void RaiseInteractionRequested(AcpPendingInteraction interaction)
    {
        var handlers = InteractionRequested;
        if (handlers is null)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<Action<AcpPendingInteraction>>())
        {
            try { handler(interaction); }
            catch (Exception) { }
        }
    }

    private void RaiseSessionUpdate(AcpSessionEvent sessionEvent)
    {
        var handlers = SessionUpdate;
        if (handlers is null)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<Action<AcpSessionEvent>>())
        {
            try { handler(sessionEvent); }
            catch (Exception) { }
        }
    }

    private void RaiseFailed(TerminalSessionFailedEventArgs failure)
    {
        var handlers = Failed;
        if (handlers is null)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<TerminalSessionFailedEventArgs>>())
        {
            try { handler(this, failure); }
            catch (Exception) { }
        }
    }

    private void RaiseExited(TerminalSessionExitedEventArgs args)
    {
        var handlers = Exited;
        if (handlers is null)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<TerminalSessionExitedEventArgs>>())
        {
            try { handler(this, args); }
            catch (Exception) { }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        bool turnInFlight;
        lock (_sync)
        {
            CancelPendingInteractionsLocked();
            turnInFlight = _turnInFlight;
            _turnInFlight = false;
        }

        if (turnInFlight)
        {
            // IDisposable kann den Cancel-Versand nicht async abwarten. Der Versand läuft deshalb
            // bewusst best-effort im Hintergrund; die anschließende stdin-Schließung/Prozessbeendigung
            // ist die verbindliche End-of-Life-Barriere und Fehler des Cancel-Versands werden beobachtet.
            _ = Task.Run(async () =>
            {
                try { await CancelTurnAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (Exception)
                {
                    // Die Session wird ohnehin abgebaut; ein nicht zustellbarer Turn-Cancel ist dann nicht mehr relevant.
                }
            });
        }

        try
        {
            if (!Process.HasExited)
            {
                try
                {
                    Process.StandardInput.Close();
                }
                catch (InvalidOperationException)
                {
                }
                catch (IOException)
                {
                }

                if (!Process.WaitForExit(500))
                {
                    Process.Kill(entireProcessTree: true);
                    Process.WaitForExit(1000);
                }
            }
        }
        catch (InvalidOperationException)
        {
            // Test-/streambasierte Sessions können ein nicht-assoziiertes Process-Objekt tragen.
        }
        catch (Exception)
        {
            // Dispose ist die letzte Ressourcenbarriere und darf selbst nicht eskalieren.
        }

        try { Process.Exited -= OnProcessExited; } catch { }
        _connection.NotificationReceived -= OnNotification;
        _connection.ProtocolError -= OnProtocolError;
        _connection.ConnectionClosed -= OnConnectionClosed;
        _connection.Dispose();
        _transcriptRecorder?.Complete();

        if (HasProcessExited())
            MarkExited(TryGetExitCode());

        CliRuntimeStatusChangedEventArgs? statusChanged;
        lock (_sync)
            statusChanged = SetRuntimeStatusLocked(CliRuntimeStatus.Inactive);
        RaiseRuntimeStatusChanged(statusChanged);
        Process.Dispose();
    }

    private sealed record PendingPermission(AcpPendingInteraction Interaction, TaskCompletionSource<object?> Completion);
}
