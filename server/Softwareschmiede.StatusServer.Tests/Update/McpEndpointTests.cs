using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;
using Softwareschmiede.StatusServer.Update;

namespace Softwareschmiede.StatusServer.Tests.Update;

/// <summary>T8 (AK6/AK7): HTTP-Protokolltests des MCP-Endpunkts <c>/mcp</c> — Absicherung
/// über das dedizierte Admin-Maschinentoken (Berechtigungstrennung: Consumer-Relay-Tokens
/// haben bewusst keinen Zugang) und echte JSON-RPC-Aufrufe (Streamable HTTP) bis zum
/// <c>trigger_update</c>-Tool mit hermetischem Update-Subsystem.</summary>
public sealed class McpEndpointTests
{
    /// <summary>Ohne Token und mit ungültigem Token wird <c>/mcp</c> mit 401 und
    /// <c>WWW-Authenticate: Bearer</c> abgelehnt, bevor irgendein MCP-Handling greift;
    /// Query-Tokens werden nicht akzeptiert.</summary>
    [Fact]
    public async Task McpEndpointRejectsMissingInvalidAndQueryTokens()
    {
        await using var factory = new McpLoggingWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");

        using var withoutToken = await client.PostAsync("/mcp", JsonRpcContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""), ct);
        withoutToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        withoutToken.Headers.WwwAuthenticate.ToString().Should().Contain("Bearer");

