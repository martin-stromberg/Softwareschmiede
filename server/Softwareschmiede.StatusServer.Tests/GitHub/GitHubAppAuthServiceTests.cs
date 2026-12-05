using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Tests für App-JWT-Erzeugung und Installations-Token-Bezug der GitHub-App-Authentifizierung.</summary>
public sealed class GitHubAppAuthServiceTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public HttpRequestMessage? LastRequest { get; private set; }

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(_responder(request));
        }
    }

    /// <summary>Das erzeugte JWT verwendet RS256, trägt die App-Id als Issuer sowie
    /// sinnvolle iat/exp-Werte und ist mit dem zugehörigen RSA-Schlüssel verifizierbar.</summary>
    [Fact]
    public void CreateAppJwt_ProducesVerifiableRs256GitHubJwt()
    {
        var privateKey = TestRsaKey.CreatePrivateKeyPem();
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var jwt = GitHubAppAuthService.CreateAppJwt(123456, privateKey, now);

        var parts = jwt.Split('.');
        parts.Should().HaveCount(3);
        using var headerDocument = JsonDocument.Parse(Base64UrlDecode(parts[0]));
        headerDocument.RootElement.GetProperty("alg").GetString().Should().Be("RS256");
        headerDocument.RootElement.GetProperty("typ").GetString().Should().Be("JWT");

        using var payloadDocument = JsonDocument.Parse(Base64UrlDecode(parts[1]));
        payloadDocument.RootElement.GetProperty("iss").GetString().Should().Be("123456");
        payloadDocument.RootElement.GetProperty("iat").GetInt64().Should().Be(now.AddSeconds(-60).ToUnixTimeSeconds());
        payloadDocument.RootElement.GetProperty("exp").GetInt64().Should().Be(now.AddMinutes(9).ToUnixTimeSeconds());

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKey);
        var signedData = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
        rsa.VerifyData(
            signedData,
            Base64UrlDecode(parts[2]),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1).Should().BeTrue();
    }

    /// <summary>Der Installations-Token-Bezug authentifiziert sich gegenüber dem
    /// abgesicherten Gegenstück mit dem App-JWT und liefert Token samt Ablaufzeitpunkt.</summary>
    [Fact]
    public async Task CreateInstallationAccessToken_UsesAppJwtAgainstGitHubApi()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var directory = CreateTempDirectory();
        try
        {
            var storage = new ProtectedSecretStorage(directory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            var connections = new GitHubAppConnectionService(db.Context, storage, new TestTimeProvider());
            var privateKey = TestRsaKey.CreatePrivateKeyPem();
            var connection = await connections.CreateAsync(
                new GitHubAppConnectionInput("App", 98765, privateKey, "hook-secret"), ct);

            var handler = new FakeHandler(request =>
            {
                request.Method.Should().Be(HttpMethod.Post);
                request.RequestUri!.AbsoluteUri.Should().Be("https://api.github.com/app/installations/4711/access_tokens");
                request.Headers.Authorization.Should().NotBeNull();
                request.Headers.Authorization!.Scheme.Should().Be("Bearer");
                request.Headers.Authorization.Parameter.Should().NotBeNullOrEmpty();
                ValidateGitHubAppJwt(request.Headers.Authorization.Parameter!, privateKey, expectedAppId: 98765);
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        """{"token":"installation-token","expires_at":"2026-01-02T04:04:05Z"}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            });
            var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") };
            var sut = new GitHubAppAuthService(httpClient, connections, new TestTimeProvider());

            var token = await sut.CreateInstallationAccessTokenAsync(connection.Id, 4711, ct);

            token.Token.Should().Be("installation-token");
            token.ExpiresAtUtc.Should().Be(new DateTimeOffset(2026, 1, 2, 4, 4, 5, TimeSpan.Zero));
            handler.LastRequest.Should().NotBeNull();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Eine GitHub-Fehlerantwort wird als Authentifizierungsfehler mit HTTP-Status gemeldet.</summary>
    [Fact]
    public async Task CreateInstallationAccessToken_GitHubFailure_ThrowsWithStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = new StatusServerTestDb();
        var directory = CreateTempDirectory();
        try
        {
            var connections = new GitHubAppConnectionService(
                db.Context,
                new ProtectedSecretStorage(directory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="),
                new TestTimeProvider());
            var connection = await connections.CreateAsync(
                new GitHubAppConnectionInput("App", 98765, TestRsaKey.CreatePrivateKeyPem(), "hook-secret"), ct);
            var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("""{"message":"Not Found"}""", Encoding.UTF8, "application/json"),
            });
            var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") };
            var sut = new GitHubAppAuthService(httpClient, connections, new TestTimeProvider());

            var act = () => sut.CreateInstallationAccessTokenAsync(connection.Id, 4711, ct);

            var exception = (await act.Should().ThrowAsync<GitHubAppAuthenticationException>()).Which;
            exception.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void ValidateGitHubAppJwt(string jwt, string privateKey, long expectedAppId)
    {
        var parts = jwt.Split('.');
        parts.Should().HaveCount(3);
        using var payloadDocument = JsonDocument.Parse(Base64UrlDecode(parts[1]));
        payloadDocument.RootElement.GetProperty("iss").GetString().Should().Be(expectedAppId.ToString());
        payloadDocument.RootElement.GetProperty("exp").GetInt64().Should().BeGreaterThan(
            payloadDocument.RootElement.GetProperty("iat").GetInt64());

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKey);
        rsa.VerifyData(
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
            Base64UrlDecode(parts[2]),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1).Should().BeTrue();
    }

    private static byte[] Base64UrlDecode(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - base64.Length % 4) % 4), '=');
        return Convert.FromBase64String(base64);
    }

    private static string CreateTempDirectory()
        => Path.Combine(Path.GetTempPath(), $"github-app-auth-tests-{Guid.NewGuid():N}");
}
