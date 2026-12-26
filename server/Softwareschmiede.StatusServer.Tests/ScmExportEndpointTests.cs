using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Tests der administrativen SCM-Export-Endpunkte (Schritt 0b der Neuorientierung):
/// maschineller, seitenweiser Abzug der Webhook-Eingangsbelege und der
/// Arbeitsauftrags-Ereignisströme für die lokale Simulation — abgesichert ausschließlich
/// über das dedizierte Admin-Maschinentoken.</summary>
public sealed class ScmExportEndpointTests
{
    private const string DeliveriesRoute = "/api/admin/scm-export/deliveries";
    private const string WorkOrdersRoute = "/api/admin/scm-export/work-orders";

    /// <summary>Ohne Token, mit falschem Token und mit einem gültigen Consumer-Relay-Token
    /// werden beide Export-Endpunkte fail-closed mit Unauthorized abgelehnt — die Rohbelege
    /// enthalten private Repository-Inhalte und sind ausschließlich über das dedizierte
    /// Admin-Maschinentoken erreichbar, niemals über die flächendeckend ausgegebenen
    /// Consumer-Relay-Tokens.</summary>
    [Fact]
    public async Task Export_WithoutValidAdminToken_ReturnsUnauthorized()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;

        using var anonymousClient = factory.CreateClient();
        using var anonymousDeliveries = await anonymousClient.GetAsync(DeliveriesRoute, ct);
        anonymousDeliveries.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var anonymousWorkOrders = await anonymousClient.GetAsync(WorkOrdersRoute, ct);
        anonymousWorkOrders.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var wrongClient = factory.CreateClient();
        wrongClient.DefaultRequestHeaders.Authorization = new("Bearer", "vollkommen-falsches-token");
        using var wrongResponse = await wrongClient.GetAsync(DeliveriesRoute, ct);
        wrongResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Ein echtes, gültiges Consumer-Relay-Token berechtigt ebenfalls NICHT:
        // die Berechtigungen der Token-Arten sind bewusst getrennt.
        var relayToken = await new StatusServerDbSeeder(factory).SeedRelayTokenAsync($"export-negativ-{Guid.NewGuid():N}");
        using var relayClient = factory.CreateClient();
        relayClient.DefaultRequestHeaders.Authorization = new("Bearer", relayToken.Plaintext);
        using var relayResponse = await relayClient.GetAsync(DeliveriesRoute, ct);
        relayResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Der Beleg-Export blättert keyset-stabil durch alle Zeilen: Die Fortsetzung
    /// (continuation.afterId) führt ohne Lücke und ohne Dopplung durch den Bestand, die
    /// letzte Seite meldet complete ohne Fortsetzung. Trunkierte Belege bleiben über das
    /// Flag erkennbar, die Rohpayload liegt Base64-kodiert vor, und der since-Filter
    /// grenzt den Abzug zeitlich ein.</summary>
    [Fact]
    public async Task DeliveriesExport_PagesThroughAllRowsWithContinuationAndPreservesTruncation()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var baseTime = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        // Die Belege referenzieren fremdschlüsselgeschützt eine reale Anbindung.
        Guid connectionId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<Softwareschmiede.StatusServer.GitHub.GitHubAppConnectionService>();
            var summary = await service.CreateAsync(
                new Softwareschmiede.StatusServer.GitHub.GitHubAppConnectionInput(
                    "Export-Test-App",
                    9101,
                    TestRsaKey.CreatePrivateKeyPem(),
                    "export-test-secret"),
                ct);
            connectionId = summary.Id;
        }

        // Fünf Belege seeden — der mittlere als trunkiert markiert.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            for (var index = 0; index < 5; index++)
            {
                var payload = Encoding.UTF8.GetBytes($"{{\"index\":{index}}}");
                db.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connectionId,
                    DeliveryId = $"delivery-{index}",
                    EventType = "issues",
                    RawPayload = payload,
                    PayloadSha256 = $"hash-{index}",
                    RawPayloadTruncated = index == 2,
                    ReceivedUtc = baseTime.AddMinutes(index),
                });
            }

            await db.SaveChangesAsync(ct);
        }

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.McpAdminToken);

        // Seitenweise durchblättern (pageSize=2 → drei Seiten zu 2/2/1 Elementen).
        var seenDeliveryIds = new List<string>();
        long? afterId = null;
        var pageCount = 0;
        for (; ; )
        {
            var query = $"?pageSize=2{(afterId is null ? string.Empty : $"&afterId={afterId}")}";
            using var response = await client.GetAsync(DeliveriesRoute + query, ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var page = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            var items = page.GetProperty("items");
            seenDeliveryIds.AddRange(items.EnumerateArray().Select(item => item.GetProperty("deliveryId").GetString()!));
            pageCount++;

            if (page.GetProperty("complete").GetBoolean())
            {
                page.GetProperty("continuation").ValueKind.Should().Be(JsonValueKind.Null,
                    "eine vollständige letzte Seite trägt keine Fortsetzung");
                break;
            }

            afterId = page.GetProperty("continuation").GetProperty("afterId").GetInt64();
            pageCount.Should().BeLessThan(10, "die Fortsetzung muss terminieren");
        }

        // Die rowid-Folge der Batch-Einfügung ist nicht die Seed-Reihenfolge — verbindlich ist
        // allein die Konsistenz der Keyset-Paginierung: lückenlos, ohne Dopplung, stabil geordnet.
        seenDeliveryIds.Should().OnlyHaveUniqueItems(
            "die Keyset-Fortsetzung darf keine Zeile doppelt liefern");
        seenDeliveryIds.Should().BeEquivalentTo(
            ["delivery-0", "delivery-1", "delivery-2", "delivery-3", "delivery-4"],
            "die Paginierung durchläuft den gesamten Bestand lückenlos");
        pageCount.Should().Be(3);

        // Detailprüfung der ersten Seite: Metadaten, Trunkierungsflag und Base64-Payload.
        using var firstResponse = await client.GetAsync(DeliveriesRoute + "?pageSize=5", ct);
        var firstPage = await firstResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
        var firstItems = firstPage.GetProperty("items").EnumerateArray().ToList();
        firstItems.Should().HaveCount(5);
        var truncatedItem = firstItems.Single(item => item.GetProperty("deliveryId").GetString() == "delivery-2");
        truncatedItem.GetProperty("rawPayloadTruncated").GetBoolean().Should().BeTrue(
            "trunkierte Belege sind im Export als solche erkennbar");
        truncatedItem.GetProperty("payloadSha256").GetString().Should().Be("hash-2");
        truncatedItem.GetProperty("sizeBytes").GetInt32().Should().BeGreaterThan(0);
        var firstItem = firstItems.Single(item => item.GetProperty("deliveryId").GetString() == "delivery-0");
        firstItem.GetProperty("rawPayloadTruncated").GetBoolean().Should().BeFalse();
        var decoded = Convert.FromBase64String(firstItem.GetProperty("rawPayload").GetString()!);
        Encoding.UTF8.GetString(decoded).Should().Be("{\"index\":0}",
            "die Rohpayload liegt Base64-kodiert vor und decodiert zum exakten Original");
        firstItem.GetProperty("eventType").GetString().Should().Be("issues");
        firstItem.GetProperty("connectionId").GetString().Should().Be(connectionId.ToString());

        // since-Filter: nur Belege ab Minute 3 (delivery-3, delivery-4).
        var since = Uri.EscapeDataString(baseTime.AddMinutes(3).ToString("O"));
        using var sinceResponse = await client.GetAsync($"{DeliveriesRoute}?since={since}", ct);
        var sincePage = await sinceResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
        sincePage.GetProperty("complete").GetBoolean().Should().BeTrue();
        sincePage.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("deliveryId").GetString())
            .Should().BeEquivalentTo("delivery-3", "delivery-4");
    }

    /// <summary>Der Arbeitsauftrags-Export blättert vollständig, filtert verbindlich nach
    /// Consumer-Art (unbekannte Arten sind ein erkennbarer Aufruffehler statt einer stillen
    /// leeren Teilmenge) und bettet das Ereignis-JSON als echtes JSON ein — nicht doppelt
    /// escaped —, damit die Simulation die Vollinhalte direkt verarbeiten kann.</summary>
    [Fact]
    public async Task WorkOrdersExport_PagesFiltersByConsumerKindAndEmbedsEventJson()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;

        await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, "Export-Auftrag klassisch", ct, ScmWorkOrderConsumerKind.Classic);
        await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, "Export-Auftrag smart", ct, ScmWorkOrderConsumerKind.SmartOrchestration);
        await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(factory, "Export-Auftrag v2", ct, ScmWorkOrderConsumerKind.SmartOrchestrationV2);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.McpAdminToken);

        // Vollständiger Durchlauf mit pageSize=2 (drei Aufträge → zwei Seiten).
        var seenKinds = new List<string>();
        long? afterId = null;
        for (; ; )
        {
            var query = $"?pageSize=2{(afterId is null ? string.Empty : $"&afterId={afterId}")}";
            using var response = await client.GetAsync(WorkOrdersRoute + query, ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var page = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            seenKinds.AddRange(page.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("consumerKind").GetString()!));
            if (page.GetProperty("complete").GetBoolean())
                break;
            afterId = page.GetProperty("continuation").GetProperty("afterId").GetInt64();
        }

        seenKinds.Should().Equal("Classic", "SmartOrchestration", "SmartOrchestrationV2");

        // Consumer-Art-Filter: exakt die Teilmenge der Art.
        using var filteredResponse = await client.GetAsync($"{WorkOrdersRoute}?consumerKind=SmartOrchestrationV2", ct);
        filteredResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var filtered = await filteredResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
        var filteredItems = filtered.GetProperty("items").EnumerateArray().ToList();
        filteredItems.Should().HaveCount(1);
        filteredItems[0].GetProperty("consumerKind").GetString().Should().Be("SmartOrchestrationV2");

        // Unbekannte Consumer-Art: erkennbarer Aufruffehler.
        using var unknownResponse = await client.GetAsync($"{WorkOrdersRoute}?consumerKind=Zukunftsmusik", ct);
        unknownResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Das Ereignis-JSON ist eingebettet (kein escapeter String) und trägt Vollinhalt.
        var rawJson = await filteredResponse.Content.ReadAsStringAsync(ct);
        filteredItems[0].GetProperty("event").ValueKind.Should().Be(JsonValueKind.Object,
            "das Ereignis-JSON liegt als eingebettetes Objekt vor, nicht als doppelt escapeter String");
        filteredItems[0].GetProperty("event").GetProperty("body").GetString().Should().Be("Export-Auftrag v2");
        filteredItems[0].GetProperty("status").GetString().Should().Be("Pending");
        filteredItems[0].GetProperty("orderId").GetString().Should().NotBeNullOrWhiteSpace();
        filteredItems[0].GetProperty("serverSequence").GetInt64().Should().BePositive();
        filteredItems[0].GetProperty("createdUtc").GetString().Should().NotBeNullOrWhiteSpace();
        rawJson.Should().NotContain("\\\"body\\\"",
            "ein escapetes JSON im JSON wäre ein Exportfehler — die Simulation braucht den direkten Baum");
    }

    /// <summary>Ohne konfiguriertes Admin-Maschinentoken ist der Export fail-closed
    /// deaktiviert — selbst Kenntnis eines früheren Tokens hilft nicht.</summary>
    [Fact]
    public async Task Export_WithoutConfiguredAdminToken_IsFailClosed()
    {
        await using var factory = new StatusWebApplicationFactory { McpAdminToken = null };
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", "test-admin-maschinentoken-0123456789abcdef");

        using var response = await client.GetAsync(DeliveriesRoute, ct);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
