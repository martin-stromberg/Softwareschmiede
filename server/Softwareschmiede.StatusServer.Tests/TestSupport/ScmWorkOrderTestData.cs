using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

internal static class ScmWorkOrderTestData
{
    internal static ScmWorkOrderInput CreateInput(
        string body = "generischer Auftragstext",
        ScmWorkOrderConsumerKind consumerKind = ScmWorkOrderConsumerKind.Classic,
        string? identitySeed = null)
    {
        var suffix = identitySeed is null
            ? string.Empty
            : "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identitySeed)))[..8].ToLowerInvariant();
        var remoteNodeId = "content-node" + suffix;
        var repository = new ScmEventRepository(
            "neutralscm",
            "scm.example",
            "repository-node",
            "owner",
            "repo",
            "owner-node",
            "viewer-node",
            "viewer",
            CanWrite: false,
            NumericRepositoryId: "123");
        var reference = new ScmEventReference(repository, ScmReferenceKind.Issue, 7);
        var created = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        var observation = new ScmEventObservation(
            reference,
            ScmContentKind.Description,
            remoteNodeId,
            null,
            created,
            created,
            null,
            "author-node",
            "author",
            null,
            null,
            body,
            "https://scm.example/owner/repo/issues/7",
            created.AddMinutes(1));
        return new ScmWorkOrderInput("installation-1", "issue.opened", remoteNodeId, observation, "delivery-1" + suffix, consumerKind);
    }

    internal static async Task<ScmWorkOrder> SeedPendingOrderAsync(
        IServiceProvider services,
        string body = "generischer Auftragstext",
        CancellationToken cancellationToken = default,
        ScmWorkOrderConsumerKind consumerKind = ScmWorkOrderConsumerKind.Classic)
    {
        var store = services.GetRequiredService<ScmWorkOrderStore>();
        var db = services.GetRequiredService<Softwareschmiede.StatusServer.Data.StatusServerDbContext>();
        var input = CreateInput(body, consumerKind, identitySeed: body);
        (await store.TryAddPendingIfAbsentAsync(input, cancellationToken).ConfigureAwait(false)).Should().BeTrue();
        var order = await db.ScmWorkOrders.AsNoTracking()
            .SingleAsync(o => o.DeduplicationKey == ScmWorkOrderStore.CreateDeduplicationKey(
                input.ProviderInstallationKey,
                input.Observation.EventKey,
                input.ConsumerKind), cancellationToken)
            .ConfigureAwait(false);
        db.ChangeTracker.Clear();
        return order;
    }
}
