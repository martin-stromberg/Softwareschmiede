using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Tests der Statusrückmeldung der HTTP-Pull-Abholschnittstelle für SCM-Arbeitsaufträge.</summary>
public sealed class ScmWorkOrderPullEndpointTests_Completion
{
    /// <summary>Eine erfolgreiche Endmeldung des Lease-Besitzers markiert den Auftrag als Completed
    /// und verhindert jede erneute Auslieferung als offener Auftrag.</summary>
    [Fact]
    public async Task Completion_CompletedByOwner_CompletesOrderAndStopsRedelivery()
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

            using var completionResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/completion",
                new ScmWorkOrderCompletionRequest("app-a", ScmWorkOrderCompletionKind.Completed, null), ct);

            completionResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var completion = await completionResponse.Content.ReadFromJsonAsync<ScmWorkOrderCompletionResponse>(ct);
            completion.Should().NotBeNull();
            completion!.Accepted.Should().BeTrue();
            completion.OrderStatus.Should().Be(nameof(ScmWorkOrderStatus.Completed));

            using var pendingResponse = await client.GetAsync($"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending", ct);
            var pending = await pendingResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
            pending.Should().NotBeNull();
            pending!.Orders.Should().BeEmpty();
        }

        var stored = await ScmWorkOrderEndpointTestHelpers.ReadOrderAsync(factory, order.Id, ct);
        stored.Should().NotBeNull();
        stored!.Status.Should().Be(ScmWorkOrderStatus.Completed);
        stored.CompletedUtc.Should().NotBeNull();
    }

    /// <summary>Eine fehlgeschlagene Endmeldung benötigt eine Fehlerdiagnose; ohne Diagnose liefert der Endpunkt Bad Request.</summary>
    [Fact]
    public async Task Completion_FailedWithoutError_ReturnsBadRequest()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, cancellationToken: ct);
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            using var response = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/completion",
                new ScmWorkOrderCompletionRequest("app-a", ScmWorkOrderCompletionKind.Failed, " "), ct);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    /// <summary>Eine Fehler-Endmeldung des Besitzers wird mit Diagnose angenommen und nach der Retry-Staffel wieder als Pending geführt.</summary>
    [Fact]
    public async Task Completion_FailedByOwner_StoresDiagnosisAndSchedulesRetry()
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

            using var completionResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/completion",
                new ScmWorkOrderCompletionRequest("app-a", ScmWorkOrderCompletionKind.Failed, "CLI-Prozess nicht startbar"), ct);

            completionResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var completion = await completionResponse.Content.ReadFromJsonAsync<ScmWorkOrderCompletionResponse>(ct);
            completion.Should().NotBeNull();
            completion!.Accepted.Should().BeTrue();
            completion.OrderStatus.Should().Be(nameof(ScmWorkOrderStatus.Pending));
        }

        var stored = await ScmWorkOrderEndpointTestHelpers.ReadOrderAsync(factory, order.Id, ct);
        stored.Should().NotBeNull();
        stored!.AttemptCount.Should().Be(1);
        stored.LastError.Should().Be("CLI-Prozess nicht startbar");
        stored.NextAttemptUtc.Should().BeAfter(DateTimeOffset.UtcNow);
    }

    /// <summary>Eine Endmeldung einer fremden Instanz wird konfliktbehaftet abgelehnt und verändert den Auftrag nicht.</summary>
    [Fact]
    public async Task Completion_ByOtherInstance_ReturnsConflictAndKeepsLease()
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

            using var completionResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/completion",
                new ScmWorkOrderCompletionRequest("app-b", ScmWorkOrderCompletionKind.Completed, null), ct);

            completionResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        var stored = await ScmWorkOrderEndpointTestHelpers.ReadOrderAsync(factory, order.Id, ct);
        stored.Should().NotBeNull();
        stored!.Status.Should().Be(ScmWorkOrderStatus.Running);
        stored.LeaseOwner.Should().Be("app-a");
    }
}
