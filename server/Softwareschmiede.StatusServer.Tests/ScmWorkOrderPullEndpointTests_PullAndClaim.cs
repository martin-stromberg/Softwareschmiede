using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Tests des pending-Abrufs sowie der atomaren Lease-Reservierung der SCM-Pullschnittstelle.</summary>
public sealed class ScmWorkOrderPullEndpointTests_PullAndClaim
{
    /// <summary>Ein Leerabruf liefert eine erfolgreiche versionierte Antwort mit leerer Auftragsliste.</summary>
    [Fact]
    public async Task Pending_WithoutOrders_ReturnsEmptyVersionedEnvelope()
    {
        await using var factory = new StatusWebApplicationFactory();
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            using var response = await client.GetAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending",
                TestContext.Current.CancellationToken);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var payload = await response.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(
                TestContext.Current.CancellationToken);
            payload.Should().NotBeNull();
            payload!.ProtocolVersion.Should().Be(ScmWorkOrderPullProtocolVersion.Current);
            payload.Orders.Should().BeEmpty();
        }
    }

    /// <summary>Ein offener Auftrag wird ausschließlich mit dem generischen SCM-Modell und ohne Rohpayload ausgeliefert.</summary>
    [Fact]
    public async Task Pending_WithOpenOrder_ReturnsGenericScmModelWithoutProviderPayload()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, "Bitte generisch verarbeiten.", ct);
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            using var response = await client.GetAsync($"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2", ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var raw = await response.Content.ReadAsStringAsync(ct);
            raw.Should().NotContain("eventJson");
            raw.Should().NotContain("payload", because: "keine provider-spezifische Rohpayload übertragen werden darf");
            var payload = await response.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
            payload.Should().NotBeNull();
            var dto = payload!.Orders.Should().ContainSingle().Subject;
            dto.OrderId.Should().Be(order.Id);
            dto.EventType.Should().Be("issue.opened");
            dto.Event.Should().BeOfType<ScmEventObservation>();
            dto.Event.Body.Should().Be("Bitte generisch verarbeiten.");
            dto.Event.Reference.Repository.ProviderPrefix.Should().Be("neutralscm");
        }
    }

    /// <summary>Konkurrierende HTTP-Reservierungen desselben Auftrags haben genau einen Gewinner;
    /// alle Verlierer erhalten einen Konflikt ohne Auftragsdaten.</summary>
    [Fact]
    public async Task Claim_ConcurrentRequests_ExactlyOneWinnerReceivesOrder()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, cancellationToken: ct);
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            var tasks = Enumerable.Range(0, 6).Select(async i =>
            {
                using var response = await client.PostAsJsonAsync(
                    $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                    new ScmWorkOrderClaimRequest($"app-{i}", 60), ct);
                return (response.StatusCode, Payload: await response.Content.ReadFromJsonAsync<ScmWorkOrderClaimResponse>(ct));
            });
            var results = await Task.WhenAll(tasks);

            var winners = results.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
            winners.Should().HaveCount(1);
            var winnerPayload = winners[0].Payload;
            winnerPayload.Should().NotBeNull();
            winnerPayload!.Claimed.Should().BeTrue();
            winnerPayload.Order.Should().NotBeNull();
            winnerPayload.LeaseUntilUtc.Should().BeAfter(DateTimeOffset.UtcNow);
            results.Where(r => r.StatusCode == HttpStatusCode.Conflict).Should().HaveCount(5);
            results.Where(r => r.StatusCode == HttpStatusCode.Conflict)
                .Should().OnlyContain(r => r.Payload != null && !r.Payload.Claimed && r.Payload.Order == null);
        }
    }

    /// <summary>Nach Ablauf der Lease kann eine andere Instanz denselben Auftrag atomar übernehmen.</summary>
    [Fact]
    public async Task Claim_AfterLeaseExpiry_OtherInstanceCanTakeOver()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, cancellationToken: ct);
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            using var firstResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-a", 1), ct);
            firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            using var activeConflictResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-b", 60), ct);
            activeConflictResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            await Task.Delay(TimeSpan.FromMilliseconds(1200), ct);
            using var takeoverResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-b", 60), ct);

            takeoverResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var payload = await takeoverResponse.Content.ReadFromJsonAsync<ScmWorkOrderClaimResponse>(ct);
            payload.Should().NotBeNull();
            payload!.Claimed.Should().BeTrue();
            payload.Order.Should().NotBeNull();
        }
    }

    /// <summary>Der aktuelle Besitzer kann seine Lease über denselben atomaren Endpunkt deutlich verlängern.</summary>
    [Fact]
    public async Task Claim_ByCurrentOwner_RenewsLease()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, cancellationToken: ct);
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            using var initialResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-a", 10), ct);
            initialResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            using var renewedResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-a", 3600), ct);

            renewedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var payload = await renewedResponse.Content.ReadFromJsonAsync<ScmWorkOrderClaimResponse>(ct);
            payload.Should().NotBeNull();
            payload!.LeaseUntilUtc.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(50));
        }
    }

    /// <summary>Die Lease-Freigabe ist owner-gebunden; nach erfolgreicher Freigabe ist der Auftrag wieder abholbar.</summary>
    [Fact]
    public async Task Release_WrongOwnerConflictsThenOwnerReleaseMakesOrderPendingAgain()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, cancellationToken: ct);
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            using var claimResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-a", 60), ct);
            claimResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            using var wrongOwnerResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims/release",
                new ScmWorkOrderReleaseRequest("app-b"), ct);
            wrongOwnerResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            using var releaseResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims/release",
                new ScmWorkOrderReleaseRequest("app-a"), ct);
            releaseResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            using var pendingResponse = await client.GetAsync($"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2", ct);
            var pending = await pendingResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
            pending.Should().NotBeNull();
            pending!.Orders.Select(o => o.OrderId).Should().Contain(order.Id);
        }
    }
}
