using System.Net;
using System.Net.Http;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Unit-Tests des Fachdienstes, der Remote-Status-Konfiguration und Relay-Token
/// für die GitHub-App-Admin-API auflöst.</summary>
public sealed class GitHubAppAdminServiceTests : IDisposable
{
    private readonly Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext _db;
    private readonly AppSettingService _settingService;
    private readonly InMemoryCredentialStore _credentialStore;

    /// <summary>Erstellt die Testumgebung mit InMemory-Datenbank und CredentialStore.</summary>
    public GitHubAppAdminServiceTests()
    {
        _db = TestDbContextFactory.Create();
        _settingService = new AppSettingService(_db, NullLogger<AppSettingService>.Instance);
        _credentialStore = new InMemoryCredentialStore();
    }

    /// <inheritdoc/>
    public void Dispose() => _db.Dispose();

    /// <summary>Ohne aktivierte und vollständige Remote-Übersicht wird verständlich geführt statt eine HTTP-Anfrage zu versuchen.</summary>
    [Fact]
    public async Task GetStatusAsync_WithoutRemoteConnection_ReturnsGuidanceWithoutHttpCall()
    {
        var handlerCalled = false;
        var sut = CreateService((_, _) =>
        {
            handlerCalled = true;
            throw new InvalidOperationException("Es darf keine HTTP-Anfrage entstehen.");
        });

        var result = await sut.GetStatusAsync(TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorKind.Should().Be(GitHubAppAdminErrorKind.MissingRemoteConnection);
        result.ErrorMessage.Should().Contain("Status-Webseite ist nicht aktiviert");
        handlerCalled.Should().BeFalse();
    }

    /// <summary>Der Dienst nutzt Server-URL inklusive Reverse-Proxy-Unterpfad und das gespeicherte Relay-Token.</summary>
    [Fact]
    public async Task GetStatusAsync_WithRemoteConnection_UsesConfiguredServerAndToken()
    {
        var ct = TestContext.Current.CancellationToken;
        await _settingService.SetRemoteStatusEnabledAsync(true, ct);
        await _settingService.SetRemoteStatusUrlAsync("wss://status.example.org/statusseite", ct);
        _credentialStore.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "relay-geheim");
        CapturedRequest? captured = null;
        var sut = CreateService(async (request, requestCt) =>
        {
            captured = await CapturedRequest.CreateAsync(request, requestCt);
            return JsonResponse(HttpStatusCode.OK, """
                {"totalCount":0,"completeCount":0,"incompleteCount":0,"isComplete":false,"connections":[]}
                """);
        });

        var result = await sut.GetStatusAsync(ct);

        result.Success.Should().BeTrue();
        captured.Should().NotBeNull();
        captured!.Url.Should().Be("https://status.example.org/statusseite/api/admin/github-apps/status");
        captured.Authorization.Should().Be("Bearer relay-geheim");
    }

    /// <summary>Bei genau einer vorhandenen Anbindung ersetzt der Speicherweg diese per PUT statt Duplikate anzulegen.</summary>
    [Fact]
    public async Task SaveConnectionAsync_WithSingleExistingConnection_UsesPut()
    {
        var ct = TestContext.Current.CancellationToken;
        await ConfigureRemoteConnectionAsync(ct);
        var requests = new List<CapturedRequest>();
        const string id = "11111111-1111-1111-1111-111111111111";
        var sut = CreateService(async (request, requestCt) =>
        {
            var captured = await CapturedRequest.CreateAsync(request, requestCt);
            requests.Add(captured);
            if (request.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, $$"""
                    [{"id":"{{id}}","name":"Alte App","appId":1,"createdUtc":"2026-01-01T00:00:00+00:00","updatedUtc":"2026-01-01T00:00:00+00:00","hasPrivateKey":true,"hasWebhookSecret":true,"isComplete":true}]
                    """);
            }

            return JsonResponse(HttpStatusCode.OK, $$"""
                {"id":"{{id}}","name":"Neue App","appId":42,"createdUtc":"2026-01-01T00:00:00+00:00","updatedUtc":"2026-01-01T00:00:00+00:00","hasPrivateKey":true,"hasWebhookSecret":true,"isComplete":true}
                """);
        });
        var input = new GitHubAppAdminConnectionInput("Neue App", 42, "pem", "hook");

