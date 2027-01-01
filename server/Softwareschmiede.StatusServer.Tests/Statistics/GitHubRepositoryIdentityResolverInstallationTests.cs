using System.Globalization;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Installations- und Cache-Nachweise des <see cref="GitHubRepositoryIdentityResolver"/>.</summary>
public sealed class GitHubRepositoryIdentityResolverInstallationTests
{
    private const long RepositoryId = 123456789;
    private const string FullName = "octo/demo";

    private static string MetadataJson(long repositoryId)
        => "{\"id\":" + repositoryId.ToString(CultureInfo.InvariantCulture)
            + ",\"name\":\"demo\",\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-15T10:00:00Z\"}";

    /// <summary>Ein über <c>FindMappingsByFullNameAsync</c> gefundenes Installations-Mapping wird
    /// vor dem konfigurierten PAT und vor anonymem Zugriff für die owner/name-Auflösung verwendet.</summary>
    [Fact]
    public async Task Resolve_FullNameMappingHatVorrangVorPatUndAnonym()
    {
        using var harness = new StatisticsCredentialTestHarness(
            _ => StatisticsCredentialTestHarness.Json(MetadataJson(RepositoryId)),
            request =>
            {
                var segments = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                return StatisticsCredentialTestHarness.Json(
                    "{\"token\":\"installation-token-" + segments[2] + "\",\"expires_at\":\""
                    + StatisticsCredentialTestHarness.Now.AddHours(1).ToString("O", CultureInfo.InvariantCulture) + "\"}");
            },
            pat: "pat-test");
        var connectionId = await harness.SeedConnectionAsync("app-a", TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(connectionId, 701, RepositoryId, FullName, TestContext.Current.CancellationToken);

        var resolved = await harness.Resolver.ResolveAsync(
            "octo",
            "demo",
            RepositoryDiscoverySource.Configured,
            updateCanonicalMetadata: true,
            TestContext.Current.CancellationToken);

        resolved.Should().Be(RepositoryId);
        harness.ApiHandler.Requests.Should().ContainSingle("die erste Installation ist bereits erfolgreich");
        harness.ApiHandler.Requests[0].Authorization.Should().Be("Bearer installation-token-701");
        harness.ApiHandler.Requests.Should().NotContain(r => r.Authorization == "Bearer pat-test",
            "das PAT wird erst nach sämtlichen FullName-Installations-Mappings geprüft");
        harness.ApiHandler.Requests.Should().NotContain(r => r.Authorization == null,
            "anonym ist der letzte Fallback und wird bei erfolgreicher Installation nicht berührt");
    }

    /// <summary>Der positive Cache endet nach 15 Minuten: Vergibt GitHub denselben Namen danach an
    /// ein neues Repository mit neuer numerischer Id, wird diese neue Id erkannt und katalogisiert.</summary>
    [Fact]
    public async Task Resolve_NamenswiedervergabeLiefertNachCacheablaufNeueNumerischeId()
    {
        const long firstId = 123456789;
        const long reassignedId = 987654321;
        var metadataRequests = 0;
        using var harness = new StatisticsCredentialTestHarness(_ =>
        {
            metadataRequests++;
            return StatisticsCredentialTestHarness.Json(MetadataJson(metadataRequests == 1 ? firstId : reassignedId));
        });

        var first = await harness.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        var cached = await harness.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.AppSnapshot, true, TestContext.Current.CancellationToken);
        harness.Time.Advance(GitHubRepositoryIdentityResolutionCache.EntryLifetime + TimeSpan.FromSeconds(1));
        var reassigned = await harness.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.AppSnapshot, true, TestContext.Current.CancellationToken);

        first.Should().Be(firstId);
        cached.Should().Be(firstId, "vor dem Ablauf wird keine zweite API-Auflösung ausgeführt");
        reassigned.Should().Be(reassignedId,
            "nach Cacheablauf wird die numerische Identität erneut geprüft und eine Namenswiedervergabe erkannt");
        metadataRequests.Should().Be(2);
        var catalogIds = await harness.Db.Context.GitHubRepositoryCatalogEntries
            .OrderBy(e => e.RepositoryId)
            .Select(e => e.RepositoryId)
            .ToListAsync(TestContext.Current.CancellationToken);
        catalogIds.Should().Equal(
            new[] { firstId, reassignedId },
            "beide numerischen Identitäten bleiben als getrennte stabile Katalogeinträge erhalten");
    }
}
