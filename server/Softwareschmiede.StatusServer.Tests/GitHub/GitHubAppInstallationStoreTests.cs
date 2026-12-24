using FluentAssertions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Unit-Tests des persistenten Installation↔Repository-Zuordnungsspeichers.</summary>
public sealed class GitHubAppInstallationStoreTests
{
    /// <summary>Upsert legt Installationen an und aktualisiert Kontodaten; Repositories
    /// werden ergänzt, aktualisiert (Namensänderung) und entfernt, ohne Duplikate zu erzeugen.</summary>
    [Fact]
    public async Task UpsertAddAndRemoveRepositoriesRoundtrip()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var connectionId = await SeedConnectionAsync(testDb, 1001, ct);
        var store = new GitHubAppInstallationStore(testDb.Context, TimeProvider.System);

        var rowId = await store.UpsertInstallationAsync(connectionId, 111, "octo-org", "Organization", ct);
        rowId.Should().NotBeEmpty();

        var added = await store.AddRepositoriesAsync(
            connectionId,
            111,
            new[]
            {
                new GitHubInstallationRepositoryInfo(5001, "octo/alpha"),
                new GitHubInstallationRepositoryInfo(5002, "octo/beta"),
            },
            ct);
        added.Should().Be(2);

        // Erneutes Hinzufügen erzeugt keine Duplikate, aktualisiert aber den Namen.
        var reAdded = await store.AddRepositoriesAsync(
            connectionId,
            111,
            new[] { new GitHubInstallationRepositoryInfo(5001, "octo/alpha-renamed") },
            ct);
        reAdded.Should().Be(0);

        var installations = await store.GetInstallationsAsync(connectionId, ct);
        installations.Should().HaveCount(1);
        var installation = installations[0];
        installation.InstallationId.Should().Be(111);
        installation.AccountLogin.Should().Be("octo-org");
        installation.AccountType.Should().Be("Organization");
        installation.Repositories.Should().HaveCount(2);
        installation.Repositories.Single(r => r.RepositoryId == 5001).FullName.Should().Be("octo/alpha-renamed");

        var removed = await store.RemoveRepositoriesAsync(connectionId, 111, new[] { 5001L }, ct);
        removed.Should().Be(1);
        (await store.GetInstallationsAsync(connectionId, ct))[0].Repositories
            .Should().ContainSingle(r => r.RepositoryId == 5002);

        // Kontodaten-Update über Upsert.
        await store.UpsertInstallationAsync(connectionId, 111, "octo-org-neu", "Organization", ct);
        (await store.GetInstallationsAsync(connectionId, ct))[0].AccountLogin.Should().Be("octo-org-neu");

