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

/// <summary>Clientseitiger Koexistenz-Vertragstest (AK5, Zwei-Token-Modell der Schritt-3-
/// Anwenderentscheidung vom 2026-12-22): Die beiden Pull-/Push-Pfade verwenden streng getrennte
/// Credentials aus <see cref="RelayTokenCredentialResolution"/> — der smarte Pull (hier über den
/// Probe-Abruf der Aktivierungszertifizierung, der exakt die Verbindungsauflösung des produktiven
/// Pull-Dienstes nutzt) das dedizierte Smart-Token aus
/// <see cref="AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget"/>, der Push
/// und der klassische Pull das Haupttoken aus
/// <see cref="AppSettingService.RemoteStatusRelayTokenCredentialTarget"/>. Der Push-Pfad ist
/// nachweislich consumer-art-agnostisch: <see cref="IRemoteStatusRelayClient"/> kennt keinerlei
/// Consumer-Art-Konzept, und die bestehenden <c>RemoteStatusRelayServiceTests</c> belegen, dass
/// exakt das hinterlegte Haupttoken unverändert an <c>ConnectAsync</c> übergeben wird. Damit sind
/// beide Verarbeitungsmodi jederzeit verlustfrei wechselbar, ohne die serverseitige
/// Token-Registrierung umhängen zu müssen. Die serverseitige Koexistenz belegt ergänzend
/// <c>SmartTokenCoexistenceTests</c> im Server-Testprojekt.</summary>
public sealed class SmartTokenCoexistenceClientTests
{
    private const string MainToken = "haupttoken-fuer-push-und-classic";
    private const string SmartToken = "smart-token-fuer-orchestrierung";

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

    /// <summary>Kern des Zwei-Token-Modells: Bei hinterlegten beiden Tokens überträgt der smarte
    /// Pull das Smart-Token als Bearer-Token mit deklarierter Art SmartOrchestration — nicht das
    /// Haupttoken des Push-/Classic-Pfads. Die Art-Deklaration erfolgt ausschließlich als
    /// Pull-Parameter, niemals als Token-Eigenschaft.</summary>
    [Fact]
    public async Task SmartPullProbe_WithBothTokensStored_TransmitsSmartTokenWithSmartDeclaration()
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
            credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, MainToken);
            credentials.SetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget, SmartToken);

            var result = await probe.ProbeAsync(ct);

            result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.Success);
            harness.BearerToken.Should().Be(SmartToken,
                "der smarte Pull nutzt ausschließlich das dedizierte Smart-Token — niemals das Haupttoken des Push-/Classic-Pfads");
            harness.ConsumerKindQuery.Should().Be(nameof(ScmWorkOrderConsumerKind.SmartOrchestration),
                "die Art-Deklaration erfolgt ausschließlich als Pull-Parameter, nicht als Token-Eigenschaft");
        }
    }

    /// <summary>Die zentrale Auflösungslogik ist die einzige Stelle der Zuordnung: Das Haupttoken
    /// kommt aus dem Relay-Credential-Ziel, das Smart-Token aus dem Smart-Credential-Ziel —
    /// beide unabhängig voneinander hinterlegbar und entfernbar, ohne stillen Fallback.</summary>
    [Fact]
    public void CredentialResolution_ResolvesBothTokensIndependentlyWithoutFallback()
    {
        var credentials = new InMemoryCredentialStore();

        RelayTokenCredentialResolution.ResolveMainToken(credentials).Should().BeNull();
        RelayTokenCredentialResolution.ResolveSmartOrchestrationToken(credentials).Should().BeNull();

        credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, MainToken);
        RelayTokenCredentialResolution.ResolveMainToken(credentials).Should().Be(MainToken);
        RelayTokenCredentialResolution.ResolveSmartOrchestrationToken(credentials).Should().BeNull(
            "ein hinterlegtes Haupttoken wird niemals still als Smart-Token verwendet");

        credentials.SetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget, SmartToken);
        RelayTokenCredentialResolution.ResolveSmartOrchestrationToken(credentials).Should().Be(SmartToken);
        RelayTokenCredentialResolution.ResolveMainToken(credentials).Should().Be(MainToken,
            "das Haupttoken bleibt für Push und klassischen Pull unverändert verfügbar");

        credentials.DeleteCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget);
        RelayTokenCredentialResolution.ResolveSmartOrchestrationToken(credentials).Should().BeNull();
        RelayTokenCredentialResolution.ResolveMainToken(credentials).Should().Be(MainToken,
            "das Entfernen des Smart-Tokens berührt den Push-/Classic-Pfad nicht — verlustfreier Moduswechsel");
    }

    /// <summary>Regressionssicherung der Art-Agnostik des Push-Pfads: Die Push-Client-Abstraktion
    /// <see cref="IRemoteStatusRelayClient"/> deklariert keinerlei Consumer-Art — weder als
    /// Methodenparameter noch als Property. Damit ist clientseitig ausgeschlossen, dass der Push
    /// je nach Token-Registrierung unterschiedlich deklariert wird.</summary>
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
