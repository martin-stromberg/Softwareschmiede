using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

internal static class ScmWorkOrderEndpointTestHelpers
{
    internal const string BaseRoute = "/api/scm/work-orders/v1";

    internal static async Task<(HttpClient Client, string Token)> CreateAuthorizedClientAsync(
        StatusWebApplicationFactory factory)
    {
        var created = await new StatusServerDbSeeder(factory).SeedRelayTokenAsync($"pull-{Guid.NewGuid():N}");
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.Plaintext);
        return (client, created.Plaintext);
    }

    internal static async Task<ScmWorkOrder> SeedOrderAsync(
        StatusWebApplicationFactory factory,
        string body = "generischer Auftragstext",
        CancellationToken cancellationToken = default)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await ScmWorkOrderTestData.SeedPendingOrderAsync(scope.ServiceProvider, body, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<ScmWorkOrder?> ReadOrderAsync(
        StatusWebApplicationFactory factory,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<StatusServerDbContext>()
            .ScmWorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken)
            .ConfigureAwait(false);
    }
}
