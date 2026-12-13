using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Tests der 30-Tage-Retention serverseitiger Webhook-Rohpayloads.
/// Entfernt wird ausschließlich der Payload-Bytespeicher; der inhaltsfreie Eingangsbeleg
/// bleibt als deliverybezogener Deduplizierungsschutz erhalten.</summary>
public sealed class GitHubWebhookDeliveryRetentionServiceTests
{
    /// <summary>Rohpayloads werden nach 30 Tagen automatisch entfernt, während Delivery-Id,
    /// Empfangsmetadaten und Integritäts-Hash für die dauerhafte Deduplizierung erhalten bleiben.</summary>
    [Fact]
    public async Task CleanupRetainedScrubsOnlyExpiredRawPayloadsAndKeepsDedupMetadata()
    {
        using var testDb = new StatusServerTestDb();
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
        var oldId = Guid.NewGuid();
        var youngId = Guid.NewGuid();
        var boundaryId = Guid.NewGuid();
        var connectionId = Guid.NewGuid();
        testDb.Context.GitHubAppConnections.Add(new GitHubAppConnection
        {
            Id = connectionId,
            Name = "Retention-Test-App",
            AppId = 42,
            CreatedUtc = time.GetUtcNow(),
            UpdatedUtc = time.GetUtcNow(),
        });
        testDb.Context.GitHubWebhookDeliveries.AddRange(
            CreateDelivery(oldId, connectionId, "delivery-old", time.GetUtcNow().AddDays(-31), "old-secret-payload"),
            CreateDelivery(youngId, connectionId, "delivery-young", time.GetUtcNow().AddDays(-29), "young-payload"),
            CreateDelivery(boundaryId, connectionId, "delivery-boundary", time.GetUtcNow().AddDays(-30), "boundary-payload"));
        await testDb.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var sut = new GitHubWebhookDeliveryRetentionService(testDb.Context, time);
        var scrubbed = await sut.CleanupRetainedAsync(TestContext.Current.CancellationToken);

        scrubbed.Should().Be(1, "nur der ältere Datensatz überschreitet die exklusive 30-Tage-Frist");
        testDb.Context.ChangeTracker.Clear();
        var rows = await testDb.Context.GitHubWebhookDeliveries.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().HaveCount(3, "die Eingangsbelege bleiben als Deduplizierungsschutz erhalten");
        var old = rows.Single(x => x.Id == oldId);
        old.DeliveryId.Should().Be("delivery-old");
        old.PayloadSha256.Should().NotBeNullOrWhiteSpace("der Integritäts-Hash ist keine Rohpayload und bleibt als Nachweis erhalten");
        old.RawPayload.Should().BeEmpty("die Rohpayload selbst ist nach 30 Tagen physikalisch entfernt");
        rows.Single(x => x.Id == youngId).RawPayload.Should().NotBeEmpty();
        rows.Single(x => x.Id == boundaryId).RawPayload.Should().NotBeEmpty("die Frist ist exklusiv");

        (await sut.CleanupRetainedAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "ein bereits geleerter Beleg wird idempotent nicht erneut verarbeitet");
    }

    private static GitHubWebhookDelivery CreateDelivery(Guid id, Guid connectionId, string deliveryId, DateTimeOffset receivedUtc, string payload)
        => new()
        {
            Id = id,
            ConnectionId = connectionId,
            DeliveryId = deliveryId,
            EventType = "issues",
            RawPayload = System.Text.Encoding.UTF8.GetBytes(payload),
            PayloadSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload))).ToLowerInvariant(),
            ReceivedUtc = receivedUtc,
        };
}
