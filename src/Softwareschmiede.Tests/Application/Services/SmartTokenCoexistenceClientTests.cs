using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Clientseitiger Koexistenz-Vertragstest (AK5, AP5-Teil 1): Ein einzelnes Relay-Token
/// aus dem gemeinsamen Credential-Ziel <see cref="AppSettingService.RemoteStatusRelayTokenCredentialTarget"/>
/// bedient clientseitig beide Kanäle — den smarten Pull (hier über den Probe-Abruf der
/// Aktivierungszertifizierung, der exakt die Verbindungsauflösung des produktiven Pull-Dienstes
/// nutzt) und den klassischen Snapshot-Push. Der Push-Pfad ist nachweislich consumer-art-agnostisch:
/// <see cref="IRemoteStatusRelayClient"/> kennt keinerlei Consumer-Art-Konzept, und die bestehenden
/// <c>RemoteStatusRelayServiceTests</c> belegen, dass exakt dasselbe hinterlegte Token unverändert
/// an <c>ConnectAsync</c> übergeben wird. Die serverseitige Koexistenz desselben Tokens belegt
/// ergänzend <c>SmartTokenCoexistenceTests</c> im Server-Testprojekt.</summary>
public sealed class SmartTokenCoexistenceClientTests
{
    private const string SharedToken = "ein-token-fuer-beide-kanaele";

    private sealed class CaptureHarness : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        public string? BearerToken { get; private set; }
        public string? ConsumerKindQuery { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            BearerToken = request.Headers.Authorization?.Parameter;
            ConsumerKindQuery = request.RequestUri?.Query.Split('&')
                .Select(x => x.Split('=', 2))
                .Where(x => x.Length == 2 && x[0] == "consumerKind")
                .Select(x => x[1]).FirstOrDefault();
            var payload = JsonSerializer.Serialize(
                new ScmWorkOrderPendingResponse(ScmWorkOrderPullProtocolVersion.Current, []), JsonOptions);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>Das gemeinsam hinterlegte Token wird für den smarten Pull als Bearer-Token mit
    /// deklarierter Art SmartOrchestration übertragen — es ist dieselbe Token-Konfiguration, die
    /// der Push-Pfad verwendet (kein separates Smart-Pull-Token, keine clientseitige Art-Weiche).</summary>
    [Fact]
    public async Task SharedRelayToken_SmartPullProbe_TransmitsSameTokenWithSmartDeclaration()
    {
        using var db = TestDbContextFactory.Create();
        {
            var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
            var credentials = new InMemoryCredentialStore();
            var harness = new CaptureHarness();
            var client = new ScmWorkOrderPullClient(new HttpClient(harness));
            var probe = new SmartOrchestrationPullProbe(settings, credentials, client, NullLogger<SmartOrchestrationPullProbe>.Instance);
            var ct = TestContext.Current.CancellationToken;

            await settings.SetRemoteStatusEnabledAsync(true, ct);
            await settings.SetRemoteStatusUrlAsync("https://status.example.org/status", ct);
            credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, SharedToken);

            var result = await probe.ProbeAsync(ct);

            result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.Success);
            harness.BearerToken.Should().Be(SharedToken,
                "der smarte Pull nutzt exakt dasselbe hinterlegte Relay-Token wie der Push-Pfad — clientseitig existiert nur eine Token-Konfiguration");
            harness.ConsumerKindQuery.Should().Be(nameof(ScmWorkOrderConsumerKind.SmartOrchestration),
                "die Art-Deklaration erfolgt ausschließlich als Pull-Parameter, nicht als Token-Eigenschaft");
        }
    }

    /// <summary>Regressionssicherung der Art-Agnostik des Push-Pfads: Die Push-Client-Abstraktion
    /// <see cref="IRemoteStatusRelayClient"/> deklariert keinerlei Consumer-Art — weder als
    /// Methodenparameter noch als Property. Damit ist clientseitig ausgeschlossen, dass der Push
    /// je nach Token-Registrierung unterschiedlich deklariert wird; die Koexistenzfrage liegt
    /// vollständig in der serverseitigen Token-Registrierung.</summary>
    [Fact]
    public void RelayClientInterface_IsConsumerKindAgnostic()
    {
        var members = typeof(IRemoteStatusRelayClient).GetMethods()
            .SelectMany(m => m.GetParameters().Select(p => p.Name ?? string.Empty))
            .Concat(typeof(IRemoteStatusRelayClient).GetProperties().Select(p => p.Name))
            .Concat(typeof(IRemoteStatusRelayClient).GetMethods().Select(m => m.Name));

        members.Should().NotContain(n => n.Contains("consumerKind", StringComparison.OrdinalIgnoreCase),
            "der Push-Pfad ist consumer-art-agnostisch — die #586-Falle war nie eine Push-Eigenschaft, sondern eine Frage der Token-Registrierung");
    }
}
