using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>HTTP-Tests der relay-token-geschützten Admin-API für GitHub-App-Anbindungen.</summary>
public sealed class GitHubAppAdminApiTests
{
    private const string BaseRoute = "/api/admin/github-apps";

    /// <summary>Unauthentifizierte, falsch authentifizierte und widerrufene Zugriffe werden mit
    /// 401 abgelehnt; ein gültiges Relay-Token berechtigt im Bearer-Header, während
    /// access_token-Query-Parameter bei dieser JSON-API bewusst nicht akzeptiert werden.</summary>
    [Fact]
    public async Task AdminApi_RequiresValidRelayToken()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeder = new StatusServerDbSeeder(factory);
        var ct = TestContext.Current.CancellationToken;

        (await client.GetAsync(BaseRoute, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "falsch");
        (await client.GetAsync(BaseRoute, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var token = await seeder.SeedRelayTokenAsync("github-admin-api");
        client.DefaultRequestHeaders.Authorization = null;
        // Query-Tokens sind für die JSON-API bewusst nicht zulässig (im Gegensatz
        // zum SignalR-Relay), damit Tokens nicht in URLs/Logs landen.
        (await client.GetAsync($"{BaseRoute}?access_token={Uri.EscapeDataString(token.Plaintext)}", ct))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Plaintext);
        (await client.GetAsync(BaseRoute, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await seeder.RevokeRelayTokenAsync(token.Token.Id)).Should().BeTrue();
        (await client.GetAsync(BaseRoute, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Die API legt mehrere Anbindungen (auch mit gleicher App-Id) an, listet sie,
    /// meldet ihren Vollständigkeitsstatus, aktualisiert und entfernt sie. Keine Antwort und
    /// keine reguläre Datenbankdatei enthält Private Key oder Webhook Secret im Klartext.</summary>
    [Fact]
    public async Task AdminApi_CrudStatusAndSecretSeparation()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var seeder = new StatusServerDbSeeder(factory);
        var ct = TestContext.Current.CancellationToken;
        var relayToken = await seeder.SeedRelayTokenAsync("github-admin-api");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", relayToken.Plaintext);

        var privateKey1 = TestRsaKey.CreatePrivateKeyPem();
        var privateKey2 = TestRsaKey.CreatePrivateKeyPem();
        var replacementKey = TestRsaKey.CreatePrivateKeyPem();
        const string webhookSecret1 = "hook-secret-alpha-9f27";
        const string webhookSecret2 = "hook-secret-beta-71cd";
        const string replacementSecret = "hook-secret-replacement-33aa";

        var firstResponse = await client.PostAsJsonAsync(BaseRoute, new
        {
            name = "Erste Installation",
            appId = 424242,
            privateKey = privateKey1,
            webhookSecret = webhookSecret1,
        }, ct);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstBody = await firstResponse.Content.ReadAsStringAsync(ct);
        firstBody.Should().NotContain(privateKey1);
        firstBody.Should().NotContain(webhookSecret1);
        using var firstDocument = JsonDocument.Parse(firstBody);
        var first = firstDocument.RootElement;
        var firstId = first.GetProperty("id").GetGuid();
        firstId.Should().NotBeEmpty();
        first.GetProperty("appId").GetInt64().Should().Be(424242);
        first.GetProperty("isComplete").GetBoolean().Should().BeTrue();
        first.TryGetProperty("privateKey", out _).Should().BeFalse();
        first.TryGetProperty("webhookSecret", out _).Should().BeFalse();

        var secondResponse = await client.PostAsJsonAsync(BaseRoute, new
        {
            name = "Zweite Installation derselben App",
            appId = 424242,
            privateKey = privateKey2,
            webhookSecret = webhookSecret2,
        }, ct);
        secondResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        using var secondDocument = JsonDocument.Parse(await secondResponse.Content.ReadAsStringAsync(ct));
        var secondId = secondDocument.RootElement.GetProperty("id").GetGuid();
        secondId.Should().NotBe(firstId);

        var listBody = await client.GetStringAsync(BaseRoute, ct);
        listBody.Should().NotContain(privateKey1);
        listBody.Should().NotContain(webhookSecret1);
        listBody.Should().NotContain(privateKey2);
        listBody.Should().NotContain(webhookSecret2);
        using var listDocument = JsonDocument.Parse(listBody);
        listDocument.RootElement.GetArrayLength().Should().Be(2);
        listDocument.RootElement.EnumerateArray().Select(e => e.GetProperty("appId").GetInt64())
            .Should().OnlyContain(appId => appId == 424242);
        listDocument.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetGuid())
            .Should().OnlyHaveUniqueItems();

        var statusBody = await client.GetStringAsync($"{BaseRoute}/status", ct);
        statusBody.Should().NotContain(webhookSecret1);
        using var statusDocument = JsonDocument.Parse(statusBody);
        statusDocument.RootElement.GetProperty("totalCount").GetInt32().Should().Be(2);
        statusDocument.RootElement.GetProperty("completeCount").GetInt32().Should().Be(2);
        statusDocument.RootElement.GetProperty("incompleteCount").GetInt32().Should().Be(0);
        statusDocument.RootElement.GetProperty("isComplete").GetBoolean().Should().BeTrue();

        var singleStatusBody = await client.GetStringAsync($"{BaseRoute}/{firstId}/status", ct);
        using var singleStatusDocument = JsonDocument.Parse(singleStatusBody);
        singleStatusDocument.RootElement.GetProperty("id").GetGuid().Should().Be(firstId);
        singleStatusDocument.RootElement.GetProperty("hasPrivateKey").GetBoolean().Should().BeTrue();
        singleStatusDocument.RootElement.GetProperty("hasWebhookSecret").GetBoolean().Should().BeTrue();
        singleStatusDocument.RootElement.GetProperty("isComplete").GetBoolean().Should().BeTrue();
        singleStatusDocument.RootElement.TryGetProperty("privateKey", out _).Should().BeFalse();
        singleStatusDocument.RootElement.TryGetProperty("webhookSecret", out _).Should().BeFalse();

        var updateResponse = await client.PutAsJsonAsync($"{BaseRoute}/{firstId}", new
        {
            name = "Umbenannte Installation",
            appId = 515151,
            privateKey = replacementKey,
            webhookSecret = replacementSecret,
        }, ct);
        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var updateBody = await updateResponse.Content.ReadAsStringAsync(ct);
        updateBody.Should().NotContain(replacementKey);
        updateBody.Should().NotContain(replacementSecret);
        using var updateDocument = JsonDocument.Parse(updateBody);
        updateDocument.RootElement.GetProperty("name").GetString().Should().Be("Umbenannte Installation");
        updateDocument.RootElement.GetProperty("appId").GetInt64().Should().Be(515151);
        updateDocument.RootElement.GetProperty("isComplete").GetBoolean().Should().BeTrue();

        var invalidResponse = await client.PutAsJsonAsync($"{BaseRoute}/{firstId}", new
        {
            name = "Ungültig",
            appId = 515151,
            privateKey = "kein PEM",
            webhookSecret = replacementSecret,
        }, ct);
        invalidResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await client.DeleteAsync($"{BaseRoute}/{secondId}", ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"{BaseRoute}/{secondId}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var remainingDocument = JsonDocument.Parse(await client.GetStringAsync(BaseRoute, ct));
        remainingDocument.RootElement.GetArrayLength().Should().Be(1);
        remainingDocument.RootElement[0].GetProperty("id").GetGuid().Should().Be(firstId);

        // Die reguläre EF-/Identity-SQLite-Datenbank enthält nur Metadaten; weder die
        // Webhook-Secrets noch die PEM-Private-Keys liegen dort im Klartext.
        var regularDatabaseBytes = await ReadAllBytesSharedAsync(factory.DatabasePath, ct);
        BinaryTestHelpers.ContainsUtf8(regularDatabaseBytes, webhookSecret1).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(regularDatabaseBytes, webhookSecret2).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(regularDatabaseBytes, replacementSecret).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(regularDatabaseBytes, privateKey1).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(regularDatabaseBytes, privateKey2).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(regularDatabaseBytes, replacementKey).Should().BeFalse();

        await using var scope = factory.Services.CreateAsyncScope();
        var storage = scope.ServiceProvider.GetRequiredService<ProtectedSecretStorage>();
        var secretDatabaseBytes = await ReadAllBytesSharedAsync(storage.DatabasePath, ct);
        BinaryTestHelpers.ContainsUtf8(secretDatabaseBytes, webhookSecret1).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(secretDatabaseBytes, replacementSecret).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(secretDatabaseBytes, privateKey1).Should().BeFalse();
        BinaryTestHelpers.ContainsUtf8(secretDatabaseBytes, replacementKey).Should().BeFalse();
    }

    /// <summary>Metadaten in der regulären Datenbank und verschlüsselte Geheimnisse im
    /// separaten SecretStorage überstehen einen Server-Neustart; der vorherige Relay-Token
    /// autorisiert auch die neue Serverinstanz.</summary>
    [Fact]
    public async Task AdminApi_ConnectionsSurviveServerRestart()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"github-app-persistence-tests-{Guid.NewGuid():N}");
        var databasePath = Path.Combine(rootDirectory, "statusserver.db");
        var secretsDirectory = Path.Combine(rootDirectory, "secrets");
        var ct = TestContext.Current.CancellationToken;
        string plaintextToken;
        Guid connectionId;
        var privateKey = TestRsaKey.CreatePrivateKeyPem();
        const string webhookSecret = "restart-hook-secret";

        try
        {
            await using (var firstFactory = new StatusWebApplicationFactory
            {
                DatabasePathOverride = databasePath,
                SecretsDirectoryOverride = secretsDirectory,
            })
            {
                using var firstClient = firstFactory.CreateClient();
                var firstSeeder = new StatusServerDbSeeder(firstFactory);
                var relayToken = await firstSeeder.SeedRelayTokenAsync("restart-token");
                plaintextToken = relayToken.Plaintext;
                firstClient.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", plaintextToken);
                var response = await firstClient.PostAsJsonAsync(BaseRoute, new
                {
                    name = "Persistente App",
                    appId = 876543,
                    privateKey,
                    webhookSecret,
                }, ct);
                response.StatusCode.Should().Be(HttpStatusCode.Created);
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                connectionId = document.RootElement.GetProperty("id").GetGuid();
            }

            await using var secondFactory = new StatusWebApplicationFactory
            {
                DatabasePathOverride = databasePath,
                SecretsDirectoryOverride = secretsDirectory,
            };
            using var secondClient = secondFactory.CreateClient();
            secondClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", plaintextToken);

            var body = await secondClient.GetStringAsync($"{BaseRoute}/{connectionId}", ct);
            body.Should().NotContain(privateKey);
            body.Should().NotContain(webhookSecret);
            using var reloadedDocument = JsonDocument.Parse(body);
            reloadedDocument.RootElement.GetProperty("name").GetString().Should().Be("Persistente App");
            reloadedDocument.RootElement.GetProperty("appId").GetInt64().Should().Be(876543);
            reloadedDocument.RootElement.GetProperty("isComplete").GetBoolean().Should().BeTrue();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(rootDirectory))
                Directory.Delete(rootDirectory, recursive: true);
        }
    }

    private static async Task<byte[]> ReadAllBytesSharedAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, cancellationToken);
        return copy.ToArray();
    }

}
