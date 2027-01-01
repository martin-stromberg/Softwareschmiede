using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>End-to-end-Tests des verteilten Release-Lebenszyklus über HTTP: endliche
/// Zustellversuchs-Zählung bis zum terminalen Endzustand, anschließende administrative
/// erneute Freigabe und erneute Zustellbarkeit.</summary>
public sealed class ScmWorkOrderPullEndpointTests_ReleaseLifecycle
{
    /// <summary>Acht Nichtzuständigkeits-Freigaben über die HTTP-Schnittstelle führen den Auftrag
    /// in den terminalen Failed-Zustand; die Release-Antwort benennt den resultierenden Status,
    /// die administrative erneute Freigabe macht ihn wieder zustellbar.</summary>
    [Fact]
    public async Task Releases_TerminateAfterMaxAttempts_AndRequeueRestoresDelivery()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, cancellationToken: ct);
        var (client, _) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            ScmWorkOrderReleaseResponse? lastRelease = null;
            for (var attempt = 1; attempt <= ScmWorkOrderStore.MaxAttempts; attempt++)
            {
                // Verschiedene Instanzen sind von der Eigenbedämpfung nicht betroffen — hier
                // bewusst wechselnde Besitzer, damit der Zeitverlauf keine Rolle spielt.
                var owner = $"app-{attempt}";
                using var claimResponse = await client.PostAsJsonAsync(
                    $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                    new ScmWorkOrderClaimRequest(owner, 60), ct);
                claimResponse.StatusCode.Should().Be(HttpStatusCode.OK, "Versuch {0} ist weiterhin zustellbar", attempt);

                using var releaseResponse = await client.PostAsJsonAsync(
                    $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims/release",
                    new ScmWorkOrderReleaseRequest(owner), ct);
                releaseResponse.StatusCode.Should().Be(HttpStatusCode.OK);
                lastRelease = await releaseResponse.Content.ReadFromJsonAsync<ScmWorkOrderReleaseResponse>(ct);
                lastRelease.Should().NotBeNull();
                lastRelease!.Released.Should().BeTrue();
            }

            lastRelease!.OrderStatus.Should().Be(nameof(ScmWorkOrderStatus.Failed),
                "die Release-Antwort macht das terminale Ende für den Client erkennbar");

            // Terminal: keine erneute Zustellung und keine erneute Reservierung mehr.
            using var pendingResponse = await client.GetAsync($"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending", ct);
            var pending = await pendingResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
            pending!.Orders.Should().BeEmpty();
            using var terminalClaim = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-late", 60), ct);
            terminalClaim.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Administrative erneute Freigabe (derselbe Store-Eingriff wie die Server-Administration).
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<ScmWorkOrderStore>();
                (await store.RequeueFailedAsync(order.Id, ct)).Should().BeTrue();
            }

            using var requeueClaim = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-late", 60), ct);
            requeueClaim.StatusCode.Should().Be(HttpStatusCode.OK, "nach dem Requeue ist der Auftrag wieder zustellbar");
        }

        var stored = await ScmWorkOrderEndpointTestHelpers.ReadOrderAsync(factory, order.Id, ct);
        stored.Should().NotBeNull();
        stored!.Status.Should().Be(ScmWorkOrderStatus.Running);
    }

    /// <summary>Dieselbe Instanz kann nach einer Freigabe nicht sofort erneut reservieren
    /// (HTTP-Sicht der Eigenbedämpfung); eine andere Instanz kann es sehr wohl.</summary>
    [Fact]
    public async Task ReleaseDampening_SameOwnerCannotImmediatelyReclaim_OverHttp()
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
            using var releaseResponse = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims/release",
                new ScmWorkOrderReleaseRequest("app-a"), ct);
            releaseResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            using var ownReclaim = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-a", 60), ct);
            ownReclaim.StatusCode.Should().Be(HttpStatusCode.Conflict,
                "derselbe Verbraucher ist nach seiner Freigabe gedämpft");

            using var otherReclaim = await client.PostAsJsonAsync(
                $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/{order.Id}/claims",
                new ScmWorkOrderClaimRequest("app-b", 60), ct);
            otherReclaim.StatusCode.Should().Be(HttpStatusCode.OK,
                "andere Instanzen bleiben sofort abholberechtigt");
        }
    }
}