        var result = await sut.SaveConnectionAsync(input, ct);

        result.Success.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.Connection.Id.Should().Be(new Guid(id));
        result.Value.WebhookUrl.Should().Be(new Uri($"https://status.example.org/status/api/github-apps/{id}/webhook"));
        requests.Should().HaveCount(2);
        requests[0].Method.Should().Be("GET");
        requests[1].Method.Should().Be("PUT");
        requests[1].Url.Should().Be($"https://status.example.org/status/api/admin/github-apps/{id}");
        requests[1].Body.Should().Contain("\"privateKey\":\"pem\"");
    }

    /// <summary>Ohne vorhandene Anbindung wird eine neue per POST angelegt.</summary>
    [Fact]
    public async Task SaveConnectionAsync_WithoutExistingConnection_UsesPost()
    {
        var ct = TestContext.Current.CancellationToken;
        await ConfigureRemoteConnectionAsync(ct);
        var methods = new List<string>();
        var sut = CreateService(async (request, requestCt) =>
        {
            methods.Add(request.Method.Method);
            if (request.Method == HttpMethod.Get)
                return JsonResponse(HttpStatusCode.OK, "[]");

            return JsonResponse(HttpStatusCode.Created, """
                {"id":"11111111-1111-1111-1111-111111111111","name":"Neue App","appId":42,"createdUtc":"2026-01-01T00:00:00+00:00","updatedUtc":"2026-01-01T00:00:00+00:00","hasPrivateKey":true,"hasWebhookSecret":true,"isComplete":true}
                """);
        });

        var result = await sut.SaveConnectionAsync(
            new GitHubAppAdminConnectionInput("Neue App", 42, "pem", "hook"), ct);

        result.Success.Should().BeTrue();
        methods.Should().Equal("GET", "POST");
    }

    /// <summary>Ein HTTP-400 der API wird als verständlich behandelbarer Validierungsfehler gemappt.</summary>
    [Fact]
    public async Task SaveConnectionAsync_ApiValidationFailure_MapsValidationError()
    {
        var ct = TestContext.Current.CancellationToken;
        await ConfigureRemoteConnectionAsync(ct);
        var sut = CreateService((request, _) => Task.FromResult(
            request.Method == HttpMethod.Get
                ? JsonResponse(HttpStatusCode.OK, "[]")
                : JsonResponse(HttpStatusCode.BadRequest, """{"detail":"Der Private Key ist kein gültiger PEM-Key."}""")));

        var result = await sut.SaveConnectionAsync(
            new GitHubAppAdminConnectionInput("Neue App", 42, "kaputt", "hook"), ct);

        result.Success.Should().BeFalse();
        result.ErrorKind.Should().Be(GitHubAppAdminErrorKind.Validation);
        result.ErrorMessage.Should().Contain("Private Key");
    }

    private async Task ConfigureRemoteConnectionAsync(CancellationToken ct)
    {
        await _settingService.SetRemoteStatusEnabledAsync(true, ct);
        await _settingService.SetRemoteStatusUrlAsync("https://status.example.org/status", ct);
        _credentialStore.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "relay-geheim");
    }

    private GitHubAppAdminService CreateService(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        => new(
            new GitHubAppAdminClient(new HttpClient(new DelegateHandler(handler))),
            _settingService,
            _credentialStore);

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string body)
        => new(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    private sealed record CapturedRequest(string Method, string Url, string? Body, string? Authorization)
    {
        public static async Task<CapturedRequest> CreateAsync(HttpRequestMessage request, CancellationToken ct)
            => new(
                request.Method.Method,
                request.RequestUri!.AbsoluteUri,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct),
                request.Headers.Authorization?.ToString());
    }
}
