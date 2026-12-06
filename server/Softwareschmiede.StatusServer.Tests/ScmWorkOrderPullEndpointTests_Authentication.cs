using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Authentifizierungstests der HTTP-Pull-Abholschnittstelle für SCM-Arbeitsaufträge.</summary>
public sealed class ScmWorkOrderPullEndpointTests_Authentication
{
    /// <summary>Alle Endpunkte lehnen fehlende Relay-Tokens mit Unauthorized ab.</summary>
    [Fact]
    public async Task Endpoints_WithoutToken_ReturnUnauthorized()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        var orderId = Guid.NewGuid();

        using var pendingResponse = await client.GetAsync($"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending", ct);
        using var claimResponse = await client.PostAsJsonAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{orderId}/claims",
            new ScmWorkOrderClaimRequest("app-a", 60), ct);
        using var releaseResponse = await client.PostAsJsonAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{orderId}/claims/release",
            new ScmWorkOrderReleaseRequest("app-a"), ct);
        using var completionResponse = await client.PostAsJsonAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{orderId}/completion",
            new ScmWorkOrderCompletionRequest("app-a", ScmWorkOrderCompletionKind.Completed, null), ct);

        pendingResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        claimResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        releaseResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        completionResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Ein widerrufenes Relay-Token berechtigt nicht zum Abruf.</summary>
    [Fact]
    public async Task Pending_WithRevokedToken_ReturnsUnauthorized()
    {
        await using var factory = new StatusWebApplicationFactory();
        var seeder = new StatusServerDbSeeder(factory);
        var created = await seeder.SeedRelayTokenAsync($"revoked-{Guid.NewGuid():N}");
        (await seeder.RevokeRelayTokenAsync(created.Token.Id)).Should().BeTrue();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", created.Plaintext);

        using var response = await client.GetAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
