using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

internal static class ScmWorkOrderEndpointTestHelpers
{
    internal const string BaseRoute = "/api/scm/work-orders/v1";

    internal static Task<(HttpClient Client, string Token)> CreateAuthorizedClientAsync(
        StatusWebApplicationFactory factory)
        => CreateAuthorizedClientAsync(factory, ScmWorkOrderConsumerKind.Classic);

    internal static async Task<(HttpClient Client, string Token)> CreateAuthorizedClientAsync(
        StatusWebApplicationFactory factory,
        ScmWorkOrderConsumerKind consumerKind)
    {
        var created = await new StatusServerDbSeeder(factory).SeedRelayTokenAsync($"pull-{Guid.NewGuid():N}", consumerKind);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.Plaintext);
        return (client, created.Plaintext);
    }

    internal static async Task<ScmWorkOrder> SeedOrderAsync(
        StatusWebApplicationFactory factory,
        string body = "generischer Auftragstext",
        CancellationToken cancellationToken = default,
        ScmWorkOrderConsumerKind consumerKind = ScmWorkOrderConsumerKind.Classic)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await ScmWorkOrderTestData.SeedPendingOrderAsync(scope.ServiceProvider, body, cancellationToken, consumerKind)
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