        (await store.RemoveInstallationAsync(connectionId, 111, ct)).Should().BeTrue();
        (await store.RemoveInstallationAsync(connectionId, 111, ct)).Should().BeFalse();
        (await store.GetInstallationsAsync(connectionId, ct)).Should().BeEmpty();
    }

    /// <summary>Überlappende Repositories mehrerer Installationen (derselben App und
    /// verschiedener Apps) bleiben getrennte, eindeutig abrufbare Zuordnungen.</summary>
    [Fact]
    public async Task OverlappingRepositoriesStaySeparatePerInstallationAndApp()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var firstConnection = await SeedConnectionAsync(testDb, 2001, ct);
        var secondConnection = await SeedConnectionAsync(testDb, 2002, ct);
        var store = new GitHubAppInstallationStore(testDb.Context, TimeProvider.System);

        // Installation 111 und 112 derselben App sowie Installation 211 einer zweiten
        // App teilen sich dasselbe Repository 5001.
        foreach (var (connection, installation) in new[] { (firstConnection, 111L), (firstConnection, 112L), (secondConnection, 211L) })
        {
            await store.UpsertInstallationAsync(connection, installation, "octo-org", "Organization", ct);
            await store.AddRepositoriesAsync(
                connection,
                installation,
                new[] { new GitHubInstallationRepositoryInfo(5001, "octo/shared") },
                ct);
        }

        var hitsById = await store.FindMappingsByRepositoryIdAsync(5001, ct);
        hitsById.Should().HaveCount(3);
        hitsById.Select(h => (h.ConnectionId, h.InstallationId)).Should().BeEquivalentTo(
            new[]
            {
                (firstConnection, 111L),
                (firstConnection, 112L),
                (secondConnection, 211L),
            });

        var hitsByName = await store.FindMappingsByFullNameAsync("OCTO/Shared", ct);
        hitsByName.Should().HaveCount(3);

        // Das Entfernen einer Installation lässt die Zuordnungen der anderen unberührt.
        (await store.RemoveInstallationAsync(firstConnection, 111, ct)).Should().BeTrue();
        (await store.FindMappingsByRepositoryIdAsync(5001, ct)).Should().HaveCount(2);
        (await store.GetInstallationsAsync(firstConnection, ct)).Should().ContainSingle(i => i.InstallationId == 112);
        (await store.GetInstallationsAsync(secondConnection, ct)).Should().ContainSingle(i => i.InstallationId == 211);
    }

    /// <summary>Der vollständige Bestandsabgleich ergänzt fehlende Installationen und
    /// Repositories, entfernt Entfallenes und bestätigt Bestehendes.</summary>
    [Fact]
    public async Task ReconcileAppliesFullSnapshot()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var connectionId = await SeedConnectionAsync(testDb, 3001, ct);
        var store = new GitHubAppInstallationStore(testDb.Context, TimeProvider.System);

        // Ausgangsbestand: Installation 111 (Repos 5001, 5002) und Installation 112 (Repo 5003).
        await store.UpsertInstallationAsync(connectionId, 111, "octo-org", "Organization", ct);
        await store.AddRepositoriesAsync(
            connectionId,
            111,
            new[]
            {
                new GitHubInstallationRepositoryInfo(5001, "octo/alpha"),
                new GitHubInstallationRepositoryInfo(5002, "octo/beta"),
            },
            ct);
        await store.UpsertInstallationAsync(connectionId, 112, "octo-user", "User", ct);
        await store.AddRepositoriesAsync(
            connectionId,
            112,
            new[] { new GitHubInstallationRepositoryInfo(5003, "octo/gamma") },
            ct);

        // API-Bestand: Installation 111 hat Repo 5002 entfernt und 5004 hinzugewonnen,
        // Installation 112 ist entfallen, Installation 113 ist neu.
        var snapshot = new[]
        {
            new GitHubApiInstallationSnapshot(
                111,
                "octo-org",
                "Organization",
                new[]
                {
                    new GitHubInstallationRepositoryInfo(5001, "octo/alpha"),
                    new GitHubInstallationRepositoryInfo(5004, "octo/delta"),
                }),
            new GitHubApiInstallationSnapshot(
                113,
                "octo-neu",
                "User",
                new[] { new GitHubInstallationRepositoryInfo(5005, "octo/epsilon") }),
        };

        var result = await store.ReconcileAsync(connectionId, snapshot, ct);
        result.InstallationsAdded.Should().Be(1);
        result.InstallationsRemoved.Should().Be(1);
        result.RepositoriesAdded.Should().Be(2);
        result.RepositoriesRemoved.Should().Be(2);

        var installations = await store.GetInstallationsAsync(connectionId, ct);
        installations.Select(i => i.InstallationId).Should().BeEquivalentTo(new[] { 111L, 113L });
        installations.Single(i => i.InstallationId == 111).Repositories
            .Select(r => r.RepositoryId).Should().BeEquivalentTo(new[] { 5001L, 5004L });
        (await store.FindMappingsByRepositoryIdAsync(5003, ct)).Should().BeEmpty();

        // Ein zweiter, unveränderter Abgleich ist idempotent.
        var secondRun = await store.ReconcileAsync(connectionId, snapshot, ct);
        secondRun.InstallationsAdded.Should().Be(0);
        secondRun.InstallationsRemoved.Should().Be(0);
        secondRun.RepositoriesAdded.Should().Be(0);
        secondRun.RepositoriesRemoved.Should().Be(0);
    }

    /// <summary>Ein leerer API-Bestand räumt die Zuordnung der Anbindung vollständig ab,
    /// ohne fremde Anbindungen zu berühren.</summary>
    [Fact]
    public async Task ReconcileEmptySnapshotClearsOnlyOwnConnection()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var own = await SeedConnectionAsync(testDb, 4001, ct);
        var foreign = await SeedConnectionAsync(testDb, 4002, ct);
        var store = new GitHubAppInstallationStore(testDb.Context, TimeProvider.System);

        foreach (var connection in new[] { own, foreign })
        {
            await store.UpsertInstallationAsync(connection, 111, "octo", "User", ct);
            await store.AddRepositoriesAsync(
                connection, 111, new[] { new GitHubInstallationRepositoryInfo(5001, "octo/a") }, ct);
        }

        await store.ReconcileAsync(own, Array.Empty<GitHubApiInstallationSnapshot>(), ct);

        (await store.GetInstallationsAsync(own, ct)).Should().BeEmpty();
        (await store.GetInstallationsAsync(foreign, ct)).Should().HaveCount(1);
    }

    private static async Task<Guid> SeedConnectionAsync(
        StatusServerTestDb testDb,
        long appId,
        CancellationToken cancellationToken)
    {
        var entity = new GitHubAppConnection
        {
            Id = Guid.NewGuid(),
            Name = $"Test-App {appId}",
            AppId = appId,
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow,
        };
        testDb.Context.GitHubAppConnections.Add(entity);
        await testDb.Context.SaveChangesAsync(cancellationToken);
        return entity.Id;
    }
}
