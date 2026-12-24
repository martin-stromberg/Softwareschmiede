using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des Probe-Abrufs der Abholfähigkeit der smarten Orchestrierung:
/// alle vier Ausgänge inklusive Protokollversion-Mismatch und der seitenefektfreien
/// Deklaration der Consumer-Art.</summary>
public sealed class SmartOrchestrationPullProbeTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-probe-" + Guid.NewGuid().ToString("N") + ".db");

    /// <summary>Entfernt die SQLite-Testdatenbank.</summary>
    public void Dispose()
    {
        try { if (File.Exists(_databasePath)) File.Delete(_databasePath); }
        catch (IOException) { }
    }

    private sealed class ConfigurableHandler : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        public HttpStatusCode? StatusOverride { get; set; }
        public string? ErrorText { get; set; }
        public bool NetworkFailure { get; set; }
        public int? ProtocolVersion { get; set; }
        public int RequestCount { get; private set; }
        public string? ConsumerKindQuery { get; private set; }
        public string? LastBearerToken { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (NetworkFailure)
                throw new HttpRequestException("Verbindung fehlgeschlagen");
            RequestCount++;
            LastBearerToken = request.Headers.Authorization?.Parameter;
            ConsumerKindQuery = request.RequestUri?.Query.Split('&')
                .Select(x => x.Split('=', 2))
                .Where(x => x.Length == 2 && x[0] == "consumerKind")
                .Select(x => x[1]).FirstOrDefault();
            if (StatusOverride is { } status)
            {
                return Task.FromResult(new HttpResponseMessage(status)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { error = ErrorText ?? "fehler" }, JsonOptions), Encoding.UTF8, "application/json"),
                });
            }

            var version = ProtocolVersion ?? ScmWorkOrderPullProtocolVersion.Current;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new ScmWorkOrderPendingResponse(version, []), JsonOptions), Encoding.UTF8, "application/json"),
            });
        }
    }

    private async Task<(SmartOrchestrationPullProbe Probe, ConfigurableHandler Handler)> CreateProbeAsync(bool configureConnection = true, bool storeMainToken = false)
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_databasePath}");
        db.Database.Migrate();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var credentials = new InMemoryCredentialStore();
        if (configureConnection)
        {
            await settings.SetRemoteStatusEnabledAsync(true, TestContext.Current.CancellationToken);
            await settings.SetRemoteStatusUrlAsync("https://status.example.org/status", TestContext.Current.CancellationToken);
            credentials.SetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget, "smart-secret");
        }
        if (storeMainToken)
        {
            credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "haupttoken-abweichend");
        }

        var handler = new ConfigurableHandler();
        var probe = new SmartOrchestrationPullProbe(settings, credentials,
            new ScmWorkOrderPullClient(new HttpClient(handler)),
            NullLogger<SmartOrchestrationPullProbe>.Instance);
        return (probe, handler);
    }

    /// <summary>Erfolgreiche Probe: protokollkompatible Antwort, Consumer-Art SmartOrchestration
    /// wurde deklariert — der lesende Abruf reserviert nichts.</summary>
    [Fact]
    public async Task ProbeAsync_Success_DeclaresSmartConsumerKind()
    {
        var (probe, handler) = await CreateProbeAsync();

        var result = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.Success);
        result.Detail.Should().BeNull();
        handler.ConsumerKindQuery.Should().Be("SmartOrchestration");
        handler.RequestCount.Should().Be(1);
    }

    /// <summary>Der #586-Originalbefund: 400 mit Consumer-Art-Konflikttext ist eine permanente
    /// Ablehnung mit dem serverseitigen Fehlerdetail im Ergebnis.</summary>
    [Fact]
    public async Task ProbeAsync_ConsumerKindConflict_IsPermanentWithServerDetail()
    {
        var (probe, handler) = await CreateProbeAsync();
        handler.StatusOverride = HttpStatusCode.BadRequest;
        handler.ErrorText = "consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens.";

        var result = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.PermanentFailure);
        result.Detail.Should().Contain("consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens",
            "das konkrete serverseitige Fehlerdetail wird für die Ursachenangabe übernommen");
    }

    /// <summary>HTTP 401 (Token ungültig/widerrufen) ist eine permanente Ablehnung.</summary>
    [Fact]
    public async Task ProbeAsync_Unauthorized_IsPermanent()
    {
        var (probe, handler) = await CreateProbeAsync();
        handler.StatusOverride = HttpStatusCode.Unauthorized;

        var result = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.PermanentFailure);
    }

    /// <summary>HTTP 500 und Netzwerkfehler sind transient: keine dauerhafte Ablehnung,
    /// aber auch kein Nachweis.</summary>
    [Fact]
    public async Task ProbeAsync_ServerErrorAndNetworkFailure_AreTransient()
    {
        var (probe, handler) = await CreateProbeAsync();
        handler.StatusOverride = HttpStatusCode.InternalServerError;

        var serverError = await probe.ProbeAsync(TestContext.Current.CancellationToken);
        serverError.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.TransientFailure);

        handler.StatusOverride = null;
        handler.NetworkFailure = true;
        var network = await probe.ProbeAsync(TestContext.Current.CancellationToken);
        network.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.TransientFailure);
    }

    /// <summary>Ohne hinterlegte Verbindung/Token ist die Probe „nicht konfiguriert" —
    /// ein strukturell unmöglicher Abruf ohne jeden Netzaufruf.</summary>
    [Fact]
    public async Task ProbeAsync_WithoutConfiguration_IsNotConfiguredWithoutHttpCall()
    {
        var (probe, handler) = await CreateProbeAsync(configureConnection: false);

        var result = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.NotConfigured);
        result.Detail.Should().NotBeNullOrWhiteSpace();
        handler.RequestCount.Should().Be(0, "ohne Konfiguration wird gar kein Netzaufruf ausgelöst");
    }

    /// <summary>Eine abweichende Protokollversion des Servers ist ein permanenter Befund
    /// mit eigener, von der Token-Ursache unterscheidbarer Diagnose.</summary>
    [Fact]
    public async Task ProbeAsync_ProtocolVersionMismatch_IsPermanentWithDistinctDetail()
    {
        var (probe, handler) = await CreateProbeAsync();
        handler.ProtocolVersion = ScmWorkOrderPullProtocolVersion.Current + 1;

        var result = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.PermanentFailure);
        result.Detail.Should().Contain("Protokollversion");
    }

    /// <summary>Zwei-Token-Modell (Schritt-3-Entscheidung 2026-12-22): Ist die Verbindung
    /// vollständig konfiguriert und sogar das Haupttoken hinterlegt, aber kein Smart-Token,
    /// ist die Probe „nicht konfiguriert" — mit der konkreten fehlenden Hinterlegung und dem
    /// manuellen Provisionierungspfad, ohne jeden Netzaufruf. Ein stiller Fallback auf das
    /// Haupttoken würde die fail-closed-Token-Trennung unterlaufen.</summary>
    [Fact]
    public async Task ProbeAsync_MainTokenWithoutSmartToken_IsNotConfiguredWithProvisioningGuidance()
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_databasePath}");
        db.Database.Migrate();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var credentials = new InMemoryCredentialStore();
        var ct = TestContext.Current.CancellationToken;
        await settings.SetRemoteStatusEnabledAsync(true, ct);
        await settings.SetRemoteStatusUrlAsync("https://status.example.org/status", ct);
        credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "haupttoken-vorhanden");
        var handler = new ConfigurableHandler();
        var probe = new SmartOrchestrationPullProbe(settings, credentials,
            new ScmWorkOrderPullClient(new HttpClient(handler)),
            NullLogger<SmartOrchestrationPullProbe>.Instance);

        var result = await probe.ProbeAsync(ct);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.NotConfigured);
        result.Detail.Should().Contain("kein Token für die smarte Orchestrierung hinterlegt",
            "die fehlende Smart-Token-Hinterlegung wird ehrlich als solche benannt");
        result.Detail.Should().Contain("Administration des Status-Servers",
            "die Anleitung beschreibt den manuellen Provisionierungspfad");
        handler.RequestCount.Should().Be(0, "ohne Smart-Token wird gar kein Netzaufruf ausgelöst");
    }

    /// <summary>Auflösungstrennung: Die Probe sendet das Smart-Token als Bearer-Token, selbst
    /// wenn ein abweichendes Haupttoken hinterlegt ist — Push-/Classic-Pfad und Smart-Pfad
    /// verwenden streng getrennte Credentials.</summary>
    [Fact]
    public async Task ProbeAsync_BothTokensStored_UsesSmartTokenNotMainToken()
    {
        var (probe, handler) = await CreateProbeAsync(storeMainToken: true);

        var result = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.Success);
        handler.LastBearerToken.Should().Be("smart-secret",
            "der smarte Pull-Pfad verwendet ausschließlich das dedizierte Smart-Token");
    }

    /// <summary>W3 — HTTP 404 auf dem Pending-Endpunkt der Probe bedeutet: Die Schnittstelle
    /// existiert auf diesem Server nicht (falsche URL/alter Server) — eine permanente
    /// Konstellation mit URL-Anleitung, kein transientes „später erneut versuchen".</summary>
    [Fact]
    public async Task ProbeAsync_PendingEndpointNotFound_IsPermanentWithUrlGuidance()
    {
        var (probe, handler) = await CreateProbeAsync();
        handler.StatusOverride = HttpStatusCode.NotFound;

        var result = await probe.ProbeAsync(TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(SmartOrchestrationPullProbeOutcome.PermanentFailure,
            "die Pending-404 ist eine strukturell permanente Konstellation, keine vorübergehende Störung");
        result.Detail.Should().Contain("Server-URL", "die Anleitung benennt die wahrscheinliche Ursache");
    }
}
