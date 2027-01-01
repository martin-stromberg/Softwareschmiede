using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Unit-Tests der reaktiven Auswertung von <c>installation</c>- und
/// <c>installation_repositories</c>-Webhooks.</summary>
public sealed class GitHubInstallationWebhookProcessorTests
{
    /// <summary>Ein <c>installation/created</c>-Webhook legt die Installation samt
    /// Repository-Zuordnung zeitnah an; ein <c>deleted</c>-Webhook entfernt sie wieder.</summary>
    [Fact]
    public async Task InstallationCreatedAndDeletedUpdateMapping()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var connectionId = await SeedConnectionAsync(testDb, 1001, ct);
        var (processor, store) = CreateProcessor(testDb);

        var created = await processor.ProcessAsync(
            connectionId,
            "installation",
            InstallationPayload("created"),
            ct);
        created.Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.InstallationUpserted);

        var installations = await store.GetInstallationsAsync(connectionId, ct);
        installations.Should().HaveCount(1);
        installations[0].InstallationId.Should().Be(123456);
        installations[0].AccountLogin.Should().Be("octo-org");
        installations[0].AccountType.Should().Be("Organization");
        installations[0].Repositories.Should().BeEquivalentTo(
            new[]
            {
                new GitHubInstallationRepositoryInfo(111, "octo-org/alpha"),
                new GitHubInstallationRepositoryInfo(222, "octo-org/beta"),
            });

        var deleted = await processor.ProcessAsync(
            connectionId,
            "installation",
            InstallationPayload("deleted"),
            ct);
        deleted.Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.InstallationRemoved);
        (await store.GetInstallationsAsync(connectionId, ct)).Should().BeEmpty();
    }

    /// <summary><c>installation_repositories</c>-Webhooks ergänzen und entfernen einzelne
    /// Repositories — auch dann, wenn der created-Webhook zuvor verpasst wurde.</summary>
    [Fact]
    public async Task InstallationRepositoriesAddedAndRemovedUpdateMapping()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var connectionId = await SeedConnectionAsync(testDb, 1002, ct);
        var (processor, store) = CreateProcessor(testDb);

        // Der created-Webhook ging verloren — der added-Webhook legt die Installation
        // vorsorglich an (Korrekturverhalten des reaktiven Pfads).
        var added = await processor.ProcessAsync(
            connectionId,
            "installation_repositories",
            RepositoriesPayload("added"),
            ct);
        added.Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.RepositoriesUpdated);

        var installations = await store.GetInstallationsAsync(connectionId, ct);
        installations.Should().HaveCount(1);
        installations[0].Repositories.Select(r => r.RepositoryId)
            .Should().BeEquivalentTo(new[] { 333L, 444L });

        var removed = await processor.ProcessAsync(
            connectionId,
            "installation_repositories",
            RepositoriesPayload("removed"),
            ct);
        removed.Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.RepositoriesUpdated);
        (await store.GetInstallationsAsync(connectionId, ct))[0].Repositories
            .Select(r => r.RepositoryId).Should().BeEquivalentTo(new[] { 444L });
    }

    /// <summary>Unbekannte Aktionen, fremde Ereignistypen, defektes JSON und unvollständige
    /// Payloads werden wirkungslos ignoriert, ohne einen Fehler zu werfen.</summary>
    [Fact]
    public async Task UnknownOrMalformedPayloadsAreIgnoredWithoutEffect()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var connectionId = await SeedConnectionAsync(testDb, 1003, ct);
        var (processor, store) = CreateProcessor(testDb);

        (await processor.ProcessAsync(connectionId, "issues", InstallationPayload("created"), ct))
            .Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.Ignored);
        (await processor.ProcessAsync(connectionId, "installation", InstallationPayload("suspend"), ct))
            .Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.Ignored);
        (await processor.ProcessAsync(connectionId, "installation", Encoding.UTF8.GetBytes("{kein json"), ct))
            .Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.Ignored);
        (await processor.ProcessAsync(connectionId, "installation", Encoding.UTF8.GetBytes("{\"action\":\"created\"}"), ct))
            .Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.Ignored);
        (await processor.ProcessAsync(connectionId, "installation_repositories", RepositoriesPayload("renamed"), ct))
            .Outcome.Should().Be(GitHubInstallationWebhookProcessingOutcome.Ignored);

        (await store.GetInstallationsAsync(connectionId, ct)).Should().BeEmpty();
    }

    private static byte[] InstallationPayload(string action)
        => Encoding.UTF8.GetBytes($$"""
        {
          "action": "{{action}}",
          "installation": {
            "id": 123456,
            "account": { "login": "octo-org", "type": "Organization" }
          },
          "repositories": [
            { "id": 111, "name": "alpha", "full_name": "octo-org/alpha" },
            { "id": 222, "name": "beta", "full_name": "octo-org/beta" }
          ]
        }
        """);

    private static byte[] RepositoriesPayload(string action)
        => Encoding.UTF8.GetBytes($$"""
        {
          "action": "{{action}}",
          "installation": {
            "id": 123456,
            "account": { "login": "octo-org", "type": "Organization" }
          },
          "repositories_added": [
            { "id": 333, "full_name": "octo-org/gamma" },
            { "id": 444, "full_name": "octo-org/delta" }
          ],
          "repositories_removed": [
            { "id": 333, "full_name": "octo-org/gamma" }
          ]
        }
        """);

    private static (GitHubInstallationWebhookProcessor Processor, GitHubAppInstallationStore Store) CreateProcessor(
        StatusServerTestDb testDb)
    {
        var store = new GitHubAppInstallationStore(testDb.Context, TimeProvider.System);
        var processor = new GitHubInstallationWebhookProcessor(
            store,
            NullLogger<GitHubInstallationWebhookProcessor>.Instance);
        return (processor, store);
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
