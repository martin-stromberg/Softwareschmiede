using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Softwareschmiede.Infrastructure.Acp;

namespace Softwareschmiede.Tests.Helpers;

/// <summary>In-Memory-Duplexstream für ACP-Tests. Schreibzugriffe eines Endpunkts werden
/// asynchron dem Leseendpunkt der Gegenseite zugestellt.</summary>
public sealed class TestDuplexStream : Stream
{
    private readonly ChannelReader<byte[]> _input;
    private readonly ChannelWriter<byte[]> _output;
    private byte[]? _current;
    private int _position;

    private TestDuplexStream(ChannelReader<byte[]> input, ChannelWriter<byte[]> output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>Erzeugt die beiden verbundenen Endpunkte einer Vollduplex-Verbindung.</summary>
    public static void CreatePair(out TestDuplexStream first, out TestDuplexStream second)
    {
        var firstToSecond = Channel.CreateUnbounded<byte[]>();
        var secondToFirst = Channel.CreateUnbounded<byte[]>();
        first = new TestDuplexStream(secondToFirst.Reader, firstToSecond.Writer);
        second = new TestDuplexStream(firstToSecond.Reader, secondToFirst.Writer);
    }

    /// <inheritdoc/>
    public override bool CanRead => true;
    /// <inheritdoc/>
    public override bool CanSeek => false;
    /// <inheritdoc/>
    public override bool CanWrite => true;
    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();
    /// <inheritdoc/>
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    /// <inheritdoc/>
    public override void Flush() { }
    /// <inheritdoc/>
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => _output.TryWrite(buffer.AsMemory(offset, count).ToArray());
    /// <inheritdoc/>
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => await _output.WriteAsync(buffer.ToArray(), cancellationToken);

    /// <inheritdoc/>
    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        while (_current is null || _position >= _current.Length)
        {
            _current = await _input.ReadAsync(cancellationToken);
            _position = 0;
        }

        var copied = Math.Min(count, _current.Length - _position);
        Array.Copy(_current, _position, buffer, offset, copied);
        _position += copied;
        return copied;
    }

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var rented = new byte[buffer.Length];
        var read = await ReadAsync(rented, 0, rented.Length, cancellationToken);
        rented.AsMemory(0, read).CopyTo(buffer);
        return read;
    }
}

/// <summary>Skriptbarer In-Process-ACP-Agent für Unit-Tests. Implementiert initialize,
/// session/new/load und session/prompt über denselben JSON-RPC-Stack wie der Produktivcode.</summary>
public sealed class FakeAcpAgent : IDisposable
{
    private readonly AcpJsonRpcConnection _connection;
    private readonly ConcurrentQueue<string> _methods = new();

    private volatile TaskCompletionSource<string>? _promptCompletion;
    private int _pendingPermissionResponses;

    private FakeAcpAgent(Stream input, Stream output)
    {
        _connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        _connection.IncomingRequestHandler = HandleRequestAsync;
        _connection.NotificationReceived += OnNotification;
    }

    /// <summary>Gibt an, ob ein Prompt eine Berechtigungsanfrage auslösen soll.</summary>
    public bool RequestPermission { get; set; }

    /// <summary>Anzahl überlappend ausgelöster Berechtigungsanfragen; 0 bedeutet bei
    /// <see cref="RequestPermission"/> eine einzelne Anfrage.</summary>
    public int PermissionRequestCount { get; set; }

    /// <summary>Optionale Optionsnutzlasten für Berechtigungsanfragen. Wenn <c>null</c>, sendet
    /// der Testagent die bewährte allow_once/reject_once-Kombination. Die Objekte werden unverändert
    /// als JSON-RPC-Nutzlast serialisiert, damit Tests bewusst auch Vertragsvarianten abbilden können.</summary>
    public IReadOnlyList<object>? PermissionOptions { get; set; }

    /// <summary>Optionale, frei skriptbare session/update-Nutzlasten für den nächsten Prompt.
    /// Wenn <c>null</c>, werden die bewährten Standardupdates des Testagenten gesendet.</summary>
    public IReadOnlyList<object>? ScriptedPromptUpdates { get; set; }

