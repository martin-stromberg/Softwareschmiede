using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Tests der serverseitigen Consumer-/Token-Trennung und der monotonen
/// Transportsequenz der SCM-Arbeitsaufträge.</summary>
public sealed class ScmWorkOrderPullEndpointTests_ConsumerSeparation
{
    /// <summary>Zwei Instanzen mit getrennten Consumer-Tokens erhalten disjunkte
    /// Auftragsmengen. Die serverseitige Token-Zuordnung ist authoritative; eine fehlende
    /// oder abweichende smarte Deklaration schließt den smarten Strom fail-closed aus,
    /// während eine alte klassische App ohne Deklaration unverändert den klassischen
    /// Strom erhält.</summary>
    [Fact]
    public async Task ConsumerTokensReceiveDisjointStreamsAndCrossConsumerAccessIsClosed()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var classicOrder = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(
            factory, "klassischer Auftrag", ct, ScmWorkOrderConsumerKind.Classic);
        var smartOrder = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(
            factory, "smarter Auftrag", ct, ScmWorkOrderConsumerKind.SmartOrchestration);
        var (classicClient, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(
            factory, ScmWorkOrderConsumerKind.Classic);
        var (smartClient, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(
            factory, ScmWorkOrderConsumerKind.SmartOrchestration);
        using (classicClient)
        using (smartClient)
        {
            using var oldClassicResponse = await classicClient.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2", ct);
            oldClassicResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var classicPayload = await oldClassicResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
            classicPayload.Should().NotBeNull();
            classicPayload!.Orders.Should().ContainSingle(o => o.OrderId == classicOrder.Id);
            classicPayload.Orders.Should().NotContain(o => o.OrderId == smartOrder.Id);
            classicPayload.Orders.Should().OnlyContain(o => o.ConsumerKind == ScmWorkOrderConsumerKind.Classic);
            classicPayload.Orders[0].ServerSequence.Should().BePositive();

            using var smartResponse = await smartClient.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=SmartOrchestration", ct);
            smartResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var smartPayload = await smartResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
            smartPayload.Should().NotBeNull();
            smartPayload!.Orders.Should().ContainSingle(o => o.OrderId == smartOrder.Id);
            smartPayload.Orders.Should().NotContain(o => o.OrderId == classicOrder.Id);
            smartPayload.Orders.Should().OnlyContain(o => o.ConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestration);
            smartPayload.Orders.Select(o => o.OrderId).Intersect(classicPayload.Orders.Select(o => o.OrderId)).Should().BeEmpty();

            using var smartWithoutDeclaration = await smartClient.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2", ct);
            smartWithoutDeclaration.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using var smartAsClassic = await smartClient.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=Classic", ct);
            smartAsClassic.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using var classicAsSmart = await classicClient.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=SmartOrchestration", ct);
            classicAsSmart.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using var unknownNumericKind = await classicClient.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=99", ct);
            unknownNumericKind.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            using var unknownTextKind = await classicClient.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=FutureOrchestration", ct);
            unknownTextKind.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            using var classicClaimsSmart = await classicClient.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{smartOrder.Id}/claims",
                new ScmWorkOrderClaimRequest("classic-app", 60), ct);
            classicClaimsSmart.StatusCode.Should().Be(HttpStatusCode.NotFound);
            using var smartClaimsClassic = await smartClient.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{classicOrder.Id}/claims",
                new ScmWorkOrderClaimRequest("smart-app", 60, ScmWorkOrderConsumerKind.SmartOrchestration), ct);
            smartClaimsClassic.StatusCode.Should().Be(HttpStatusCode.NotFound);

            using var classicReleasesSmart = await classicClient.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{smartOrder.Id}/claims/release",
                new ScmWorkOrderReleaseRequest("classic-app"), ct);
            classicReleasesSmart.StatusCode.Should().Be(HttpStatusCode.NotFound);
            using var smartCompletesClassic = await smartClient.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{classicOrder.Id}/completion",
                new ScmWorkOrderCompletionRequest(
                    "smart-app",
                    ScmWorkOrderCompletionKind.Completed,
                    null,
                    ScmWorkOrderConsumerKind.SmartOrchestration), ct);
            smartCompletesClassic.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
    }

    /// <summary>Die serverseitige Sequenz ist je logischem Ereignisstrom strikt monoton,
    /// eindeutig und Bestandteil des Pull-Vertrags. Sie übersteht einen Server-Neustart,
    /// weil der Zähler durable in der Stream-Tabelle geführt wird.</summary>
    [Fact]
    public async Task ServerSequenceIsMonotonicUniqueExposedAndRestartPersistent()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"statusserver-sequence-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "statusserver.db");
        try
        {
            await using (var firstFactory = new StatusWebApplicationFactory { DatabasePathOverride = databasePath })
            {
                await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(firstFactory, "Auftrag 1", ct);
                await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(firstFactory, "Auftrag 2", ct);
                await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(firstFactory, "Auftrag 3", ct);
            }

            await using var secondFactory = new StatusWebApplicationFactory { DatabasePathOverride = databasePath };
            var fourth = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(secondFactory, "Auftrag 4", ct);
            await using var scope = secondFactory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            var orders = await db.ScmWorkOrders.AsNoTracking()
                .OrderBy(o => o.ServerSequence)
                .ToListAsync(ct);
            orders.Select(o => o.ServerSequence).Should().Equal(1, 2, 3, 4);
            orders.Select(o => o.ServerSequence).Should().OnlyHaveUniqueItems();
            orders.Select(o => o.EventStreamKey).Distinct().Should().ContainSingle();
            orders.Should().ContainSingle(o => o.Id == fourth.Id && o.ServerSequence == 4);
            var stream = await db.ScmWorkOrderEventStreams.AsNoTracking().SingleAsync(ct);
            stream.StreamKey.Should().Be(orders[0].EventStreamKey);
            stream.LastSequence.Should().Be(4);

            var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(secondFactory);
            using (client)
            {
                using var response = await client.GetAsync(
                    $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2", ct);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                var payload = await response.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
                payload.Should().NotBeNull();
                payload!.Orders.Select(o => o.ServerSequence).Should().Equal(1, 2, 3, 4);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // SQLite-Handles können kurzzeitig noch schließen; ein Temp-Rest ist unkritisch.
            }
        }
    }
}
