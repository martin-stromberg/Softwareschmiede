using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

internal static class ScmWorkOrderTestData
{
    internal static ScmWorkOrderInput CreateInput(string body = "generischer Auftragstext")
    {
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
            "content-node",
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
        return new ScmWorkOrderInput("installation-1", "issue.opened", "content-node", observation, "delivery-1");
    }

    internal static async Task<ScmWorkOrder> SeedPendingOrderAsync(
        IServiceProvider services,
        string body = "generischer Auftragstext",
        CancellationToken cancellationToken = default)
    {
        var store = services.GetRequiredService<ScmWorkOrderStore>();
        var db = services.GetRequiredService<Softwareschmiede.StatusServer.Data.StatusServerDbContext>();
        var order = store.CreatePendingEntity(CreateInput(body));
        db.ScmWorkOrders.Add(order);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();
        return order;
    }
}
