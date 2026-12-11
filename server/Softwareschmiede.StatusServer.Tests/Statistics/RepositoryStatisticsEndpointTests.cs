using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Endpunkt-Tests der Repository-Statistikseite: Authentifizierung, verständliche
/// HTML-404, PRG des manuellen Refreshs, Antiforgery-Schutz und Root-Katalogabschnitt.</summary>
public sealed class RepositoryStatisticsEndpointTests
{
    private static async Task SeedCatalogEntryAsync(StatusWebApplicationFactory factory, long repositoryId, string fullName)
    {
        using var scope = factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<RepositoryStatisticsStore>();
        var parts = fullName.Split('/');
        await store.UpsertCatalogEntryAsync(
            repositoryId, parts[0], parts[1], "https://github.com/" + fullName, null,
            RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        await store.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<AuthTestClient> CreateAuthenticatedClientAsync(StatusWebApplicationFactory factory)
    {
        var client = AuthTestClient.Create(factory);
        await client.RegisterFirstUserAsync("admin", "Geheim-123", TestContext.Current.CancellationToken);
        return client;
    }

    /// <summary>AnonymeAufrufe werdenZumLoginWeitergeleitet.</summary>
    [Fact]
    public async Task GetStatistics_AnonymWirdZumLoginWeitergeleitet()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = AuthTestClient.Create(factory);

        var response = await client.Http.GetAsync("/repositories/42/statistics", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Match(loc => loc.Contains("/login") || loc.Contains("/register"),
            "anonyme Aufrufe werden wie bei bestehenden Seiten auf Login/Setup weitergeleitet");
    }

    /// <summary>UnbekannteId LiefertVerstaendlicheHtml404Kein500.</summary>
    [Fact]
    public async Task GetStatistics_UnbekannteIdLiefertVerstaendlicheHtml404()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var response = await client.Http.GetAsync("/repositories/987654321/statistics", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound, "unbekannte Ids erzeugen eine verständliche HTML-404, keinen 500er");
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        html.Should().Contain("Repository unbekannt");
    }

    /// <summary>BekannteId RendertStatistikseiteMitRefreshSchaltflaeche.</summary>
    [Fact]
    public async Task GetStatistics_BekannteIdRendertSeiteMitRefreshUndFortschritt()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);
        await SeedCatalogEntryAsync(factory, 42, "octo/demo");

        var response = await client.Http.GetAsync("/repositories/42/statistics", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        html.Should().Contain("Issue-Statistik octo/demo");
        html.Should().Contain("Aktualisierung läuft",
            "der erste Seitenaufruf reiht sofort ein; die unmögliche Parallelaktion ist deaktiviert statt erneut angeboten");
        html.Should().Contain("disabled aria-disabled=\"true\"");
        html.Should().Contain("/repositories/42/statistics/refresh");

        // Der Seitenaufruf löst die Erstbefüllung on-demand aus: der persistente
        // Sync-State ist eingereiht (der Worker ist in dieser Factory hermetisch deaktiviert).
        using var scope = factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<RepositoryStatisticsStore>();
        var state = await store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state.Should().NotBeNull("der erste Seitenaufruf reiht die Erstbefüllung persistent ein");
        state!.ScanKind.Should().Be(GitHubRepositoryStatisticsScanKind.Full, "ohne Watermark ist der erste Scan ein Full-Scan");
    }

    /// <summary>M1: Ein Fehler der best-effort-Katalogauffrischung darf einen vorhandenen
    /// Datenstand niemals in einen HTTP-500 verwandeln; die alten Werte bleiben sichtbar.</summary>
    [Fact]
    public async Task GetStatistics_KatalogauffrischungFehlerZeigtVorhandeneDatenMitHttp200()
    {
        await using var factory = new CatalogRefreshFailureFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);
        await SeedCatalogEntryAsync(factory, 42, "octo/demo");

