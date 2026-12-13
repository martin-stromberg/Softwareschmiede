using System.Net;
using FluentAssertions;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Tests für <see cref="GitHubStatusService"/> zur automatischen Repository-Erkennung:
/// Paginierung, Filterung, Merge, Cache-/Stale-Verhalten, Kappung und Konfigurationsfehler.</summary>
public sealed partial class GitHubStatusServiceTests
{
    private static void EnableTokenDiscovery(Options.GitHubOptions gitHub)
    {
        gitHub.AutoDiscover = true;
        gitHub.Token = "test-pat-token";
    }

    private static HttpResponseMessage DiscoveryOrEmpty(
        HttpRequestMessage request, Func<string?> discoveryPayload)
    {
        var path = request.RequestUri!.AbsoluteUri;
        if (path.Contains("/user/repos", StringComparison.Ordinal)
            || path.Contains("/users/", StringComparison.Ordinal))
        {
            var payload = discoveryPayload();
            return payload is null
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : Json(payload);
        }

        return EmptyRepoEndpointResponse();
    }

    private static int PageOf(string uri)
    {
        var query = uri.Split('?', 2);
        if (query.Length < 2)
            return 1;
        foreach (var part in query[1].Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "page")
                return int.Parse(kv[1]);
        }

        return 1;
    }

    private static bool IsDiscoveryRequest(string uri)
        => uri.Contains("api.github.com/user/repos", StringComparison.Ordinal)
            || uri.Contains("api.github.com/users/", StringComparison.Ordinal);

    private sealed class BlockingDiscoveryHandler : HttpMessageHandler
    {
        private int _discoveryCallCount;

        public TaskCompletionSource FirstDiscoveryStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseFirstDiscovery { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int DiscoveryCallCount => Volatile.Read(ref _discoveryCallCount);

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.Contains("/user/repos", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _discoveryCallCount) == 1)
                {
                    FirstDiscoveryStarted.TrySetResult();
                    await ReleaseFirstDiscovery.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                return Json(DiscoveryPageJson(DiscoveryRepoJson("owner/auto")));
            }

            return EmptyRepoEndpointResponse();
        }
    }

    /// <summary>Bei deaktivierter Discovery erfolgen keine Discovery-Aufrufe; explizite
    /// Reihenfolge und Duplikate bleiben unverändert.</summary>
    [Fact]
    public async Task GetRepositoryStatusesAsync_AutoDiscoverDisabled_DoesNotCallDiscoveryAndPreservesExplicitBehavior()
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(_ => EmptyRepoEndpointResponse());
        var sut = CreateSut(handler, time, repositories: ["b/repo2", "a/repo1", "b/repo2"]);

        var result = await sut.GetRepositoryStatusesAsync(TestContext.Current.CancellationToken);

        result.Select(r => r.DisplayName).Should().Equal("b/repo2", "a/repo1", "b/repo2");
        handler.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri));
        // Der doppelte Eintrag erzeugt keine neuen HTTP-Aufrufe (TTL-Cache) — nur 2 × 4 Endpunkte
        // (inkl. Metadaten-Endpunkt zur numerischen Id-Auflösung).
        handler.CallCount.Should().Be(8);
    }

    /// <summary>Zwei Pages (voll + partiell) werden mit per_page=100 und aufsteigender page abgerufen.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_TokenDiscovery_PaginatesAllPages()
    {
        var time = new TestTimeProvider();
        var page1 = "[" + string.Join(",", Enumerable.Range(1, 100).Select(i => DiscoveryRepoJson($"owner/auto{i:D3}"))) + "]";
        var page2 = DiscoveryPageJson(
            DiscoveryRepoJson("owner/auto101"),
            DiscoveryRepoJson("owner/auto102"),
            DiscoveryRepoJson("owner/auto103"));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request,
            () => PageOf(request.RequestUri!.AbsoluteUri) == 1 ? page1 : page2));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: EnableTokenDiscovery);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        var discoveryRequests = handler.RecordedRequests.Where(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal)).ToList();
        discoveryRequests.Should().HaveCount(2);
        discoveryRequests[0].Uri.Should().Contain("per_page=100").And.Contain("page=1");
        discoveryRequests[1].Uri.Should().Contain("page=2");
        overview.Discovery.Should().NotBeNull();
        overview.Discovery!.RepositoryCount.Should().Be(103);
        overview.Discovery.Error.Should().BeNull();
        overview.Discovery.Mode.Should().Be("user-token");
        overview.Repositories.Should().HaveCount(103);
    }

    /// <summary>affiliation, visibility, sort, aufgelöste direction und per_page stecken in der Discovery-URL.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_TokenDiscovery_UsesConfiguredQueryParameters()
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => "[]"));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverAffiliation = "Owner,Collaborator";
            gitHub.AutoDiscoverVisibility = "all";
            gitHub.AutoDiscoverSort = "updated";
            gitHub.AutoDiscoverSortDirection = "asc";
        });

        await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        var url = handler.RecordedRequests.Single(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal)).Uri;
        url.Should().Contain("affiliation=owner%2Ccollaborator");
        url.Should().Contain("visibility=all");
        url.Should().Contain("sort=updated");
        url.Should().Contain("direction=asc");
        url.Should().Contain("per_page=100");
    }

    /// <summary>Standardfilterung blendet Archive, Forks und private Repositories aus.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_DefaultFilters_ExcludesArchivedForksAndPrivate()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/normal"),
            DiscoveryRepoJson("owner/archiviert", archived: true),
            DiscoveryRepoJson("owner/abzweig", fork: true),
            DiscoveryRepoJson("owner/privat", isPrivate: true));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: EnableTokenDiscovery);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/normal");
    }

    /// <summary>Die Opt-in-Filter zeigen archivierte Repositories bzw. Forks.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_IncludeArchivedAndForks_IncludesThem()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/normal"),
            DiscoveryRepoJson("owner/archiviert", archived: true),
            DiscoveryRepoJson("owner/abzweig", fork: true),
            DiscoveryRepoJson("owner/privat", isPrivate: true));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverIncludeArchived = true;
            gitHub.AutoDiscoverIncludeForks = true;
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().BeEquivalentTo(
            ["owner/normal", "owner/archiviert", "owner/abzweig"]);
    }

    /// <summary>Private Repositories erscheinen bei visibility=all zusammen mit öffentlichen.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_VisibilityAll_IncludesPrivateRepositories()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/oeffentlich"),
            DiscoveryRepoJson("owner/privat", isPrivate: true));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverVisibility = "all";
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().BeEquivalentTo(
            ["owner/oeffentlich", "owner/privat"]);
    }

    /// <summary>Bei visibility=private werden ausschließlich private Repositories übernommen.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_VisibilityPrivate_IncludesOnlyPrivateRepositories()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/oeffentlich"),
            DiscoveryRepoJson("owner/privat", isPrivate: true));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverVisibility = "private";
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/privat");
    }

    /// <summary>Eine exakt volle Seite (100 Einträge) beendet die Paginierung nicht vorzeitig;
    /// erst die leere oder partiell gefüllte Abschlussseite endet sie.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task GetRepositoryStatusOverviewAsync_TokenDiscovery_ContinuesPastExactlyFullPage(int closingEntries)
    {
        var time = new TestTimeProvider();
        var page1 = string.Join(",", Enumerable.Range(1, 100).Select(i => DiscoveryRepoJson($"owner/auto{i:D3}")));
        var page2 = string.Join(",", Enumerable.Range(101, closingEntries).Select(i => DiscoveryRepoJson($"owner/auto{i:D3}")));
        var page2Json = closingEntries == 0 ? "[]" : "[" + page2 + "]";
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request,
            () => PageOf(request.RequestUri!.AbsoluteUri) == 1 ? "[" + page1 + "]" : page2Json));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: EnableTokenDiscovery);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        var discoveryRequests = handler.RecordedRequests
            .Where(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal)).ToList();
        discoveryRequests.Should().HaveCount(2);
        discoveryRequests[1].Uri.Should().Contain("page=2");
        overview.Discovery!.RepositoryCount.Should().Be(100 + closingEntries);
    }

    /// <summary>Matrix über alle gültigen sort-/direction-Werte: korrekte URL-Parameter,
    /// kein Konfigurationsfehler, korrekte Default-Richtungsauflösung.</summary>
    [Theory]
    [InlineData("created", null, "desc")]
    [InlineData("created", "asc", "asc")]
    [InlineData("created", "desc", "desc")]
    [InlineData("updated", null, "desc")]
    [InlineData("updated", "asc", "asc")]
    [InlineData("updated", "desc", "desc")]
    [InlineData("pushed", null, "desc")]
    [InlineData("pushed", "asc", "asc")]
    [InlineData("pushed", "desc", "desc")]
    [InlineData("full_name", null, "asc")]
    [InlineData("full_name", "asc", "asc")]
    [InlineData("full_name", "desc", "desc")]
    public async Task GetRepositoryStatusOverviewAsync_SortAndDirectionMatrix_AcceptsAllValidValues(
        string sort, string? direction, string expectedDirection)
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => "[]"));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverSort = sort;
            gitHub.AutoDiscoverSortDirection = direction;
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Discovery!.Error.Should().BeNull();
        var url = handler.RecordedRequests.Single(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal)).Uri;
        url.Should().Contain($"sort={sort}");
        url.Should().Contain($"direction={expectedDirection}");
    }

    /// <summary>Verhaltenstest der clientseitigen Discovery-Sortierung je Feld und Richtung:
    /// unterschiedliche created/updated/pushed-Zeitstempel erzeugen die erwartete Endreihenfolge.</summary>
    [Theory]
    [InlineData("created", "asc", "owner/beta,owner/gamma,owner/alpha")]
    [InlineData("created", "desc", "owner/alpha,owner/gamma,owner/beta")]
    [InlineData("updated", "asc", "owner/gamma,owner/alpha,owner/beta")]
    [InlineData("updated", "desc", "owner/beta,owner/alpha,owner/gamma")]
    [InlineData("pushed", "asc", "owner/alpha,owner/beta,owner/gamma")]
    [InlineData("pushed", "desc", "owner/gamma,owner/beta,owner/alpha")]
    public async Task GetRepositoryStatusOverviewAsync_DiscoverySort_OrdersByConfiguredFieldAndDirection(
        string sort, string direction, string expectedOrder)
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/alpha",
                createdAt: "2025-01-03T00:00:00Z",
                updatedAt: "2025-06-02T00:00:00Z",
                pushedAt: "2025-07-01T00:00:00Z"),
            DiscoveryRepoJson("owner/gamma",
                createdAt: "2025-01-02T00:00:00Z",
                updatedAt: "2025-06-01T00:00:00Z",
                pushedAt: "2025-07-03T00:00:00Z"),
            DiscoveryRepoJson("owner/beta",
                createdAt: "2025-01-01T00:00:00Z",
                updatedAt: "2025-06-03T00:00:00Z",
                pushedAt: "2025-07-02T00:00:00Z"));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverSort = sort;
            gitHub.AutoDiscoverSortDirection = direction;
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal(expectedOrder.Split(','));
    }

    /// <summary>Bei gleichem Sortierschlüssel entscheidet full_name als Tie-Breaker;
    /// unterschiedliche API-Reihenfolgen liefern dieselbe Endreihenfolge.</summary>
    [Theory]
    [InlineData("owner/zeta,owner/alpha,owner/mitte")]
    [InlineData("owner/mitte,owner/zeta,owner/alpha")]
    public async Task GetRepositoryStatusOverviewAsync_DiscoverySort_UsesFullNameTieBreaker(string names)
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(names.Split(',')
            .Select(n => DiscoveryRepoJson(n, updatedAt: "2025-06-01T00:00:00Z")).ToArray());
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverSort = "updated";
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/alpha", "owner/mitte", "owner/zeta");
    }

    /// <summary>Fehlende bzw. null-Zeitstempel bleiben vergleichbar; bei mehreren Nullwerten
    /// entscheidet weiterhin der dokumentierte full_name-Tie-Breaker.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_DiscoverySort_NullTimestamps_UseFullNameTieBreaker()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/zeta", updatedAt: null),
            DiscoveryRepoJson("owner/alpha", updatedAt: null));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverSort = "updated";
            gitHub.AutoDiscoverSortDirection = "asc";
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/alpha", "owner/zeta");
    }

    /// <summary>Nach TTL-Ablauf wird If-None-Match gesendet; bei 304 bleibt der Cache-Payload
    /// ohne Discoverability-Lücke erhalten, UsesStaleData bleibt false.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_DiscoveryRevalidation_SendsIfNoneMatchAndUses304Payload()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(DiscoveryRepoJson("owner/auto"));
        var handler = new FakeHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.Contains("/user/repos", StringComparison.Ordinal))
            {
                return request.Headers.IfNoneMatch.Count > 0
                    ? new HttpResponseMessage(HttpStatusCode.NotModified)
                    : Json(payload, etag: "\"e1\"");
            }

            return EmptyRepoEndpointResponse();
        });
        var sut = CreateSut(handler, time, repositories: [], cacheTtlSeconds: 10, configureGitHub: EnableTokenDiscovery);

        await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(11));
        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        var discoveryRequests = handler.RecordedRequests
            .Where(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal)).ToList();
        discoveryRequests.Should().HaveCount(2);
        discoveryRequests[1].IfNoneMatch.Should().Contain("\"e1\"");
        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/auto");
        overview.Discovery!.UsesStaleData.Should().BeFalse();
        overview.Discovery.Error.Should().BeNull();
    }

    /// <summary>Formal ungültige AutoDiscoverPublicOwner-Werte für jeweils einen eigenen Testfall.</summary>
    public static IEnumerable<object[]> InvalidPublicOwnerCases()
    {
        yield return new object[] { "bad/owner" };
        yield return new object[] { "wei ss" };
        yield return new object[] { "-leading" };
        yield return new object[] { "trailing-" };
        yield return new object[] { new string('a', 40) };
    }

    /// <summary>Formal ungültiger AutoDiscoverPublicOwner: kein HTTP-Aufruf, sichtbarer
    /// Konfigurationsfehler, explizite Repositories werden normal aggregiert.</summary>
    [Theory]
    [MemberData(nameof(InvalidPublicOwnerCases))]
    public async Task GetRepositoryStatusOverviewAsync_InvalidPublicOwner_ReturnsConfigurationErrorWithoutHttp(string owner)
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(_ => EmptyRepoEndpointResponse());
        var sut = CreateSut(handler, time, configureGitHub: gitHub =>
        {
            gitHub.AutoDiscover = true;
            gitHub.AutoDiscoverPublicOwner = owner;
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        handler.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri));
        overview.Discovery.Should().NotBeNull();
        overview.Discovery!.Error.Should().NotBeNullOrEmpty();
        overview.Repositories.Should().ContainSingle().Which.DisplayName.Should().Be("owner/repo");
    }

    /// <summary>Zeitlich gemischte Pages: UsesStaleData=true und FetchedUtc entspricht
    /// dem ältesten (stale) Datenstand, nicht dem frischeren.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_MixedFreshAndStalePages_UsesOldestFetchedUtc()
    {
        var time = new TestTimeProvider();
        var page1Entries = string.Join(",", Enumerable.Range(1, 100).Select(i => DiscoveryRepoJson($"owner/auto{i:D3}")));
        var page1 = "[" + page1Entries + "]";
        var page2 = DiscoveryPageJson(DiscoveryRepoJson("owner/auto101"));
        var round = 0;
        var handler = new FakeHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (!uri.Contains("/user/repos", StringComparison.Ordinal))
                return EmptyRepoEndpointResponse();

            var page = PageOf(uri);
            if (round == 0)
                return Json(page == 1 ? page1 : page2);

            // Zweite Runde: Page 1 frisch (200), Page 2 fehlerhaft (500 → stale Nutzung).
            return page == 1
                ? Json(page1)
                : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        var sut = CreateSut(handler, time, repositories: [], cacheTtlSeconds: 10, configureGitHub: EnableTokenDiscovery);

        var firstFetch = time.Now;
        await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);
        round = 1;
        time.Advance(TimeSpan.FromSeconds(11));
        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Discovery!.UsesStaleData.Should().BeTrue();
        overview.Discovery.Error.Should().NotBeNullOrEmpty();
        overview.Discovery.FetchedUtc.Should().Be(firstFetch);
        overview.Repositories.Should().HaveCount(101);
    }

    /// <summary>Explizite Einträge stehen zuerst; Owner/Repo und owner/repo werden nicht
    /// doppelt verarbeitet.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_Merge_ExplicitFirstAndDeduplicatesCaseInsensitive()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/repo"),
            DiscoveryRepoJson("other/x"));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: ["Owner/Repo"], configureGitHub: EnableTokenDiscovery);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal("Owner/Repo", "other/x");
        // Kein doppelter Endpunkt-Abruf für das deduplizierte Repository.
        handler.RecordedRequests.Count(r => r.Uri.Contains("/repos/Owner/Repo/", StringComparison.Ordinal)
            || r.Uri.Contains("/repos/owner/repo/", StringComparison.Ordinal)).Should().Be(3);
    }

    /// <summary>Fehlendes Token ohne Fallback: kein Discovery-HTTP-Aufruf, sichtbarer
    /// Konfigurationsfehler, explizite Repositories werden trotzdem aggregiert.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_MissingTokenWithoutFallback_ReturnsVisibleConfigurationError()
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(_ => EmptyRepoEndpointResponse());
        var sut = CreateSut(handler, time, configureGitHub: gitHub => gitHub.AutoDiscover = true);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        handler.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri));
        overview.Discovery!.Error.Should().Contain("Token");
        overview.Discovery.ErrorUtc.Should().Be(time.Now);
        overview.Repositories.Should().ContainSingle().Which.DisplayName.Should().Be("owner/repo");
    }

    /// <summary>Ohne Token und mit gültigem Owner wird /users/{owner}/repos?type=owner paginiert.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_PublicOwnerFallback_UsesUsersEndpoint()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(DiscoveryRepoJson("octocat/hello-world"));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: gitHub =>
        {
            gitHub.AutoDiscover = true;
            gitHub.AutoDiscoverPublicOwner = "octocat";
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        var url = handler.RecordedRequests.Single(r => r.Uri.Contains("/users/", StringComparison.Ordinal)).Uri;
        url.Should().Contain("/users/octocat/repos");
        url.Should().Contain("type=owner");
        url.Should().Contain("per_page=100");
        overview.Discovery!.Mode.Should().Be("public-owner");
        overview.Repositories.Select(r => r.DisplayName).Should().Equal("octocat/hello-world");
    }

    /// <summary>visibility=all/private ohne Token erzeugt einen verständlichen Konfigurationsfehler.</summary>
    [Theory]
    [InlineData("all")]
    [InlineData("private")]
    public async Task GetRepositoryStatusOverviewAsync_PublicOwnerFallback_RejectsPrivateVisibility(string visibility)
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(_ => EmptyRepoEndpointResponse());
        var sut = CreateSut(handler, time, configureGitHub: gitHub =>
        {
            gitHub.AutoDiscover = true;
            gitHub.AutoDiscoverPublicOwner = "octocat";
            gitHub.AutoDiscoverVisibility = visibility;
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        handler.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri));
        overview.Discovery!.Error.Should().Contain("öffentliche Repositories");
    }

    /// <summary>ghs_/ghr_-Tokenpräfixe erzeugen einen spezifischen Hinweis ohne HTTP-Aufruf.</summary>
    [Theory]
    [InlineData("ghs_abc123")]
    [InlineData("ghr_abc123")]
    public async Task GetRepositoryStatusOverviewAsync_InstallationTokenPrefix_ReturnsSpecificErrorWithoutHttp(string token)
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(_ => EmptyRepoEndpointResponse());
        var sut = CreateSut(handler, time, configureGitHub: gitHub =>
        {
            gitHub.AutoDiscover = true;
            gitHub.Token = token;
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        handler.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri));
        overview.Discovery!.Error.Should().Contain("benutzerbezogenes Token");
        overview.Discovery.Error.Should().NotContain(token);
    }

    /// <summary>403/429 bei /user/repos enthalten einen verständlichen Hinweis auf benutzerbezogene Tokens.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "403")]
    [InlineData(HttpStatusCode.TooManyRequests, "429")]
    public async Task GetRepositoryStatusOverviewAsync_DiscoveryForbidden_ContainsUserTokenHint(
        HttpStatusCode statusCode, string expectedStatusText)
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.Contains("/user/repos", StringComparison.Ordinal))
                return new HttpResponseMessage(statusCode);
            return EmptyRepoEndpointResponse();
        });
        var sut = CreateSut(handler, time, configureGitHub: EnableTokenDiscovery);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Discovery!.Error.Should().Contain(expectedStatusText);
        overview.Discovery.Error.Should().Contain("benutzerbezogenes Token");
        overview.Discovery.Error.Should().NotContain("test-pat-token");
    }

    /// <summary>Erfolgreiche erste Page plus fehlerhafte zweite Page ohne Stale erzeugt
    /// keine halbe Auto-Menge; explizite Repositories bleiben sichtbar.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_DiscoveryFailureWithoutStale_DoesNotShowPartialAutoRepositories()
    {
        var time = new TestTimeProvider();
        var page1 = "[" + string.Join(",", Enumerable.Range(1, 100).Select(i => DiscoveryRepoJson($"owner/auto{i:D3}"))) + "]";
        var handler = new FakeHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (!uri.Contains("/user/repos", StringComparison.Ordinal))
                return EmptyRepoEndpointResponse();
            return PageOf(uri) == 1
                ? Json(page1)
                : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        var sut = CreateSut(handler, time, configureGitHub: EnableTokenDiscovery);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Discovery!.Error.Should().NotBeNullOrEmpty();
        overview.Discovery.RepositoryCount.Should().Be(0);
        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/repo");
    }

    /// <summary>Ein alter Page-Payload wird bei Fehler weiterverwendet; UsesStaleData=true,
    /// Error/ErrorUtc sind gesetzt.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_DiscoveryFailureWithStale_UsesStaleAndReportsError()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(DiscoveryRepoJson("owner/auto"));
        var failing = false;
        var handler = new FakeHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (!uri.Contains("/user/repos", StringComparison.Ordinal))
                return EmptyRepoEndpointResponse();
            return failing
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : Json(payload);
        });
        var sut = CreateSut(handler, time, repositories: [], cacheTtlSeconds: 10, configureGitHub: EnableTokenDiscovery);

        await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);
        failing = true;
        time.Advance(TimeSpan.FromSeconds(11));
        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/auto");
        overview.Discovery!.UsesStaleData.Should().BeTrue();
        overview.Discovery.Error.Should().NotBeNullOrEmpty();
        overview.Discovery.ErrorUtc.Should().Be(time.Now);
    }

    /// <summary>Wiederholte Statusaufrufe innerhalb der TTL verursachen keine neuen Discovery-Aufrufe.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_DiscoveryWithinTtl_UsesCachedPages()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(DiscoveryRepoJson("owner/auto"));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], cacheTtlSeconds: 60, configureGitHub: EnableTokenDiscovery);

        await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(30));
        await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        handler.RecordedRequests.Count(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal)).Should().Be(1);
    }

    /// <summary>Zwei gleichzeitig startende Übersichtsaufrufe bei leerem/abgelaufenem Cache
    /// lösen für denselben Discovery-Endpunkt nur einen HTTP-Abruf aus.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_ParallelDiscoveryCacheMiss_FetchesDiscoveryOnlyOnce()
    {
        var time = new TestTimeProvider();
        var handler = new BlockingDiscoveryHandler();
        var sut = CreateSut(handler, time, repositories: [], cacheTtlSeconds: 60, configureGitHub: EnableTokenDiscovery);
        var ct = TestContext.Current.CancellationToken;

        var first = sut.GetRepositoryStatusOverviewAsync(ct);
        await handler.FirstDiscoveryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        var second = sut.GetRepositoryStatusOverviewAsync(ct);

        await Task.Delay(200, ct);
        handler.DiscoveryCallCount.Should().Be(1,
            "der zweite parallele Aufruf muss auf die laufende Befüllung desselben Cache-Schlüssels warten");

        handler.ReleaseFirstDiscovery.TrySetResult();
        var overviews = await Task.WhenAll(first, second);

        handler.DiscoveryCallCount.Should().Be(1);
        overviews[0].Repositories.Select(r => r.DisplayName).Should().Equal("owner/auto");
        overviews[1].Repositories.Select(r => r.DisplayName).Should().Equal("owner/auto");
    }

    /// <summary>Positive Obergrenze begrenzt nur zusätzliche Auto-Repositories und setzt
    /// IsTruncated/MaxRepositories.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_MaxRepositories_TruncatesAndReportsStatus()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("owner/aaa"),
            DiscoveryRepoJson("owner/bbb"));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            gitHub.AutoDiscoverMaxRepositories = 1;
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Discovery!.IsTruncated.Should().BeTrue();
        overview.Discovery.MaxRepositories.Should().Be(1);
        overview.Discovery.RepositoryCount.Should().Be(1);
        // Explizites Repository bleibt ungekürzt erhalten, genau ein Auto-Repository ergänzt.
        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/repo", "owner/aaa");
    }

    /// <summary>Ungültige Discovery-Optionswerte für jeweils einen eigenen Testfall.</summary>
    public static IEnumerable<object[]> InvalidDiscoveryOptionCases()
    {
        yield return new object[] { "affiliation", "owner,invalid" };
        yield return new object[] { "affiliation", string.Empty };
        yield return new object[] { "visibility", "internal" };
        yield return new object[] { "sort", "stars" };
        yield return new object[] { "sortDirection", "up" };
        yield return new object[] { "maxRepositories", -1 };
    }

    /// <summary>Ungültige affiliation/visibility/sort/direction/negative Obergrenze erzeugen
    /// jeweils keinen HTTP-Aufruf und einen klaren Fehler.</summary>
    [Theory]
    [MemberData(nameof(InvalidDiscoveryOptionCases))]
    public async Task GetRepositoryStatusOverviewAsync_InvalidDiscoveryOptions_ReturnConfigurationErrorWithoutHttp(
        string optionName, object invalidValue)
    {
        var time = new TestTimeProvider();
        var handler = new FakeHandler(_ => EmptyRepoEndpointResponse());
        var sut = CreateSut(handler, time, configureGitHub: gitHub =>
        {
            EnableTokenDiscovery(gitHub);
            switch (optionName)
            {
                case "affiliation":
                    gitHub.AutoDiscoverAffiliation = (string)invalidValue;
                    break;
                case "visibility":
                    gitHub.AutoDiscoverVisibility = (string)invalidValue;
                    break;
                case "sort":
                    gitHub.AutoDiscoverSort = (string)invalidValue;
                    break;
                case "sortDirection":
                    gitHub.AutoDiscoverSortDirection = (string)invalidValue;
                    break;
                case "maxRepositories":
                    gitHub.AutoDiscoverMaxRepositories = (int)invalidValue;
                    break;
                default:
                    throw new InvalidOperationException($"Unbekannte Testoption '{optionName}'.");
            }
        });

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        handler.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri),
            "ungültige Discovery-Konfiguration darf keinen HTTP-Aufruf auslösen");
        overview.Discovery!.Error.Should().NotBeNullOrEmpty();
        overview.Repositories.Should().ContainSingle().Which.DisplayName.Should().Be("owner/repo");
    }

    /// <summary>Ungültige API-Zeilen werden übersprungen, gültige Zeilen bleiben nutzbar.</summary>
    [Fact]
    public async Task GetRepositoryStatusOverviewAsync_InvalidDiscoveredFullName_SkipsOnlyThatEntry()
    {
        var time = new TestTimeProvider();
        var payload = DiscoveryPageJson(
            DiscoveryRepoJson("kein-slash-hier"),
            DiscoveryRepoJson("owner/gueltig"));
        var handler = new FakeHandler(request => DiscoveryOrEmpty(request, () => payload));
        var sut = CreateSut(handler, time, repositories: [], configureGitHub: EnableTokenDiscovery);

        var overview = await sut.GetRepositoryStatusOverviewAsync(TestContext.Current.CancellationToken);

        overview.Repositories.Select(r => r.DisplayName).Should().Equal("owner/gueltig");
        overview.Discovery!.Error.Should().BeNull();
    }
}
