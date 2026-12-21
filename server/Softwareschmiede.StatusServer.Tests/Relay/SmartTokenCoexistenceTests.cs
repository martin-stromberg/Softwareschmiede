using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Relay;

/// <summary>Koexistenz-Nachweis (AK5 des Projekt-Schritts „Zuverlässiger Abruf und ehrliche
/// Aktivierung"): Ein einzelnes, als <see cref="ScmWorkOrderConsumerKind.SmartOrchestration"/>
/// registriertes Relay-Token bedient gleichzeitig den klassischen Remote-Status-Snapshot-Push
/// (SignalR-Hub — art-agnostisch validiert) und den smarten Arbeitsauftrags-Pull. Das ist der
/// technische Kernbeweis, dass die ursprüngliche #586-Falle geschlossen ist, sobald das Token
/// korrekt registriert ist: Push und Pull schließen sich mit derselben Token-Registrierung
/// nicht aus.</summary>
public sealed class SmartTokenCoexistenceTests : IClassFixture<StatusWebApplicationFactory>, IAsyncDisposable
{
    private readonly StatusWebApplicationFactory _factory;
    private readonly List<HubConnection> _connections = [];

    /// <summary>Erstellt die Testklasse.</summary>
    /// <param name="factory">Die Server-Factory.</param>
    public SmartTokenCoexistenceTests(StatusWebApplicationFactory factory) => _factory = factory;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        foreach (var connection in _connections)
            await connection.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private HubConnection CreateConnection(string token)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "relay"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
        _connections.Add(connection);
        return connection;
    }

    /// <summary>Dasselbe Smart-registrierte Token bedient Push und smarten Pull gleichzeitig:
    /// Der Hub akzeptiert die Verbindung und den Snapshot (art-agnostisch), und
    /// <c>GET /pending</c> mit deklarierter Art SmartOrchestration liefert den smarten Auftrag.</summary>
    [Fact]
    public async Task SmartToken_ServesSnapshotPushAndSmartPull_Simultaneously()
    {
        var ct = TestContext.Current.CancellationToken;
        var seeder = new StatusServerDbSeeder(_factory);
        var token = await seeder.SeedRelayTokenAsync($"koexistenz-{Guid.NewGuid():N}", ScmWorkOrderConsumerKind.SmartOrchestration);
        var smartOrder = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(
            _factory, "smarter Koexistenz-Auftrag", ct, ScmWorkOrderConsumerKind.SmartOrchestration);

        // 1. Klassischer Remote-Status-Push mit dem Smart-Token: Verbindungsaufbau,
        //    Registrierung und Snapshot werden angenommen — der Hub ist consumer-art-agnostisch.
        var connection = CreateConnection(token.Plaintext);
        await connection.StartAsync(ct);
        var registration = await connection.InvokeAsync<RegisterInstanceResult>(
            "RegisterInstance",
            new RegisterInstanceRequest("inst-koexistenz", "Koexistenz-PC", RelayProtocolVersion.Current),
            ct);
        registration.Accepted.Should().BeTrue(
            "der klassische Snapshot-Push darf durch die Smart-Registrierung des Tokens nicht brechen — genau das war die #586-Wechselwirkung");
        await connection.InvokeAsync("PushSnapshot", new StatusSnapshot
        {
            InstanceId = "inst-koexistenz",
            InstanceName = "Koexistenz-PC",
            CreatedUtc = DateTimeOffset.UtcNow,
            ProtocolVersion = RelayProtocolVersion.Current,
            AppVersion = "3.0.0",
        }, ct);

        // 2. Smarter Pull mit demselben Token und deklarierter Art: protokollkonform erfolgreich.
        using var pullClient = _factory.CreateClient();
        pullClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.Plaintext);
        using var pendingResponse = await pullClient.GetAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=SmartOrchestration", ct);
        pendingResponse.StatusCode.Should().Be(HttpStatusCode.OK,
            "derselbe Token bedient den smarten Pull mit korrekter Deklaration");
        var payload = await pendingResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
        payload.Should().NotBeNull();
        payload!.Orders.Should().Contain(o => o.OrderId == smartOrder.Id,
            "der smarte Auftrag ist mit dem Smart-Token abholbar");
    }

    /// <summary>Negativbeleg der geschlossenen Falle: Dasselbe Smart-Token wird beim klassischen
    /// Pull weiterhin fail-closed abgelehnt — die Trennung der Pull-Pfade bleibt bestehen;
    /// betroffen ist ausschließlich der Pull, niemals der Push.</summary>
    [Fact]
    public async Task SmartToken_ClassicPullRemainsFailClosed()
    {
        var ct = TestContext.Current.CancellationToken;
        var token = await new StatusServerDbSeeder(_factory)
            .SeedRelayTokenAsync($"koexistenz-negativ-{Guid.NewGuid():N}", ScmWorkOrderConsumerKind.SmartOrchestration);
        using var pullClient = _factory.CreateClient();
        pullClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.Plaintext);

        using var classicResponse = await pullClient.GetAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=Classic", ct);
        classicResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "die fail-closed-Trennung der Pull-Pfade ist die bewusste Schutzsemantik — sie betrifft den Push nicht");
    }
}