        using var withGarbage = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonRpcContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""),
        };
        withGarbage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "kein-gueltiges-token");
        using var garbageResponse = await client.SendAsync(withGarbage, ct);
        garbageResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Query-Token werden bewusst nicht akzeptiert (kein Token in URLs/Proxy-Logs).
        using var queryToken = await client.PostAsync(
            $"/mcp?access_token={factory.McpAdminToken}",
            JsonRpcContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""), ct);
        queryToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // N1: Jeder Fehlversuch hinterlässt einen Security-/Audit-Logeintrag. Der Eintrag
        // unterscheidet fehlende von ungültigen Tokens und enthält höchstens den nicht
        // reversiblen Fingerabdruck — niemals Token-Klartext.
        var rejectionLogs = factory.LogProvider.Entries
            .Where(e => e.Category == "Softwareschmiede.StatusServer.Security.McpAdminAccess"
                && e.Level == LogLevel.Warning
                && e.Message.Contains("MCP-Zugriff abgelehnt (401)", StringComparison.Ordinal))
            .ToList();
        rejectionLogs.Should().HaveCount(3, "jede der drei 401-Ablehnungen muss forensisch sichtbar sein");
        rejectionLogs.Count(e => e.Message.Contains("Grund fehlend", StringComparison.Ordinal)).Should().Be(2,
            "fehlender Authorization-Header und nicht akzeptiertes Query-Token sind fehlende Bearer-Tokens");
        var invalidLog = rejectionLogs.Should().ContainSingle(
            e => e.Message.Contains("Grund ungueltig", StringComparison.Ordinal),
            "das vorgelegte, aber falsche Bearer-Token muss als ungültig protokolliert werden").Subject;
        var invalidFingerprint = McpAdminAccessValidator.Fingerprint("kein-gueltiges-token");
        invalidLog.Message.Should().Contain(invalidFingerprint);
        invalidLog.Properties.Should().Contain(property =>
            property.Key == "TokenFingerprint" && property.Value as string == invalidFingerprint,
            "der strukturierte Logzustand muss ebenfalls nur den Fingerabdruck enthalten");
        invalidLog.Message.Should().Contain("Remote-IP");
        invalidLog.Message.Should().NotContain("kein-gueltiges-token",
            "der Token-Klartext darf niemals im Audit-Log erscheinen");
        rejectionLogs.Should().OnlyContain(e => !e.Message.Contains(factory.McpAdminToken!, StringComparison.Ordinal),
            "auch das gültige Admin-Token aus dem Query-String darf nicht ins Log gelangen");
        var structuredStringValues = rejectionLogs.SelectMany(e => e.Properties)
            .Select(property => property.Value as string)
            .Where(value => value is not null)
            .ToList();
        structuredStringValues.Should().OnlyContain(value =>
            !value!.Contains("kein-gueltiges-token", StringComparison.Ordinal)
            && !value.Contains(factory.McpAdminToken!, StringComparison.Ordinal),
            "auch strukturierte Logwerte dürfen kein Token-Material enthalten");
    }

    /// <summary>AK7/K1-Berechtigungstrennung: Ein gültiges Consumer-Relay-Token —
    /// klassisch wie smart — kann den Update-Trigger NICHT auslösen. Die Relay-Tokens
    /// berechtigen ausschließlich zum Abruf der Arbeitsaufträge, niemals zur
    /// Server-Update-Steuerung.</summary>
    [Fact]
    public async Task McpEndpointRejectsConsumerRelayTokens()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        foreach (var kind in new[] { ScmWorkOrderConsumerKind.Classic, ScmWorkOrderConsumerKind.SmartOrchestration })
        {
            var consumerToken = await CreateRelayTokenAsync(factory, kind, ct);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = JsonRpcContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", consumerToken);
            using var response = await client.SendAsync(request, ct);
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
                $"ein Consumer-Relay-Token der Art {kind} darf den Update-Trigger nicht auslösen können");
        }
    }

    /// <summary>Fail-closed: Ohne konfiguriertes Admin-Maschinentoken ist der Trigger
    /// vollständig deaktiviert — kein Token der Welt erhält Zugang.</summary>
    [Fact]
    public async Task McpEndpointIsFailClosedWithoutConfiguredAdminToken()
    {
        await using var factory = new StatusWebApplicationFactory { McpAdminToken = null };
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonRpcContent("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "test-admin-maschinentoken-0123456789abcdef");
        using var response = await client.SendAsync(request, ct);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Mit dem dedizierten Admin-Maschinentoken laufen echte MCP-Protokollaufrufe:
    /// <c>initialize</c> wird beantwortet, <c>tools/list</c> führt <c>trigger_update</c>,
    /// und <c>tools/call</c> liefert ein strukturiertes Ergebnis ohne Exception —
    /// bei fehlender Downtime-Bestätigung wird die Installation ausdrücklich abgelehnt.</summary>
    [Fact]
    public async Task McpEndpointServesTriggerUpdateToolOverRealProtocol()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.McpAdminToken);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");

        // initialize
        using var initializeResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test-client","version":"1.0"}}}"""), ct);
        initializeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var initializeJson = await ReadJsonRpcAsync(initializeResponse, ct);
        initializeJson.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString()
            .Should().NotBeNullOrEmpty();

        // Session-Header der Streamable-HTTP-Implementierung für Folgeaufrufe übernehmen.
        if (initializeResponse.Headers.TryGetValues("Mcp-Session-Id", out var sessionIds))
            client.DefaultRequestHeaders.Add("Mcp-Session-Id", sessionIds.First());

        // notifications/initialized
        using var initializedResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","method":"notifications/initialized"}"""), ct);
        initializedResponse.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Accepted);

        // tools/list
        using var toolsResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}"""), ct);
        toolsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var toolsJson = await ReadJsonRpcAsync(toolsResponse, ct);
        var toolNames = toolsJson.GetProperty("result").GetProperty("tools")
            .EnumerateArray()
            .Select(t => t.GetProperty("name").GetString())
            .ToList();
        toolNames.Should().Contain("trigger_update");

        // tools/call ohne Installation: Ergebnis ohne Exception (hermetisches Update-Subsystem).
        using var callResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"trigger_update","arguments":{"install":false}}}"""), ct);
        callResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var callJson = await ReadJsonRpcAsync(callResponse, ct);
        var result = callJson.GetProperty("result");
        if (result.TryGetProperty("isError", out var isError))
            isError.GetBoolean().Should().BeFalse();
        var text = result.GetProperty("content")[0].GetProperty("text").GetString();
        text.Should().Contain("check_outcome=");
        text.Should().Contain("install=not-requested");

        // tools/call mit install=true ohne Downtime-Bestätigung: ausdrückliche Ablehnung.
        using var installResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"trigger_update","arguments":{"install":true,"confirmDowntime":false}}}"""), ct);
        installResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var installJson = await ReadJsonRpcAsync(installResponse, ct);
        var installText = installJson.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        installText.Should().Contain("install=rejected");
    }

    /// <summary>W3: Das persistente Installations-Rate-Limit greift im Tool selbst:
    /// Sind bereits <see cref="UpdateTriggerRateLimiter.MaxInstallStartsPerHour"/>
    /// Installationen der laufenden Stunde verzeichnet, wird eine weitere Auslösung
    /// mit <c>rate_limit=exceeded</c> abgelehnt — noch bevor irgendein
    /// Installationsanlauf erfolgt.</summary>
    [Fact]
    public async Task McpTriggerUpdateEnforcesInstallRateLimit()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.McpAdminToken);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");

        // Drei Installationsauslösungen der laufenden Stunde vortäuschen.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            db.ServerSettings.Add(new ServerSetting
            {
                Key = UpdateTriggerRateLimiter.SettingsKey,
                Value = string.Join(',', Enumerable.Repeat(nowMs, UpdateTriggerRateLimiter.MaxInstallStartsPerHour)),
            });
            await db.SaveChangesAsync(ct);
        }

        using var initializeResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test-client","version":"1.0"}}}"""), ct);
        initializeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        if (initializeResponse.Headers.TryGetValues("Mcp-Session-Id", out var sessionIds))
            client.DefaultRequestHeaders.Add("Mcp-Session-Id", sessionIds.First());
        using var initializedResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","method":"notifications/initialized"}"""), ct);

        using var installResponse = await client.PostAsync("/mcp", JsonRpcContent(
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"trigger_update","arguments":{"install":true,"confirmDowntime":true}}}"""), ct);
        installResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var installJson = await ReadJsonRpcAsync(installResponse, ct);
        var installText = installJson.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        installText.Should().Contain("install=rejected");
        installText.Should().Contain("rate_limit=exceeded");
    }

    private sealed class McpLoggingWebApplicationFactory : StatusWebApplicationFactory
    {
        public RecordingLoggerProvider LogProvider { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureLogging(logging => logging.AddProvider(LogProvider));
        }
    }

    private static async Task<string> CreateRelayTokenAsync(
        StatusWebApplicationFactory factory,
        ScmWorkOrderConsumerKind consumerKind,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var tokens = new RelayTokenService(
            db,
            timeProvider,
            new ScmConsumerKindWatermarkService(db, timeProvider));
        var created = await tokens.CreateAsync("consumer-client", consumerKind, cancellationToken);
        return created.Plaintext;
    }

    private static StringContent JsonRpcContent(string json)
    {
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }

    /// <summary>Liest die JSON-RPC-Antwort — je nach Streamable-HTTP-Aushandlung als
    /// reines JSON oder als SSE-Frame (<c>data: …</c>-Zeile). Die Accept-Header werden
    /// bereits im Request gesetzt; beide Formen werden hier robust ausgewertet.</summary>
    private static async Task<JsonElement> ReadJsonRpcAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var raw = await response.Content.ReadAsStringAsync(cancellationToken);
        var payload = raw;
        if (raw.StartsWith("event:", StringComparison.Ordinal) || raw.Contains("\ndata:", StringComparison.Ordinal))
        {
            var dataLine = raw.Split('\n')
                .Select(l => l.TrimEnd('\r'))
                .FirstOrDefault(l => l.StartsWith("data:", StringComparison.Ordinal));
            dataLine.Should().NotBeNull($"die SSE-Antwort muss einen data-Frame enthalten: {raw}");
            payload = dataLine!["data:".Length..].Trim();
        }

        return JsonDocument.Parse(payload).RootElement.Clone();
    }
}