        var dataTime = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            db.GitHubRepositoryStatisticsSnapshots.Add(new GitHubRepositoryStatisticsSnapshot
            {
                RepositoryId = 42,
                OpenIssuesCount = 17,
                ClosedIssuesCount = 5,
                Age0To7Count = 17,
                ComputedUtc = dataTime,
                DataThroughUtc = dataTime,
                HistoryDays = 30,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var response = await client.Http.GetAsync("/repositories/42/statistics", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK,
            "die Katalogpflege ist best-effort und darf bestehende Statistikdaten nicht unzugänglich machen");
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        html.Should().Contain("<div class=\"stat-metric-value\">17</div><div class=\"stat-metric-label\">Offene Issues</div>",
            "der zuletzt erfolgreiche Datenstand bleibt unverändert sichtbar");
        html.Should().Contain("Pull Requests werden nicht als Issues mitgezählt",
            "die fachliche PR-Ausnahme bleibt auch auf der Bestandsdatenansicht dauerhaft erklärt");
    }

    /// <summary>M1: Selbst wenn die für die 404-Entscheidung nötige Katalogauffrischung
    /// ausfällt, bleibt die Antwort kontrolliert (hier HTML-404 statt HTTP-500).</summary>
    [Fact]
    public async Task GetStatistics_KatalogauffrischungFehlerBeiUnbekannterIdBleibtKontrollierte404()
    {
        await using var factory = new CatalogRefreshFailureFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);

        var response = await client.Http.GetAsync("/repositories/987654321/statistics", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "ein best-effort-Katalogfehler wird abgefangen und erzeugt keinen unbehandelten Serverfehler");
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        html.Should().Contain("Repository unbekannt");
    }

    /// <summary>PostRefresh OhneAntiforgeryWirdAbgelehnt.</summary>
    [Fact]
    public async Task PostRefresh_OhneAntiforgeryWirdAbgelehnt()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);
        await SeedCatalogEntryAsync(factory, 42, "octo/demo");

        var response = await client.PostFormAsync(
            "/repositories/42/statistics/refresh",
            [],
            includeAntiforgery: false,
            cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Redirect);
        if (response.StatusCode == HttpStatusCode.Redirect)
        {
            response.Headers.Location!.ToString().Should().NotContain("statistics/refresh");
        }

        // Es wurde kein Scan gestartet.
        using var scope = factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<RepositoryStatisticsStore>();
        var state = await store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state.Should().BeNull("ohne gültiges Antiforgery wird nichts gestartet");
    }

    /// <summary>PostRefresh MitGueltigemTokenReihtEinUndLeitetUm.</summary>
    [Fact]
    public async Task PostRefresh_MitGueltigemTokenReihtEinUndLeitetUm()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);
        await SeedCatalogEntryAsync(factory, 42, "octo/demo");

        // Token aus der Statistikseite extrahieren.
        await client.RefreshAntiforgeryAsync("/repositories/42/statistics", TestContext.Current.CancellationToken);

        var response = await client.PostFormAsync(
            "/repositories/42/statistics/refresh",
            [],
            includeAntiforgery: true,
            cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect, "PRG verhindert versehentliches erneutes Absenden");
        response.Headers.Location!.ToString().Should().Contain("/repositories/42/statistics");
    }

    /// <summary>RootSeite EnthaeltKatalogabschnittMitStatistikLink.</summary>
    [Fact]
    public async Task RootSeite_EnthaeltKatalogabschnittMitStatistikLink()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = await CreateAuthenticatedClientAsync(factory);
        await SeedCatalogEntryAsync(factory, 42, "octo/demo");

        var response = await client.Http.GetAsync("/", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        html.Should().Contain("Repository-Statistiken");
        html.Should().Contain("/repositories/42/statistics");
        html.Should().Contain("octo/demo");
    }

    /// <summary>Factory, deren Katalogdienst beim Zugriff auf die GitHub-Options einen
    /// kontrollierten Infrastrukturfehler simuliert. Der Endpunkt muss diesen best-effort-
    /// Fehler abfangen und den bestehenden Katalog-/Statistikdatenbestand rendern.</summary>
    private sealed class CatalogRefreshFailureFactory : StatusWebApplicationFactory
    {
        /// <inheritdoc/>
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddScoped(_ => new ThrowingGitHubOptions());
                services.AddScoped(sp => new RepositoryCatalogService(
                    sp.GetRequiredService<RepositoryStatisticsStore>(),
                    sp.GetRequiredService<GitHubRepositoryIdentityResolver>(),
                    sp.GetRequiredService<GitHubAppInstallationStore>(),
                    sp.GetRequiredService<StatusServerDbContext>(),
                    sp.GetRequiredService<ThrowingGitHubOptions>()));
            });
        }
    }

    private sealed class ThrowingGitHubOptions : IOptions<GitHubOptions>
    {
        public GitHubOptions Value => throw new InvalidOperationException("Simulierter Ausfall der Katalog-Auffrischung.");
    }
}
