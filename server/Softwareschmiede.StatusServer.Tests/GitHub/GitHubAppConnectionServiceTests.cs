using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Tests für die serverseitige Verwaltung von GitHub-App-Anbindungen.</summary>
public sealed class GitHubAppConnectionServiceTests
{
    /// <summary>Create persistiert Metadaten und Secrets getrennt, meldet die Anbindung vollständig
    /// und lässt serverinternes Authentifizierungsmaterial wieder zusammenführen.</summary>
    [Fact]
    public async Task Create_PersistsMetadataAndSeparatedSecrets()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var directory = CreateTempDirectory();
        try
        {
            var storage = new ProtectedSecretStorage(directory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            var sut = CreateSut(db, storage);
            var privateKey = TestRsaKey.CreatePrivateKeyPem();
            var created = await sut.CreateAsync(
                new GitHubAppConnectionInput("Meine App", 123456, privateKey, "hook-secret"), ct);

            created.Id.Should().NotBeEmpty();
            created.IsComplete.Should().BeTrue();
            created.HasPrivateKey.Should().BeTrue();
            created.HasWebhookSecret.Should().BeTrue();
            created.ToString().Should().NotContain(privateKey);
            created.ToString().Should().NotContain("hook-secret");

            var entity = await db.Context.GitHubAppConnections.SingleAsync(ct);
            entity.Name.Should().Be("Meine App");
            entity.AppId.Should().Be(123456);

            var material = await sut.GetAuthenticationMaterialAsync(created.Id, ct);
            material.Should().NotBeNull();
            material!.AppId.Should().Be(123456);
            material.PrivateKey.Should().Be(privateKey);
            (await sut.GetWebhookSecretAsync(created.Id, ct)).Should().Be("hook-secret");

            var status = await sut.GetStatusAsync(ct);
            status.TotalCount.Should().Be(1);
            status.CompleteCount.Should().Be(1);
            status.IncompleteCount.Should().Be(0);
            status.IsComplete.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Dieselbe GitHub-App-Id darf mehrfach verwaltet werden; die serverseitigen
    /// Anbindungs-Ids bleiben eindeutig und unterscheiden die Instanzen.</summary>
    [Fact]
    public async Task Create_AllowsDuplicateAppIdWithDistinctConnectionIds()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var directory = CreateTempDirectory();
        try
        {
            var sut = CreateSut(db, new ProtectedSecretStorage(directory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="));
            var input1 = new GitHubAppConnectionInput("Installation A", 42, TestRsaKey.CreatePrivateKeyPem(), "secret-a");
            var input2 = new GitHubAppConnectionInput("Installation B", 42, TestRsaKey.CreatePrivateKeyPem(), "secret-b");

            var first = await sut.CreateAsync(input1, ct);
            var second = await sut.CreateAsync(input2, ct);

            first.Id.Should().NotBe(second.Id);
            first.AppId.Should().Be(second.AppId);
            var all = await sut.ListAsync(ct);
            all.Should().HaveCount(2);
            all.Select(c => c.Id).Should().OnlyHaveUniqueItems();
            all.Select(c => c.AppId).Should().AllBeEquivalentTo(42);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Update ersetzt Metadaten und beide Secrets; Delete entfernt die Anbindung
    /// und ihre Secrets, sodass kein Authentifizierungsmaterial mehr verfügbar ist.</summary>
    [Fact]
    public async Task UpdateAndDelete_ReplaceAndRemoveConnection()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var directory = CreateTempDirectory();
        try
        {
            var sut = CreateSut(db, new ProtectedSecretStorage(directory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="));
            var originalKey = TestRsaKey.CreatePrivateKeyPem();
            var updatedKey = TestRsaKey.CreatePrivateKeyPem();
            var created = await sut.CreateAsync(
                new GitHubAppConnectionInput("alt", 1, originalKey, "old-secret"), ct);

            var updated = await sut.UpdateAsync(created.Id,
                new GitHubAppConnectionInput("neu", 2, updatedKey, "new-secret"), ct);
            updated.Should().NotBeNull();
            updated!.Name.Should().Be("neu");
            updated.AppId.Should().Be(2);
            updated.IsComplete.Should().BeTrue();

            var material = await sut.GetAuthenticationMaterialAsync(created.Id, ct);
            material!.PrivateKey.Should().Be(updatedKey);
            material.AppId.Should().Be(2);

            (await sut.DeleteAsync(created.Id, ct)).Should().BeTrue();
            (await sut.GetAsync(created.Id, ct)).Should().BeNull();
            (await sut.GetAuthenticationMaterialAsync(created.Id, ct)).Should().BeNull();
            (await sut.GetWebhookSecretAsync(created.Id, ct)).Should().BeNull();
            (await sut.DeleteAsync(created.Id, ct)).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Ungültige Eingaben — insbesondere ein nicht parsebarer Private Key —
    /// werden vor jeder Persistenz abgelehnt.</summary>
    [Fact]
    public async Task Create_InvalidInput_IsRejectedBeforePersistence()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var directory = CreateTempDirectory();
        try
        {
            var sut = CreateSut(db, new ProtectedSecretStorage(directory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="));
            var act = () => sut.CreateAsync(
                new GitHubAppConnectionInput("App", 1, "kein pem", "secret"), ct);

            await act.Should().ThrowAsync<ArgumentException>();
            (await db.Context.GitHubAppConnections.CountAsync(ct)).Should().Be(0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static GitHubAppConnectionService CreateSut(StatusServerTestDb db, ProtectedSecretStorage storage)
        => new(db.Context, storage, new TestTimeProvider());

    private static string CreateTempDirectory()
        => Path.Combine(Path.GetTempPath(), $"github-app-service-tests-{Guid.NewGuid():N}");
}