    /// <summary>Konfigurierbarer Stop-Reason der Prompt-Antwort.</summary>
    public string StopReason { get; set; } = "end_turn";

    /// <summary>Hält die session/prompt-Antwort offen, bis session/cancel eingeht oder
    /// <see cref="CompletePrompt"/> aufgerufen wird.</summary>
    public bool HoldPromptOpen { get; set; }

    /// <summary>Optionaler Fehler, mit dem der nächste session/prompt-Request abgelehnt wird.</summary>
    public string? PromptErrorMessage { get; set; }

    /// <summary>Optionale promptabhängige Entscheidung, ob die session/prompt-Antwort offen gehalten wird.</summary>
    public Func<string, bool>? ShouldHoldPromptOpen { get; set; }

    /// <summary>Optionaler Hook unmittelbar nach Empfang eines Prompts, z. B. für das Ausführen
    /// der dateibasierten SCM-Kanalprobe durch den simulierten Agenten.</summary>
    public Func<string, Task>? PromptReceivedAsync { get; set; }

    /// <summary>Empfangene RPC-Methoden in Reihenfolge.</summary>
    public IReadOnlyCollection<string> Methods => _methods.ToArray();

    /// <summary>JSON des zuletzt empfangenen Berechtigungs-Outcome.</summary>
    public string? PermissionOutcomeJson { get; private set; }

    /// <summary>Zuletzt empfangener Prompttext.</summary>
    public string? LastPrompt { get; private set; }

    /// <summary>Gibt an, ob die session/prompt-Antwort aktuell bewusst offengehalten wird.
    /// Im Gegensatz zu <see cref="LastPrompt"/> ist dieser Zustand erst erreicht, wenn die
    /// Abschlusssteuerung des gehaltenen Turns angelegt wurde.</summary>
    public bool IsPromptHeld => _promptCompletion is not null;

    /// <summary>Erstellt Agent und Client-Endpunkt einer In-Memory-Verbindung.</summary>
    public static FakeAcpAgent CreateConnected(out Stream clientInput, out Stream clientOutput)
    {
        TestDuplexStream.CreatePair(out var client, out var agent);
        clientInput = client;
        clientOutput = client;
        return new FakeAcpAgent(agent, agent);
    }

