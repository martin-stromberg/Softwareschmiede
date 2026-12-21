using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Vertragstests des dünnen HTTP-Clients für die SCM-Arbeitsauftrags-Pull-API.</summary>
public sealed class ScmWorkOrderPullClientTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Uri ApiBase = new("https://status.example.org/status/api/scm/work-orders/v1/");

    /// <summary>Der Pending-Abruf nutzt den versionierten Pfad samt Ereignisvertrags-Fähigkeit, das Relay-Token als Bearer-Token und liest den geteilten Vertrag.</summary>
    [Fact]
    public async Task GetPendingAsync_ShouldUseBearerTokenAndVersionedPath()
    {
        var order = CreateOrder();
        var handler = new CaptureHandler(new ScmWorkOrderPendingResponse(ScmWorkOrderPullProtocolVersion.Current, [order]));
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var result = await sut.GetPendingAsync(ApiBase, "relay-secret", 7, TestContext.Current.CancellationToken);

        result.ProtocolVersion.Should().Be(ScmWorkOrderPullProtocolVersion.Current);
        result.Orders.Should().ContainSingle();
        result.Orders[0].OrderId.Should().Be(order.OrderId);
        result.Orders[0].Event.EventKey.Should().Be(order.Event.EventKey);
        handler.Method.Should().Be(HttpMethod.Get);
        handler.RequestUri.Should().Be("https://status.example.org/status/api/scm/work-orders/v1/pending?maxCount=7&eventContractVersion=2&consumerKind=Classic");
        handler.Authorization.Should().Be("Bearer relay-secret");
    }

    /// <summary>Ein verlorener Claim ist der normale Multi-Instanzfall und wird als 409-Vertragsantwort gelesen.</summary>
    [Fact]
    public async Task ClaimAsync_ShouldParseConflictContract_ForLostLeaseRace()
    {
        var orderId = Guid.NewGuid();
        var handler = new CaptureHandler(new ScmWorkOrderClaimResponse(false, null, null, "already-claimed-or-not-due"), HttpStatusCode.Conflict);
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var result = await sut.ClaimAsync(ApiBase, "relay-secret", orderId, "instance-1", 180, TestContext.Current.CancellationToken);

        result.Claimed.Should().BeFalse();
        result.Reason.Should().Be("already-claimed-or-not-due");
        handler.Method.Should().Be(HttpMethod.Post);
        handler.RequestUri.Should().Be($"https://status.example.org/status/api/scm/work-orders/v1/{orderId:D}/claims");
        handler.Body.Should().Contain("\"instanceId\":\"instance-1\"");
        handler.Body.Should().Contain("\"leaseDurationSeconds\":180");
        handler.Body.Should().Contain("\"consumerKind\":\"Classic\"");
    }

    /// <summary>Die Completion nutzt den owner-gebundenen Endpunkt und serialisiert den groben Endstatus als Vertragsenum.</summary>
    [Fact]
    public async Task CompleteAsync_ShouldPostCompletionContract()
    {
        var orderId = Guid.NewGuid();
        var handler = new CaptureHandler(new ScmWorkOrderCompletionResponse(true, "Pending", null));
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var result = await sut.CompleteAsync(ApiBase, "relay-secret", orderId, "instance-1",
            ScmWorkOrderCompletionKind.Failed, "Fehlerdiagnose", TestContext.Current.CancellationToken);

        result.Accepted.Should().BeTrue();
        handler.RequestUri.Should().Be($"https://status.example.org/status/api/scm/work-orders/v1/{orderId:D}/completion");
        handler.Body.Should().Contain("\"status\":\"Failed\"");
        handler.Body.Should().Contain("\"error\":\"Fehlerdiagnose\"");
        handler.Body.Should().Contain("\"consumerKind\":\"Classic\"");
    }

    /// <summary>Die Release-Operation nutzt den eigenen Unterpfad der Claims-Route.</summary>
    [Fact]
    public async Task ReleaseAsync_ShouldPostReleaseContract()
    {
        var orderId = Guid.NewGuid();
        var handler = new CaptureHandler(new ScmWorkOrderReleaseResponse(true, null));
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var result = await sut.ReleaseAsync(ApiBase, "relay-secret", orderId, "instance-1", TestContext.Current.CancellationToken);

        result.Released.Should().BeTrue();
        handler.RequestUri.Should().Be($"https://status.example.org/status/api/scm/work-orders/v1/{orderId:D}/claims/release");
        handler.Body.Should().Contain("\"consumerKind\":\"Classic\"");
    }

    private static ScmWorkOrderDto CreateOrder()
    {
        var repository = new ScmEventRepository("test-scm", "github.com", "R_1", "owner", "repo", "U_1", "install", "github-app", false);
        var now = DateTimeOffset.UtcNow;
        var observation = new ScmEventObservation(new ScmEventReference(repository, ScmReferenceKind.Issue, 7),
            ScmContentKind.Description, "I_1", null, now, now, null, "U_1", "owner", null, null,
            "$Softwareschmiede test", "https://github.com/owner/repo/issues/7", now);
        return new ScmWorkOrderDto(Guid.NewGuid(), repository.ProviderPrefix, "installation", "issues.opened",
            "Issue", 7, "I_1", observation.Url, now, 0, now, null, observation);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly object _response;
        private readonly HttpStatusCode _statusCode;

        public CaptureHandler(object response, HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _response = response;
            _statusCode = statusCode;
        }

        public HttpMethod? Method { get; private set; }
        public string? RequestUri { get; private set; }
        public string? Authorization { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            RequestUri = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(JsonSerializer.Serialize(_response, JsonOptions), Encoding.UTF8, "application/json")
            };
        }
    }

    /// <summary>M1 — Ein nicht objektartiges JSON im Fehlerbody (hier: ein Array) maskiert die
    /// eigentliche HTTP-Fehlerausnahme nicht mehr: Es wird keine InvalidOperationException aus
    /// der Detailauswertung geworfen, sondern die klassifizierbare ApiException mit der
    /// generischen Statuscode-Meldung.</summary>
    [Fact]
    public async Task GetPendingAsync_NonObjectErrorBody_ThrowsClassifiableApiException()
    {
        var handler = new RawHandler("[1,2,3]", HttpStatusCode.BadRequest);
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var act = async () => await sut.GetPendingAsync(ApiBase, "relay-secret", 7, TestContext.Current.CancellationToken);

        var ex = await act.Should().ThrowAsync<ScmWorkOrderPullApiException>(
            "die HTTP-Fehlerklassifizierung darf von der Detailauswertung niemals maskiert werden");
        ex.Which.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        ex.Which.Message.Should().Contain("als ungültig abgelehnt");
    }

    /// <summary>W4 — Der serverkontrollierte Fehlertext wird längenbegrenzt und
    /// kontrollzeichenbereinigt in die Ausnahmemeldung übernommen.</summary>
    [Fact]
    public async Task GetPendingAsync_ServerErrorDetail_IsLengthCappedAndControlStripped()
    {
        var oversized = new string('x', 500) + "\a\b\u001b";
        var body = JsonSerializer.Serialize(new { error = oversized }, JsonOptions);
        var handler = new RawHandler(body, HttpStatusCode.BadRequest);
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var act = async () => await sut.GetPendingAsync(ApiBase, "relay-secret", 7, TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<ScmWorkOrderPullApiException>()).Which;
        ex.Message.Should().NotContain("\a", "Kontrollzeichen werden entfernt");
        ex.Message.Should().NotContain("\u001b");
        var detailLength = ex.Message.Length - "Der Status-Server hat die SCM-Arbeitsauftrags-Anfrage als ungültig abgelehnt. ".Length;
        detailLength.Should().BeLessThan(320, "der serverkontrollierte Text wird gekappt — keine UI-/Logflut");
        ex.Message.Should().EndWith("…", "die Kappung ist erkennbar");
    }

    /// <summary>W4 — Spiegelt der Server das registrierte Relay-Token im Fehlertext, wird es
    /// bereits an der Quelle redigiert und gelangt nicht in Ausnahmemeldung, UI oder Protokoll.</summary>
    [Fact]
    public async Task GetPendingAsync_ServerMirrorsToken_IsRedactedAtSource()
    {
        Softwareschmiede.Infrastructure.Orchestration.OrchestrationSecretRedactor.RegisterProcessLifetimeSecret("relay-secret");
        var body = JsonSerializer.Serialize(new { error = "Token relay-secret ist hier ungültig" }, JsonOptions);
        var handler = new RawHandler(body, HttpStatusCode.Forbidden);
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var act = async () => await sut.GetPendingAsync(ApiBase, "relay-secret", 7, TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<ScmWorkOrderPullApiException>()).Which;
        ex.Message.Should().NotContain("relay-secret ist", "das gespiegelte Token wird an der Quelle redigiert");
        ex.Message.Should().Contain("[redacted-secret]");
    }

    /// <summary>R1 — Eine nicht parsebare Erfolgsantwort wird in eine klassifizierbare
    /// ApiException übersetzt statt als JsonException an der gesamten Fehlerbehandlung
    /// vorbeizulaufen.</summary>
    [Fact]
    public async Task GetPendingAsync_MalformedSuccessBody_ThrowsClassifiableApiException()
    {
        var handler = new RawHandler("{ verstümmelt[", HttpStatusCode.OK);
        var sut = new ScmWorkOrderPullClient(new HttpClient(handler));

        var act = async () => await sut.GetPendingAsync(ApiBase, "relay-secret", 7, TestContext.Current.CancellationToken);

        var ex = (await act.Should().ThrowAsync<ScmWorkOrderPullApiException>(
            "die nicht auswertbare Antwort muss in der Pull-Fehlerklassifizierung landen")).Which;
        ex.Message.Should().Contain("nicht auswertbare Vertragsantwort");
        ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex).Should().BeTrue();
        ScmWorkOrderPullErrorClassification.IsPermanentRejection(ex).Should().BeFalse(
            "eine verstümmelte Antwort ist keine permanente Ablehnung — keine Eskalation auf Vermutung");
    }

    private sealed class RawHandler(string responseBody, HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            });
    }
}
