using System.Text;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Unit-Tests für die NDJSON-JSON-RPC-Verbindung des ACP-Stacks.</summary>
public sealed class AcpJsonRpcConnectionTests
{
    /// <summary>Responses müssen über ihre ID dem ausstehenden Request zugeordnet werden.</summary>
    [Fact]
    public async Task SendRequestAsync_Roundtrip_MatchesResponseById()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);

        var initialize = await connection.SendRequestAsync("initialize", new { protocolVersion = 1 }, TestContext.Current.CancellationToken);
        var session = await connection.SendRequestAsync("session/new", new { cwd = "." }, TestContext.Current.CancellationToken);

        initialize.GetProperty("protocolVersion").GetInt32().Should().Be(1);
        session.GetProperty("sessionId").GetString().Should().Be("fake-acp-session");
        agent.Methods.Should().Equal("initialize", "session/new");
    }

    /// <summary>Mehrere NDJSON-Nachrichten in einem Schreibchunk müssen einzeln dispiert werden.</summary>
    [Fact]
    public async Task ReceiveLoop_MultipleMessagesPerChunk()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        var received = new List<string>();
        connection.NotificationReceived += (method, _) => received.Add(method);

        var payload = "{\"jsonrpc\":\"2.0\",\"method\":\"one\",\"params\":{}}\n{\"jsonrpc\":\"2.0\",\"method\":\"two\",\"params\":{}}\n";
        await rawPeer.WriteAsync(Encoding.UTF8.GetBytes(payload), TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => received.Count == 2);
        received.Should().Equal("one", "two");
    }

    /// <summary>Über Reads verteilte Teilzeilen müssen vor dem Parsen vollständig akkumuliert werden.</summary>
    [Fact]
    public async Task ReceiveLoop_PartialLineAcrossReads()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        var received = new List<string>();
        connection.NotificationReceived += (method, _) => received.Add(method);

        var payload = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"method\":\"split\",\"params\":{}}\n");
        await rawPeer.WriteAsync(payload[..12], TestContext.Current.CancellationToken);
        await Task.Delay(30, TestContext.Current.CancellationToken);
        await rawPeer.WriteAsync(payload[12..], TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => received.Count == 1);
        received.Should().Equal("split");
    }

    /// <summary>Leerzeilen werden ignoriert; nicht parsebare Zeilen werden als Protokollfehler diagnostiziert.</summary>
    [Fact]
    public async Task ReceiveLoop_BlankLinesSkipped_AndMalformedLineDiagnosed()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        var errors = new List<string>();
        connection.ProtocolError += errors.Add;

        await rawPeer.WriteAsync(Encoding.UTF8.GetBytes("\n\nnot-json\n"), TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => errors.Count == 1);
        errors[0].Should().Contain("Nicht parsebarer ACP-Frame");
    }

    /// <summary>Eingehende Requests müssen an den registrierten Handler gehen und ihre korrelierte Antwort zurückliefern.</summary>
    [Fact]
    public async Task IncomingRequest_DispatchedAndAnswered()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        using var peer = new AcpJsonRpcConnection(rawPeer, rawPeer, leaveOpen: true);
        var dispatched = new List<(string Method, string RequestId)>();
        connection.IncomingRequestHandler = (method, requestId, _, _) =>
        {
            dispatched.Add((method, requestId));
            return Task.FromResult<object?>(new { accepted = true, echo = requestId });
        };

        var result = await peer.SendRequestAsync("session/request_permission", new { marker = "x" }, TestContext.Current.CancellationToken);

        dispatched.Should().ContainSingle();
        dispatched[0].Method.Should().Be("session/request_permission");
        result.GetProperty("accepted").GetBoolean().Should().BeTrue();
        result.GetProperty("echo").GetString().Should().Be(dispatched[0].RequestId);
    }

    /// <summary>Eine über zwei Lesevorgänge verteilte NDJSON-Zeile darf nicht als kaputter Frame diagnostiziert werden.</summary>
    [Fact]
    public async Task PartialLineAcrossReads()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        var errors = new List<string>();
        var received = new List<string>();
        connection.ProtocolError += errors.Add;
        connection.NotificationReceived += (method, _) => received.Add(method);

        var payload = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"method\":\"split-exact\",\"params\":{}}\n");
        await rawPeer.WriteAsync(payload[..7], TestContext.Current.CancellationToken);
        await rawPeer.WriteAsync(payload[7..], TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => received.Count == 1);
        errors.Should().BeEmpty();
    }

    /// <summary>Leere NDJSON-Zeilen sind zulässiges Rauschen und werden still übersprungen.</summary>
    [Fact]
    public async Task BlankLinesSkipped()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        var errors = new List<string>();
        connection.ProtocolError += errors.Add;

        await rawPeer.WriteAsync(Encoding.UTF8.GetBytes("\n \n\t\n"), TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        errors.Should().BeEmpty();
    }

    /// <summary>Eine nicht parsebare Zeile wird als Einzelframe-Fehler diagnostiziert, ohne den Loop zu beenden.</summary>
    [Fact]
    public async Task MalformedLine_Diagnosed()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        var errors = new List<string>();
        var received = new List<string>();
        connection.ProtocolError += errors.Add;
        connection.NotificationReceived += (method, _) => received.Add(method);

        await rawPeer.WriteAsync(Encoding.UTF8.GetBytes("kaputt\n{\"jsonrpc\":\"2.0\",\"method\":\"after\",\"params\":{}}\n"), TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => errors.Count == 1 && received.Count == 1);
        errors[0].Should().Contain("Nicht parsebarer ACP-Frame");
        received.Should().Equal("after");
    }

    /// <summary>Ein fehlerwerfender Notification-Subscriber darf die Empfangsschleife nicht beenden
    /// und darf andere Subscriber nicht verdrängen.</summary>
    [Fact]
    public async Task NotificationHandlerException_DoesNotKillReceiveLoop()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        var received = new List<string>();
        connection.NotificationReceived += (_, _) => throw new InvalidOperationException("UI-Beobachterfehler");
        connection.NotificationReceived += (method, _) => received.Add(method);

        await rawPeer.WriteAsync(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"method\":\"first\",\"params\":{}}\n{\"jsonrpc\":\"2.0\",\"method\":\"second\",\"params\":{}}\n"), TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => received.Count == 2);
        received.Should().Equal("first", "second");
    }

    /// <summary>Auch synchron abschließende eingehende Request-Handler müssen aus dem internen
    /// Task-Tracking wieder entfernt werden (Registration vor Start, kein verwaister Eintrag).</summary>
    [Fact]
    public async Task IncomingRequest_SynchronouslyCompletingHandler_IsRemovedFromTracking()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        using var peer = new AcpJsonRpcConnection(rawPeer, rawPeer, leaveOpen: true);
        connection.IncomingRequestHandler = (_, _, _, _) => Task.FromResult<object?>(new { ok = true });

        var result = await peer.SendRequestAsync("session/request_permission", new { }, TestContext.Current.CancellationToken);

        result.GetProperty("ok").GetBoolean().Should().BeTrue();
        await WaitUntilAsync(() => IncomingRequestTrackingCount(connection) == 0);
        IncomingRequestTrackingCount(connection).Should().Be(0);
    }

    /// <summary>Unbekannte eingehende Methoden erhalten einen JSON-RPC-MethodNotFound-Fehler statt zu hängen.</summary>
    [Fact]
    public async Task UnknownIncomingMethod_MethodNotFound()
    {
        TestDuplexStream.CreatePair(out var client, out var rawPeer);
        using var connection = new AcpJsonRpcConnection(client, client, leaveOpen: true);
        using var peer = new AcpJsonRpcConnection(rawPeer, rawPeer, leaveOpen: true);

        var act = async () => await peer.SendRequestAsync("unknown/method", new { }, TestContext.Current.CancellationToken);

        var exception = await act.Should().ThrowAsync<Exception>();
        exception.Which.Message.Should().Contain("nicht implementiert");
    }

    private static int IncomingRequestTrackingCount(AcpJsonRpcConnection connection)
    {
        var field = typeof(AcpJsonRpcConnection).GetField("_incomingRequestTasks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        field.Should().NotBeNull("der Regressionstest prüft gezielt das interne Request-Task-Tracking");
        var tracking = field!.GetValue(connection)!;
        return (int)tracking.GetType().GetProperty("Count")!.GetValue(tracking)!;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        condition().Should().BeTrue("die erwartete Protokollverarbeitung muss innerhalb des Zeitlimits erfolgen");
    }
}