    private async Task<object?> HandleRequestAsync(string method, string requestId, JsonElement parameters, CancellationToken ct)
    {
        _methods.Enqueue(method);
        switch (method)
        {
            case "initialize":
                return new
                {
                    protocolVersion = 1,
                    agentInfo = new { name = "Devin CLI", version = "3000.11.0" },
                    agentCapabilities = new { loadSession = true },
                    authMethods = Array.Empty<object>(),
                };
            case "authenticate":
                return new { };
            case "session/new":
                return new { sessionId = "fake-acp-session" };
            case "session/load":
                // ACP v1: Die geladene Session-ID steht ausschließlich im Request; die
                // LoadSessionResponse trägt keine eigene sessionId.
                return new { };
            case "session/prompt":
                var prompt = ExtractPrompt(parameters);
                LastPrompt = prompt;
                if (PromptErrorMessage is not null)
                    throw new InvalidOperationException(PromptErrorMessage);
                if (PromptReceivedAsync is not null)
                    await PromptReceivedAsync(prompt).ConfigureAwait(false);
                var holdPromptOpen = HoldPromptOpen || ShouldHoldPromptOpen?.Invoke(prompt) == true;
                var permissionCount = RequestPermission ? Math.Max(1, PermissionRequestCount) : 0;
                if (permissionCount > 0 || holdPromptOpen)
                {
                    // Ein Permission-Request ist synchroner Teil desselben Agenten-Turns: Erst wenn
                    // alle ausgelösten Anfragen beantwortet sind (oder session/cancel eingeht), darf
                    // die session/prompt-Antwort mit ihrem stopReason zurückkehren.
                    _pendingPermissionResponses = permissionCount;
                    _promptCompletion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                var updates = ScriptedPromptUpdates ?? new object[]
                {
                    new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = "Fake-Antwort" } },
                    new { sessionUpdate = "tool_call", toolCallId = "tool-1", title = "Fake-Tool", status = "running" },
                    new { sessionUpdate = "plan", entries = new object[] { new { content = "Fake-Plan", status = "in_progress" } } },
                };
                foreach (var update in updates)
                {
                    await _connection.SendNotificationAsync("session/update", new
                    {
                        sessionId = "fake-acp-session",
                        update,
                    }, ct);
                }
                if (RequestPermission)
                {
                    for (var permissionIndex = 1; permissionIndex <= permissionCount; permissionIndex++)
                    {
                        var currentPermissionIndex = permissionIndex;
                        // Die Antwort des Clients kann erst verarbeitet werden, nachdem dieser Handler
                        // zurückgekehrt ist — SendRequestAsync läuft deshalb bewusst außerhalb der
                        // Empfangsschleife und wird hier nicht awaited.
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var outcome = await _connection.SendRequestAsync("session/request_permission", new
                                {
                                    sessionId = "fake-acp-session",
                                    toolCall = new
                                    {
                                        toolCallId = $"tool-{currentPermissionIndex}",
                                        title = permissionCount == 1 ? "Fake-Berechtigung" : $"Fake-Berechtigung {currentPermissionIndex}",
                                    },
                                    options = PermissionOptions ?? new object[]
                                    {
                                        new { optionId = "allow_once", name = "Einmal erlauben", kind = "allow_once" },
                                        new { optionId = "reject_once", name = "Ablehnen", kind = "reject_once" },
                                    },
                                }, CancellationToken.None);
                                PermissionOutcomeJson = outcome.ValueKind == JsonValueKind.Undefined ? null : outcome.GetRawText();
                                // HoldPromptOpen gilt auch nach der Permission-Beantwortung: Der Turn
                                // bleibt bis zum expliziten session/cancel bzw. CompletePrompt offen,
                                // damit Tests den Zwischenzustand „Antwort gegeben, Turn läuft noch"
                                // deterministisch beobachten können.
                                if (!holdPromptOpen && Interlocked.Decrement(ref _pendingPermissionResponses) == 0)
                                    _promptCompletion?.TrySetResult(StopReason);
                            }
                            catch (Exception)
                            {
                            }
                        });
                    }
                }
                if (ScriptedPromptUpdates is null)
                {
                    await _connection.SendNotificationAsync("session/update", new
                    {
                        sessionId = "fake-acp-session",
                        update = new { sessionUpdate = "tool_call_update", toolCallId = "tool-1", status = "completed" },
                    }, ct);
                }

                var stopReason = StopReason;
                if (_promptCompletion is not null)
                {
                    stopReason = await _promptCompletion.Task.ConfigureAwait(false);
                    _promptCompletion = null;
                }
                return new { stopReason };
            default:
                throw new InvalidOperationException($"Unbekannte Methode {method}");
        }
    }

    /// <summary>Beendet einen gehaltenen Prompt mit einem expliziten Stop-Reason.</summary>
    public void CompletePrompt(string stopReason = "end_turn") => _promptCompletion?.TrySetResult(stopReason);

    /// <summary>Sendet eine beliebige Agenten-Notification an den Client.</summary>
    public Task SendNotificationAsync(string method, object? parameters, CancellationToken ct = default)
        => _connection.SendNotificationAsync(method, parameters, ct);

    private void OnNotification(string method, JsonElement parameters)
    {
        _methods.Enqueue(method);
        if (string.Equals(method, "session/cancel", StringComparison.Ordinal))
            _promptCompletion?.TrySetResult("cancelled");
    }

    private static string ExtractPrompt(JsonElement parameters)
    {
        if (!parameters.TryGetProperty("prompt", out var prompt) || prompt.ValueKind != JsonValueKind.Array || prompt.GetArrayLength() == 0)
            return string.Empty;
        var first = prompt[0];
        return first.ValueKind == JsonValueKind.Object && first.TryGetProperty("text", out var text) ? text.GetString() ?? string.Empty : string.Empty;
    }

    /// <inheritdoc/>
    public void Dispose() => _connection.Dispose();
}
