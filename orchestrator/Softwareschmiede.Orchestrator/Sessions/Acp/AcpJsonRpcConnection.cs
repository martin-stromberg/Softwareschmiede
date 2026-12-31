using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Softwareschmiede.Orchestrator.Sessions.Acp;
using Softwareschmiede.Orchestrator.Sessions.Acp;

namespace Softwareschmiede.Orchestrator.Sessions.Acp;

internal enum AcpFrameDirection
{
    Incoming,
    Outgoing,
}

internal sealed record AcpFrame(AcpFrameDirection Direction, string MethodOrType, string Payload, DateTimeOffset TimestampUtc);

internal sealed class AcpJsonRpcException : Exception
{
    internal AcpJsonRpcException(string message, int? errorCode = null) : base(message) => ErrorCode = errorCode;
    internal int? ErrorCode { get; }
}

/// <summary>Schlanke JSON-RPC-Verbindung für ACP über NDJSON (eine kompakte JSON-Nachricht pro Zeile).</summary>
public sealed class AcpJsonRpcConnection : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly bool _leaveOpen;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    /// <summary>Ein ausstehender Request nebst der Stream-Position seiner Antwort. Die Position wird
    /// auf dem Empfangsthread unmittelbar vor der Task-Vervollständigung gesetzt; Awaiting-Seiten
    /// lesen sie erst nach der (happens-before-geordneten) Vervollständigung.</summary>
    private sealed class PendingRequest
    {
        internal readonly TaskCompletionSource<JsonElement> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal long ResponseSequence;
    }

    private readonly ConcurrentDictionary<string, PendingRequest> _pendingRequests = new(StringComparer.Ordinal);
    // Monotone Eingangssequenz über alle eingehenden Frames, ausschließlich auf dem Empfangsthread
    // erhöht. Responses und Notifications teilen damit eine gemeinsame Stream-Ordnung, die für
    // racefreie Vor/Nach-Vergleiche (z. B. Modus-Baselines) genutzt wird.
    private long _inboundSequence;

    /// <summary>Die monotone Sequenz des zuletzt eingehenden Frames. Notification-Handler laufen
    /// synchron auf dem Empfangsthread und lesen hier exakt die Position des aktuellen Frames.</summary>
    internal long InboundSequence => Interlocked.Read(ref _inboundSequence);
    private readonly ConcurrentDictionary<string, Task> _incomingRequestTasks = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly string?[] _redactionSecrets;
    private readonly Task _receiveLoop;
    private long _nextRequestId;
    private bool _disposed;

    internal event Action<AcpFrame>? FrameTransmitted;
    internal event Action<string, JsonElement>? NotificationReceived;
    internal event Action<string>? ProtocolError;

    /// <summary>Wird ausgelöst, wenn die Empfangsschleife unerwartet endet (Stream-Ende oder E/A-Fehler).</summary>
    internal event Action<string>? ConnectionClosed;

    internal Func<string, string, JsonElement, CancellationToken, Task<object?>>? IncomingRequestHandler { get; set; }

    /// <summary>Erstellt eine Verbindung über zwei getrennte Streams und startet die Empfangsschleife.</summary>
    /// <param name="input">Stream, von dem JSON-RPC-Nachrichten gelesen werden.</param>
    /// <param name="output">Stream, in den JSON-RPC-Nachrichten geschrieben werden.</param>
    /// <param name="leaveOpen"><c>true</c>, um die Streams beim Dispose offen zu lassen.</param>
    /// <param name="redactionSecrets">Dynamische Secretwerte, die in Diagnose-Frame-Payloads maskiert werden.</param>
    public AcpJsonRpcConnection(Stream input, Stream output, bool leaveOpen = false, IEnumerable<string?>? redactionSecrets = null)
    {
        _input = input;
        _output = output;
        _leaveOpen = leaveOpen;
        _redactionSecrets = redactionSecrets?.ToArray() ?? [];
        _receiveLoop = Task.Run(ReceiveLoopAsync);
    }

    /// <summary>Sendet einen JSON-RPC-Request und wartet auf die korrelierte Antwort.</summary>
    /// <param name="method">Methodenname.</param>
    /// <param name="parameters">Parameterobjekt.</param>
    /// <param name="ct">Abbruch-Token.</param>
    /// <returns>Das Result als <see cref="JsonElement"/>.</returns>
    public async Task<JsonElement> SendRequestAsync(string method, object? parameters, CancellationToken ct = default)
        => (await SendRequestWithResponseSequenceAsync(method, parameters, ct).ConfigureAwait(false)).Result;

    /// <summary>Wie <see cref="SendRequestAsync"/>, liefert zusätzlich die monotone Eingangssequenz
    /// der korrelierten Response. Damit kann ein Aufrufer racefrei bestimmen, ob eine Notification
    /// im Nachrichtenstrom vor oder nach dieser Response eingegangen ist — unabhängig davon, auf
    /// welchem Thread die Fortsetzung läuft.</summary>
    internal async Task<(JsonElement Result, long ResponseSequence)> SendRequestWithResponseSequenceAsync(string method, object? parameters, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = Interlocked.Increment(ref _nextRequestId);
        var key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var pending = new PendingRequest();
        _pendingRequests[key] = pending;
        try
        {
            using var registration = ct.Register(() => pending.Completion.TrySetCanceled(ct));
            await WriteMessageAsync(new Dictionary<string, object?>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters,
            }, method, ct).ConfigureAwait(false);
            var result = await pending.Completion.Task.ConfigureAwait(false);
            return (result, pending.ResponseSequence);
        }
        finally
        {
            _pendingRequests.TryRemove(key, out _);
        }
    }

    /// <summary>Sendet einen JSON-RPC-Request und kehrt nach der vollständigen technischen Übertragung
    /// zurück, ohne auf die korrelierte Antwort zu warten. Die Antwort muss über die zurückgegebene
    /// Aufgabe weiterverfolgt werden; andernfalls bleiben Agentenfehler unbeobachtet.</summary>
    /// <param name="method">Methodenname.</param>
    /// <param name="parameters">Parameterobjekt.</param>
    /// <param name="ct">Abbruch-Token für die Übertragung. Nach erfolgreichem Schreiben bricht dieses
    /// Token die spätere Antwortverfolgung nicht mehr ab.</param>
    /// <returns>Die Request-ID und die Aufgabe der korrelierten Antwort.</returns>
    public async Task<(string RequestId, Task<JsonElement> Response)> SubmitRequestAsync(string method, object? parameters, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = Interlocked.Increment(ref _nextRequestId);
        var key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var pending = new PendingRequest();
        _pendingRequests[key] = pending;
        try
        {
            await WriteMessageAsync(new Dictionary<string, object?>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters,
            }, method, ct).ConfigureAwait(false);
        }
        catch
        {
            _pendingRequests.TryRemove(key, out _);
            throw;
        }

        return (key, pending.Completion.Task);
    }

    /// <summary>Schreibt einen JSON-RPC-Request-Frame unter dem Schreib-Lock und gibt die Aufgabe der
    /// korrelierten Antwort zurück, <em>ohne</em> das Warten auf die Antwort an das übergebene
    /// Abbruchtoken zu koppeln. Das Token gilt ausschließlich für den Schreibvorgang: Ein bereits
    /// geschriebener Request bleibt beim Agenten wirksam, die Antwort-Task endet mit der korrelierten
    /// Response oder dem Verbindungsende.</summary>
    /// <param name="method">Methodenname.</param>
    /// <param name="parameters">Parameterobjekt.</param>
    /// <param name="ct">Abbruch-Token (nur Schreibphase).</param>
    /// <returns>Die Task der korrelierten JSON-RPC-Antwort als <see cref="JsonElement"/>.</returns>
    internal async Task<Task<JsonElement>> BeginRequestAsync(string method, object? parameters, CancellationToken ct)
        => (await SubmitRequestAsync(method, parameters, ct).ConfigureAwait(false)).Response;

    /// <summary>Sendet eine JSON-RPC-Notification ohne Antwort.</summary>
    /// <param name="method">Methodenname.</param>
    /// <param name="parameters">Parameterobjekt.</param>
    /// <param name="ct">Abbruch-Token.</param>
    public Task SendNotificationAsync(string method, object? parameters, CancellationToken ct = default)
        => WriteMessageAsync(new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
            ["params"] = parameters,
        }, method, ct);

    private async Task WriteMessageAsync(object message, string methodOrType, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(message, JsonOptions);
        await WriteRawMessageAsync(payload, methodOrType, ct).ConfigureAwait(false);
    }

    private async Task ReceiveLoopAsync()
    {
        using var reader = new StreamReader(_input, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 8192, leaveOpen: true);
        string? closeReason = null;
        try
        {
            while (!_disposeCts.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(_disposeCts.Token).ConfigureAwait(false);
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                await DispatchLineAsync(line).ConfigureAwait(false);
            }

            closeReason = "Die ACP-Verbindung wurde vom Agenten geschlossen.";
        }
        catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            SafeInvoke(ProtocolError, handler => handler($"ACP-Empfangsschleife wurde mit einem Fehler beendet: {ex.Message}"));
            closeReason = $"Die ACP-Verbindung wurde mit einem Fehler beendet: {ex.Message}";
        }

        if (!_disposeCts.IsCancellationRequested && closeReason is not null)
            SafeInvoke(ConnectionClosed, handler => handler(closeReason));

        foreach (var pending in _pendingRequests)
            pending.Value.Completion.TrySetException(new AcpJsonRpcException("Die ACP-Verbindung wurde vor Erhalt der Antwort geschlossen."));
    }

    private async Task DispatchLineAsync(string line)
    {
        // Die Eingangssequenz wird ausschließlich auf diesem Empfangsthread erhöht; Responses und
        // Notifications erhalten so eine gemeinsame, racefreie Stream-Ordnung.
        Interlocked.Increment(ref _inboundSequence);
        JsonDocument? document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException ex)
        {
            SafeInvoke(ProtocolError, handler => handler($"Nicht parsebarer ACP-Frame: {ex.Message}"));
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                SafeInvoke(ProtocolError, handler => handler("ACP-Frame ist kein JSON-Objekt."));
                return;
            }

            var hasMethod = root.TryGetProperty("method", out var methodElement) && methodElement.ValueKind == JsonValueKind.String;
            var hasId = root.TryGetProperty("id", out var idElement);
            if (hasMethod && hasId)
            {
                // Eingehende Requests (insbesondere session/request_permission) können erst nach einer
                // Benutzerinteraktion vollständig beantwortet werden. Sie dürfen die Empfangsschleife
                // daher nicht blockieren: Responses und Notifications müssen weiterhin gelesen werden.
                // ID und Parameter werden hier unabhängig vom JsonDocument geklont, das unten disposed wird.
                var method = methodElement.GetString()!;
                var idClone = AcpProtocol.Clone(idElement);
                var requestParams = root.TryGetProperty("params", out var requestParamElement) ? AcpProtocol.Clone(requestParamElement) : default;
                var payload = root.GetRawText();
                // Erst registrieren, dann starten: Ein sehr schnell abschließender Handler darf seinen
                // Eintrag nicht entfernen, bevor er überhaupt eingetragen wurde — sonst bliebe der
                // bereits abgeschlossene Task dauerhaft im Tracking zurück. Der Tracking-Schlüssel ist
                // die JSON-RPC-Request-ID, damit Aufrufer den Flush der zugehörigen Antwort abwarten
                // können (WaitForIncomingResponseFlushAsync).
                var requestTrackId = IdKey(idElement);
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _incomingRequestTasks[requestTrackId] = completion.Task;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await HandleIncomingRequestAsync(payload, method, idClone, requestParams).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        SafeInvoke(ProtocolError, handler => handler($"Eingehender ACP-Request '{method}' konnte nicht beantwortet werden: {ex.Message}"));
                    }
                    finally
                    {
                        completion.TrySetResult();
                        _incomingRequestTasks.TryRemove(requestTrackId, out _);
                    }
                }, CancellationToken.None);
                return;
            }

            if (hasMethod)
            {
                var method = methodElement.GetString()!;
                var parameters = root.TryGetProperty("params", out var notificationParams) ? AcpProtocol.Clone(notificationParams) : default;
                SafeInvoke(FrameTransmitted, handler => handler(CreateFrame(AcpFrameDirection.Incoming, method, line)));
                SafeInvoke(NotificationReceived, handler => handler(method, parameters));
                return;
            }

            if (hasId)
            {
                var key = IdKey(idElement);
                SafeInvoke(FrameTransmitted, handler => handler(CreateFrame(AcpFrameDirection.Incoming, "response", line)));
                // Eine Response ist die terminale Behandlung ihres Requests. Sie wird hier bewusst
                // entfernt statt nur gelesen, damit die Registrierung auch dann nicht zurückbleibt,
                // wenn ein Submit-and-Track-Aufrufer die Antwort nicht mehr selbst awaitet.
                if (!_pendingRequests.TryRemove(key, out var pending))
                    return;

                // Stream-Position der Response vor der Vervollständigung festhalten: Awaiting-Seiten
                // vergleichen sie racefrei mit den Positionen von Notifications desselben Stroms.
                pending.ResponseSequence = InboundSequence;
                if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                {
                    var code = error.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var parsedCode) ? parsedCode : (int?)null;
                    var message = AcpProtocol.GetString(error, "message") ?? "Unbekannter JSON-RPC-Fehler.";
                    pending.Completion.TrySetException(new AcpJsonRpcException(message, code));
                }
                else if (root.TryGetProperty("result", out var result))
                {
                    pending.Completion.TrySetResult(AcpProtocol.Clone(result));
                }
                else
                {
                    pending.Completion.TrySetResult(default);
                }
                return;
            }

            SafeInvoke(ProtocolError, handler => handler("ACP-Frame ist weder Request, Notification noch Response."));
        }
    }

    private async Task HandleIncomingRequestAsync(string payload, string method, JsonElement idElement, JsonElement parameters)
    {
        var requestId = IdKey(idElement);
        SafeInvoke(FrameTransmitted, handler => handler(CreateFrame(AcpFrameDirection.Incoming, method, payload)));

        object? result;
        try
        {
            if (IncomingRequestHandler is null)
                throw new AcpJsonRpcException($"Methode '{method}' ist nicht implementiert.", -32601);
            result = await IncomingRequestHandler(method, requestId, parameters, _disposeCts.Token).ConfigureAwait(false);
        }
        catch (AcpJsonRpcException ex)
        {
            await WriteErrorResponseAsync(idElement, ex.ErrorCode ?? -32603, ex.Message, CancellationToken.None).ConfigureAwait(false);
            return;
        }
        catch (Exception ex)
        {
            await WriteErrorResponseAsync(idElement, -32603, ex.Message, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var responsePayload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = AcpProtocol.Clone(idElement),
            ["result"] = result,
        }, JsonOptions);
        await WriteRawMessageAsync(responsePayload, method + ".response", CancellationToken.None).ConfigureAwait(false);
    }

    private async Task WriteErrorResponseAsync(JsonElement idElement, int code, string message, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = AcpProtocol.Clone(idElement),
            ["error"] = new Dictionary<string, object?>
            {
                ["code"] = code,
                ["message"] = message,
            },
        }, JsonOptions);
        await WriteRawMessageAsync(payload, "error", ct).ConfigureAwait(false);
    }

    private async Task WriteRawMessageAsync(string payload, string methodOrType, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(payload + "\n");
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(bytes, ct).ConfigureAwait(false);
            await _output.FlushAsync(ct).ConfigureAwait(false);
            SafeInvoke(FrameTransmitted, handler => handler(CreateFrame(AcpFrameDirection.Outgoing, methodOrType, payload)));
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private AcpFrame CreateFrame(AcpFrameDirection direction, string methodOrType, string payload)
        => new(direction, methodOrType, OrchestrationSecretRedactor.Redact(payload, _redactionSecrets), DateTimeOffset.UtcNow);

    /// <summary>Ruft jeden Event-Subscriber isoliert auf. Eine fehlerhafte UI-/Protokollkomponente
    /// darf weder andere Subscriber noch die JSON-RPC-Empfangsschleife terminieren.</summary>
    private static void SafeInvoke<TDelegate>(TDelegate? multicast, Action<TDelegate> invoke)
        where TDelegate : Delegate
    {
        if (multicast is null)
            return;
        foreach (var handler in multicast.GetInvocationList().Cast<TDelegate>())
        {
            try
            {
                invoke(handler);
            }
            catch (Exception)
            {
                // Beobachterfehler sind nicht fatal; die Verbindung gehört der Protokollschicht.
            }
        }
    }

    private static string IdKey(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.String => id.GetString() ?? string.Empty,
        JsonValueKind.Number => id.GetRawText(),
        _ => id.GetRawText(),
    };

    /// <summary>Wartet best-effort, bis die Antwort auf einen eingehenden Request vollständig verarbeitet
    /// und der Antwortframe geschrieben ist. Ohne diesen Flush kann ein unmittelbar nach der Antwort
    /// geschlossener Eingabestream (geordnetes Session-Ende) die Antwort unter sich begraben: Der
    /// Schreibvorgang läuft auf einer Threadpool-Fortsetzung und verliert sonst die Race gegen das
    /// Prozessende.</summary>
    /// <param name="requestId">Die JSON-RPC-ID des eingehenden Requests.</param>
    /// <param name="timeout">Maximale Wartezeit; danach wird ohne Fehler fortgefahren.</param>
    internal async Task WaitForIncomingResponseFlushAsync(string requestId, TimeSpan timeout)
    {
        if (!_incomingRequestTasks.TryGetValue(requestId, out var task))
            return;
        try
        {
            await Task.WhenAny(task, Task.Delay(timeout)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Flush ist best-effort: Fehler des Handlers wurden bereits als ProtocolError gemeldet.
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _disposeCts.Cancel();
        foreach (var pending in _pendingRequests)
            pending.Value.Completion.TrySetCanceled();

        // Der Loop ist durch das Abbruchtoken endlich; das kurze synchrone Warten ist hier bewusst
        // best-effort, weil IDisposable keine asynchrone Beendigung zulässt. Ein Timeout wird nicht
        // kaschiert, sondern als Diagnose sichtbar gemacht.
        try
        {
            if (!_receiveLoop.Wait(TimeSpan.FromMilliseconds(250)))
                SafeInvoke(ProtocolError, handler => handler("Die ACP-Empfangsschleife konnte beim Dispose nicht innerhalb des Zeitlimits beendet werden."));
        }
        catch (AggregateException ex)
        {
            SafeInvoke(ProtocolError, handler => handler($"Die ACP-Empfangsschleife endete beim Dispose mit einem Fehler: {ex.InnerException?.Message ?? ex.Message}"));
        }

        // Ausstehende eingehende Requests erhalten ihr Abbruchtoken; normale Berechtigungen werden
        // zusätzlich von AcpSession.Dispose mit einem cancelled-Outcome abgeschlossen. Auch hier gilt:
        // best-effort warten, aber niemals den aufrufenden UI-/Shutdown-Pfad dauerhaft blockieren.
        try
        {
            Task.WaitAll(_incomingRequestTasks.Values.ToArray(), TimeSpan.FromMilliseconds(250));
        }
        catch (AggregateException)
        {
            // Fehler der eingehenden Handler wurden bereits im jeweiligen Task als ProtocolError gemeldet.
        }

        _disposeCts.Dispose();
        _writeLock.Dispose();
        if (!_leaveOpen)
        {
            try { _input.Dispose(); } catch (Exception ex) { ProtocolError?.Invoke($"ACP-Eingabestream konnte nicht freigegeben werden: {ex.Message}"); }
            try { _output.Dispose(); } catch (Exception ex) { ProtocolError?.Invoke($"ACP-Ausgabestream konnte nicht freigegeben werden: {ex.Message}"); }
        }
    }
}
