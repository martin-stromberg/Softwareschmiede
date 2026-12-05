using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>End-to-End-Nachweis, dass der produktive WPF-Admin-Client die Wizard-Daten
/// über die echte Admin-API überträgt und der Server sie vollständig im SecretStorage ablegt.</summary>
public sealed class GitHubAppWizardClientIntegrationTests
{
    /// <summary>Der Produktivclient legt über den Relay-Token eine vollständige Anbindung an;
    /// der Status-Endpunkt meldet Vollständigkeit und beide Geheimnisse sind serverseitig lesbar,
    /// ohne in API-Antworten aufzutauchen.</summary>
    [Fact]
    public async Task ProductionClient_TransmitsWizardData_ToRealAdminApiAndSecretStorage()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var httpClient = factory.CreateClient();
        var seeder = new StatusServerDbSeeder(factory);
        var ct = TestContext.Current.CancellationToken;
        var relayToken = await seeder.SeedRelayTokenAsync("github-wizard-client");
        var sut = new GitHubAppAdminClient(httpClient);
        var apiBase = new Uri(httpClient.BaseAddress!, "api/admin/github-apps/");
        var privateKey = TestRsaKey.CreatePrivateKeyPem();
        const string webhookSecret = "wizard-hook-secret-end-to-end";

        var emptyStatus = await sut.GetStatusAsync(apiBase, relayToken.Plaintext, ct);
        emptyStatus.IsComplete.Should().BeFalse();
        emptyStatus.TotalCount.Should().Be(0);

        var saved = await sut.CreateAsync(
            apiBase,
            relayToken.Plaintext,
            new GitHubAppAdminConnectionInput("Wizard-App", 424242, privateKey, webhookSecret),
            ct);

        saved.IsComplete.Should().BeTrue();
        var status = await sut.GetStatusAsync(apiBase, relayToken.Plaintext, ct);
        status.IsComplete.Should().BeTrue();
        status.TotalCount.Should().Be(1);
        status.CompleteCount.Should().Be(1);

        await using var scope = factory.Services.CreateAsyncScope();
        var secretStorage = scope.ServiceProvider.GetRequiredService<ProtectedSecretStorage>();
        (await secretStorage.GetSecretAsync($"github-app/{saved.Id:N}/private-key", ct))
            .Should().Be(privateKey);
        (await secretStorage.GetSecretAsync($"github-app/{saved.Id:N}/webhook-secret", ct))
            .Should().Be(webhookSecret);
    }
}
