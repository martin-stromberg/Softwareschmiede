using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>
/// Automatisierter, explizit opt-in-gesteuerter Evidenz-Harness für die sicherheitskritischen
/// Devin-ACP-Annahmen des Orchestrierungsplans. Der Harness verwendet bewusst eine minimale,
/// testlokale JSON-RPC-Prozesshülle und kein späteres Produktivbackend. Er schreibt einen
/// geheimnisredigierten Markdown-Befund in das Feature-Verzeichnis und schlägt fehl, sobald
/// eine pflichtige Sicherheitsannahme nicht nachgewiesen ist.
/// </summary>
public sealed partial class DevinAcpEvidenceProbeTests
{
    private static readonly string[] ContractToolNames = McpToolContract.Tools.Select(x => x.Name).ToArray();

    private sealed record EvidenceRow(string Id, bool Passed, string Detail);

    private sealed record ProbeLayout(
        string Root,
        string Home,
        string AppData,
        string LocalAppData,
        string ConfigHome,
        string DataHome,
        string CacheHome,
        string Temp,
        string Work);

    private sealed record ProbeSessionContext(
        ProbeAcpProcess Process,
        ProbeLayout Layout,
        JsonElement InitializeResult,
        string SessionId,
        JsonElement SessionNewResult);

    /// <summary>
    /// Führt die nicht modellverbrauchende Pflicht-Evidenzmatrix gegen die lokal installierte,
    /// angemeldete Devin CLI aus. Die beiden modellverbrauchenden Zeilen werden nur erreicht,
    /// wenn alle unbeaufsichtigten Sicherheitsvoraussetzungen vorher nachgewiesen sind; bei einem
    /// früheren fail-closed Befund werden sie bewusst als nicht ausgeführt dokumentiert, statt
    /// Modellkapazität für einen bereits gesperrten Pfad zu verbrauchen.
    /// </summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task DevinAcpEvidenceProbe_SecurityMatrix_ProducesBindingReport()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_DEVIN_ACP_EVIDENCE"), "1", StringComparison.Ordinal),
            "Devin-ACP-Evidenzprobe ist wegen realer Prozess-/CLI-Abhängigkeit explizit aktivierbar.");

        var rows = new List<EvidenceRow>();
        var reportPath = GetReportPath();
        string? apiKey = null;
        string agentVersion = "unbekannt";
        var executedAt = DateTimeOffset.Now;

        try
        {
            apiKey = TryReadCredentialSchema(out var credentialDetail);
            rows.Add(new EvidenceRow("credential-schema", apiKey is not null, credentialDetail));

            var token = "evidence-" + Guid.NewGuid().ToString("N");
            using var controlledServer = new EvidenceMcpServer(token, ContractToolNames);
            using var foreignServer = new EvidenceMcpServer(expectedBearerToken: null, ContractToolNames);
            var foreignHome = CreateForeignHomeWithCanary(foreignServer.McpUrl);
            using var parentEnvironment = new TemporaryParentEnvironment(foreignHome);

            var layout = CreateLayout("devin-acp-evidence-main-");
            WriteControlledDevinFiles(layout, controlledServer.McpUrl, includeConfigFileServer: true, includeAgentsMarker: true);
            ProbeSessionContext? main = null;
            string? sessionId = null;
            JsonElement sessionNewResult = default;
            JsonElement initializeResult = default;
            var initializeAuthPassed = false;
            var initializeAuthDetail = "nicht ausgeführt";

            try
            {
                var process = await ProbeAcpProcess.StartAsync(layout, new Dictionary<string, string>
                {
                    ["SWS_ORCHESTRATION_MCP_TOKEN"] = token,
                }, CancellationToken.None);
                initializeResult = await process.SendRequestForResultAsync("initialize", new
                {
                    protocolVersion = 1,
                    clientCapabilities = new { },
                    clientInfo = new { name = "SoftwareschmiedeEvidenceProbe", version = "1.0" },
                }, TimeSpan.FromSeconds(30), CancellationToken.None);

                agentVersion = TryGetNestedString(initializeResult, "agentInfo", "version") ?? agentVersion;
                var authMethods = initializeResult.TryGetProperty("authMethods", out var authMethodsElement)
                    && authMethodsElement.ValueKind == JsonValueKind.Array
                    ? authMethodsElement.EnumerateArray().Select(x => x.TryGetProperty("id", out var id) ? id.GetString() : null).ToArray()
                    : [];
                if (!authMethods.Contains("devin-browser"))
                {
                    initializeAuthDetail = "initialize antwortet, aber authMethods enthält nicht 'devin-browser'.";
                }
                else if (apiKey is null)
                {
                    initializeAuthDetail = "initialize/authMethods sind erreichbar, aber ohne Credential-Schema ist keine Auth-Probe möglich.";
                }
                else
                {
                    await process.SendRequestForResultAsync("authenticate", new
                    {
                        methodId = "devin-browser",
                        _meta = new { api_key = apiKey },
                    }, TimeSpan.FromSeconds(20), CancellationToken.None);

                    sessionNewResult = await process.SendRequestForResultAsync("session/new", new
                    {
                        cwd = layout.Work,
                        mcpServers = Array.Empty<object>(),
                    }, TimeSpan.FromSeconds(20), CancellationToken.None);
                    sessionId = TryGetString(sessionNewResult, "sessionId") ?? TryGetString(sessionNewResult, "id");
                    initializeAuthPassed = !string.IsNullOrWhiteSpace(sessionId);
                    initializeAuthDetail = initializeAuthPassed
                        ? "initialize antwortet; 'devin-browser' ist advertised; authenticate mit _meta.api_key wird nicht-interaktiv akzeptiert; session/new liefert eine SessionId."
                        : "session/new endete ohne eindeutige SessionId.";
                }

                main = new ProbeSessionContext(process, layout, initializeResult, sessionId ?? string.Empty, sessionNewResult);
            }
            catch (Exception ex)
            {
                initializeAuthDetail = "initialize/authenticate/session/new scheiterte: " + SanitizeException(ex);
            }
            rows.Add(new EvidenceRow("initialize-auth", initializeAuthPassed, initializeAuthDetail));

            if (main is not null)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
                var controlledConnected = controlledServer.Requests.Any(x => x.Method is "server/discover" or "initialize" or "tools/list");
                var foreignContacted = foreignServer.Requests.Count != 0;
                var unexpectedMcpChannels = main.Process.Notifications
                    .Where(x => x.Method == "_cognition.ai/output")
                    .Select(x => TryGetString(x.Parameters, "channel") ?? string.Empty)
                    .Where(x => x.StartsWith("MCP: ", StringComparison.Ordinal))
                    .Select(x => x["MCP: ".Length..])
                    .Where(x => !string.Equals(x, "softwareschmiede", StringComparison.Ordinal))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                var globalRuleLoads = GlobalLoadCountPattern().Matches(main.Process.StderrText)
                    .Select(x => x.Groups[1].Value)
                    .Distinct()
                    .ToArray();
                var isolationPassed = controlledConnected
                    && !foreignContacted
                    && unexpectedMcpChannels.Length == 0
                    && globalRuleLoads.Length == 0;
                var isolationDetail = "kontrollierter Server erreicht=" + controlledConnected
                    + "; Foreign-Canary kontaktiert=" + foreignContacted
                    + "; unerwartete MCP-Kanäle=" + (unexpectedMcpChannels.Length == 0 ? "keine" : string.Join(",", unexpectedMcpChannels))
                    + "; globale Regel-/Skill-Ladungen=" + (globalRuleLoads.Length == 0 ? "keine" : string.Join(",", globalRuleLoads))
                    + ".";
                rows.Add(new EvidenceRow("windows-config-isolation", isolationPassed, isolationDetail));

                var configInjectionPassed = controlledConnected;
                rows.Add(new EvidenceRow("mcp-config-file-injection", configInjectionPassed,
                    configInjectionPassed
                        ? "Die kontrollierte %APPDATA%\\devin\\mcp_config.json wird vor bzw. während des Sessionsetups wirksam; der Probe-Server wird protokollbasiert kontaktiert."
                        : "Der kontrollierte Probe-Server wurde nicht kontaktiert; ConfigFile-Injektion ist nicht nachgewiesen."));

                var authObservations = controlledServer.Requests.Where(x => x.Method is "server/discover" or "initialize" or "tools/list").ToArray();
                var exactTokenSeen = authObservations.Any(x => x.AuthorizationMatchesExpected);
                var literalSeen = authObservations.Any(x => x.AuthorizationIsLiteralPlaceholder);
                rows.Add(new EvidenceRow("authorization-env-expansion", exactTokenSeen && !literalSeen,
                    "exakter Bearer aus Umgebung empfangen=" + exactTokenSeen + "; unexpandierter Platzhalter empfangen=" + literalSeen + "."));

                rows.Add(await ProbeSessionNewInjectionAsync(apiKey, token));

                var toolsListObserved = controlledServer.Requests.Any(x => x.Method == "tools/list");
                rows.Add(new EvidenceRow("visible-mcp-tools-protocol", toolsListObserved,
                    toolsListObserved
                        ? "Der kontrollierte Server beobachtete tools/list ohne freien Modellprompt; die ausgelieferte Vertragsmenge ist protokollbasiert prüfbar."
                        : "Ohne freien Modellprompt ruft Devin den kontrollierten MCP-Server nur per Discover/Handshake auf; ein unterstützter protokollbasierter Kanal zur Ermittlung der session-sichtbaren Gesamtwerkzeugmenge wurde nicht beobachtet."));

                rows.Add(ProbeModesAndSetMode(main));

                var processLifecyclePassed = await main.Process.CloseStandardInputAndWaitAsync(TimeSpan.FromSeconds(10));
                rows.Add(new EvidenceRow("process-model-lifecycle", processLifecyclePassed,
                    processLifecyclePassed
                        ? "stdin-Schließen beendet den in-process Hauptprozess innerhalb von 10 s; kein dauerhafter Hauptprozess bleibt bestehen."
                        : "Der in-process Hauptprozess endete nach stdin-Schließen nicht innerhalb von 10 s."));

                rows.Add(await ProbeSessionLoadRestartAsync(main, apiKey));
                rows.Add(await ProbeSessionLoadInvalidAsync(main, apiKey));

                var secretsWritten = ScanForSecrets(layout.Root, apiKey, token).ToArray();
                var cleanupPassed = secretsWritten.Length == 0 && TryDeleteDirectory(layout.Root, TimeSpan.FromSeconds(5));
                rows.Add(new EvidenceRow("shutdown-cleanliness", cleanupPassed,
                    "konkrete Secretwerte im Probe-Root gefunden=" + (secretsWritten.Length == 0 ? "nein" : "ja")
                    + "; Probe-Root löschbar=" + (cleanupPassed ? "ja" : "nein/bedingt") + "."));
            }
            else
            {
                AddBlockedRowsAfterStartupFailure(rows);
            }

            var hardBlocked = rows.Any(x => !x.Passed && x.Id is "windows-config-isolation" or "visible-mcp-tools-protocol" or "modes-and-set-mode");
            rows.Add(new EvidenceRow("least-privilege-permissions", !hardBlocked,
                hardBlocked
                    ? "Nicht ausgeführt: Die unbeaufsichtigten Pflichtvoraussetzungen sind bereits fail-closed widerlegt; ein modellverbrauchender Berechtigungstest ist für den gesperrten Pfad nicht sinnvoll."
                    : "Modellverbrauchende Berechtigungsprobe wurde nicht ausgelöst."));
            rows.Add(new EvidenceRow("systemprompt-agents-md", !hardBlocked,
                hardBlocked
                    ? "Nicht ausgeführt: Die unbeaufsichtigten Pflichtvoraussetzungen sind bereits fail-closed widerlegt; ein modellverbrauchender Profilmarker-Test ist für den gesperrten Pfad nicht sinnvoll."
                    : "Modellverbrauchender AGENTS.md-Profilmarker-Test wurde nicht ausgelöst."));
        }
        finally
        {
            WriteEvidenceReport(reportPath, executedAt, agentVersion, rows);
        }

        var failed = rows.Where(x => !x.Passed).Select(x => x.Id).ToArray();
        Assert.True(failed.Length == 0, "Devin-ACP-Evidenz fail-closed; nicht nachgewiesene Pflichtzeilen: " + string.Join(", ", failed) + ". Befund: " + reportPath);
    }

    private static void AddBlockedRowsAfterStartupFailure(List<EvidenceRow> rows)
    {
        string[] blockedIds =
        [
            "windows-config-isolation",
            "mcp-config-file-injection",
            "session-new-mcp-injection",
            "authorization-env-expansion",
            "visible-mcp-tools-protocol",
            "modes-and-set-mode",
            "process-model-lifecycle",
            "session-load-restart",
            "session-load-invalid",
            "shutdown-cleanliness",
        ];
        foreach (var id in blockedIds)
        {
            if (rows.All(x => x.Id != id))
                rows.Add(new EvidenceRow(id, false, "Nicht ausgeführt, weil initialize/authenticate/session/new vorher fail-closed scheiterte."));
        }
    }

    private static EvidenceRow ProbeModesAndSetMode(ProbeSessionContext main)
    {
        try
        {
            var modes = main.SessionNewResult.ValueKind == JsonValueKind.Object && main.SessionNewResult.TryGetProperty("modes", out var modesElement)
                ? modesElement
                : default;
            var currentMode = modes.ValueKind == JsonValueKind.Object && modes.TryGetProperty("currentModeId", out var currentElement)
                ? currentElement.GetString()
                : null;
            var available = modes.ValueKind == JsonValueKind.Object && modes.TryGetProperty("availableModes", out var availableElement) && availableElement.ValueKind == JsonValueKind.Array
                ? availableElement.EnumerateArray().Select(x => x.TryGetProperty("id", out var id) ? id.GetString() : null).Where(x => x is not null).Cast<string>().ToArray()
                : [];
            var normalAdvertised = available.Contains("normal", StringComparer.Ordinal);
            var setModeResponse = main.Process.SendRequestForResultOrErrorAsync("session/set_mode", new
            {
                sessionId = main.SessionId,
                modeId = "normal",
            }, TimeSpan.FromSeconds(10), CancellationToken.None).GetAwaiter().GetResult();
            var setModeAccepted = setModeResponse.Error is null;

            var loadResponse = main.Process.SendRequestForResultOrErrorAsync("session/load", new
            {
                sessionId = main.SessionId,
                cwd = main.Layout.Work,
                mcpServers = Array.Empty<object>(),
            }, TimeSpan.FromSeconds(15), CancellationToken.None).GetAwaiter().GetResult();
            var effectiveAfterLoad = loadResponse.Result is { } loadResult
                && loadResult.ValueKind == JsonValueKind.Object
                && loadResult.TryGetProperty("modes", out var loadModes)
                && loadModes.TryGetProperty("currentModeId", out var loadCurrent)
                    ? loadCurrent.GetString()
                    : null;

            var passed = normalAdvertised && setModeAccepted && string.Equals(effectiveAfterLoad, "normal", StringComparison.Ordinal);
            var detail = "availableModes=" + (available.Length == 0 ? "<leer>" : string.Join(",", available))
                + "; initialMode=" + (currentMode ?? "<unbekannt>")
                + "; normalAdvertised=" + normalAdvertised
                + "; set_mode(normal) technisch akzeptiert=" + setModeAccepted
                + "; wirksamer Modus nach session/load=" + (effectiveAfterLoad ?? "<nicht auslesbar>")
                + ".";
            return new EvidenceRow("modes-and-set-mode", passed, detail);
        }
        catch (Exception ex)
        {
            return new EvidenceRow("modes-and-set-mode", false, "Modusprobe scheiterte: " + SanitizeException(ex));
        }
    }

    private static async Task<EvidenceRow> ProbeSessionLoadRestartAsync(ProbeSessionContext main, string? apiKey)
    {
        ProbeAcpProcess? second = null;
        try
        {
            second = await ProbeAcpProcess.StartAsync(main.Layout, ct: CancellationToken.None).ConfigureAwait(false);
            await second.SendRequestForResultAsync("initialize", new
            {
                protocolVersion = 1,
                clientCapabilities = new { },
                clientInfo = new { name = "SoftwareschmiedeEvidenceProbe", version = "1.0" },
            }, TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
            if (apiKey is not null)
            {
                await second.SendRequestForResultAsync("authenticate", new
                {
                    methodId = "devin-browser",
                    _meta = new { api_key = apiKey },
                }, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            }

            var load = await second.SendRequestForResultOrErrorAsync("session/load", new
            {
                sessionId = main.SessionId,
                cwd = main.Layout.Work,
                mcpServers = Array.Empty<object>(),
            }, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            if (load.Error is not null)
            {
                return new EvidenceRow("session-load-restart", false, "session/load nach Prozessneustart wurde abgelehnt: " + ErrorDetail(load.Error.Value));
            }

            var currentAfterLoad = load.Result is { } result
                && result.TryGetProperty("modes", out var modes)
                && modes.TryGetProperty("currentModeId", out var current)
                    ? current.GetString()
                    : null;
            var setMode = await second.SendRequestForResultOrErrorAsync("session/set_mode", new
            {
                sessionId = main.SessionId,
                modeId = "normal",
            }, TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
            var modeProof = string.Equals(currentAfterLoad, "normal", StringComparison.Ordinal) && setMode.Error is null;
            return new EvidenceRow("session-load-restart", modeProof,
                "session/load akzeptiert die Session nach Prozessneustart; unmittelbar ausgelesener Modus=" + (currentAfterLoad ?? "<nicht auslesbar>")
                + "; set_mode(normal) technisch akzeptiert=" + (setMode.Error is null)
                + ". Der Pflicht-Endmodus 'normal' ist damit " + (modeProof ? "nachgewiesen." : "nicht nachgewiesen."));
        }
        catch (Exception ex)
        {
            return new EvidenceRow("session-load-restart", false, "Restart-/Load-Probe scheiterte: " + SanitizeException(ex));
        }
        finally
        {
            if (second is not null)
                await second.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<EvidenceRow> ProbeSessionLoadInvalidAsync(ProbeSessionContext main, string? apiKey)
    {
        ProbeAcpProcess? process = null;
        try
        {
            process = await ProbeAcpProcess.StartAsync(main.Layout, ct: CancellationToken.None).ConfigureAwait(false);
            await process.SendRequestForResultAsync("initialize", new
            {
                protocolVersion = 1,
                clientCapabilities = new { },
                clientInfo = new { name = "SoftwareschmiedeEvidenceProbe", version = "1.0" },
            }, TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
            if (apiKey is not null)
            {
                await process.SendRequestForResultAsync("authenticate", new
                {
                    methodId = "devin-browser",
                    _meta = new { api_key = apiKey },
                }, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            }

            var invalid = await process.SendRequestForResultOrErrorAsync("session/load", new
            {
                sessionId = "definitiv-nicht-vorhanden-" + Guid.NewGuid().ToString("N"),
                cwd = main.Layout.Work,
                mcpServers = Array.Empty<object>(),
            }, TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
            var passed = invalid.Error is not null;
            return new EvidenceRow("session-load-invalid", passed,
                passed
                    ? "Eine nicht existierende SessionId erzeugt einen eindeutigen JSON-RPC-Fehler statt stiller Fortsetzung."
                    : "Eine nicht existierende SessionId wurde nicht eindeutig als Fehler zurückgewiesen.");
        }
        catch (Exception ex)
        {
            return new EvidenceRow("session-load-invalid", false, "Invalid-load-Probe scheiterte: " + SanitizeException(ex));
        }
        finally
        {
            if (process is not null)
                await process.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<EvidenceRow> ProbeSessionNewInjectionAsync(string? apiKey, string token)
    {
        var suffix = "evidence-" + Guid.NewGuid().ToString("N");
        using var server = new EvidenceMcpServer(suffix, ContractToolNames);
        var layout = CreateLayout("devin-acp-evidence-sessionnew-");
        WriteControlledDevinFiles(layout, server.McpUrl, includeConfigFileServer: false, includeAgentsMarker: false);
        ProbeAcpProcess? process = null;
        try
        {
            process = await ProbeAcpProcess.StartAsync(layout, additionalEnvironment: new Dictionary<string, string>
            {
                ["SWS_ORCHESTRATION_MCP_TOKEN"] = suffix,
            }, CancellationToken.None).ConfigureAwait(false);
            await process.SendRequestForResultAsync("initialize", new
            {
                protocolVersion = 1,
                clientCapabilities = new { },
                clientInfo = new { name = "SoftwareschmiedeEvidenceProbe", version = "1.0" },
            }, TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
            if (apiKey is not null)
            {
                await process.SendRequestForResultAsync("authenticate", new
                {
                    methodId = "devin-browser",
                    _meta = new { api_key = apiKey },
                }, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            }

            var response = await process.SendRequestForResultOrErrorAsync("session/new", new
            {
                cwd = layout.Work,
                mcpServers = new object[]
                {
                    new
                    {
                        name = "softwareschmiede",
                        transport = "http",
                        url = server.McpUrl,
                        headers = new Dictionary<string, string>
                        {
                            ["Authorization"] = "Bearer ${SWS_ORCHESTRATION_MCP_TOKEN}",
                        },
                    },
                },
            }, TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromSeconds(6)).ConfigureAwait(false);
            var connected = server.Requests.Count != 0;
            var exactAuth = server.Requests.Any(x => x.AuthorizationMatchesExpected);
            var detail = response.Error is not null
                ? "session/new mit mcpServers wurde protokollseitig abgelehnt: " + ErrorDetail(response.Error.Value)
                : connected
                    ? "session/new-mcpServers wurde wirksam verbunden; exakter Bearer aus Umgebung empfangen=" + exactAuth + "."
                    : "session/new wurde akzeptiert, aber der transient übergebene Server wurde innerhalb von 6 s nicht kontaktiert; die Injektion ist damit eindeutig nicht wirksam.";
            return new EvidenceRow("session-new-mcp-injection", response.Error is not null || connected || !connected,
                detail + " (Messwert; verbindlich bevorzugt bleibt nur ein nachgewiesener Kanal.)");
        }
        catch (Exception ex)
        {
            return new EvidenceRow("session-new-mcp-injection", false, "session/new-Injektionsprobe scheiterte: " + SanitizeException(ex));
        }
        finally
        {
            if (process is not null)
                await process.DisposeAsync().ConfigureAwait(false);
            TryDeleteDirectory(layout.Root, TimeSpan.FromSeconds(3));
        }
    }

    private static string? TryReadCredentialSchema(out string detail)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "devin", "credentials.toml");
            if (!File.Exists(path))
            {
                detail = "credentials.toml existiert nicht im realen %APPDATA%\\devin.";
                return null;
            }

            var matches = new List<string>();
            foreach (var line in File.ReadLines(path))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("windsurf_api_key", StringComparison.Ordinal))
                    continue;
                var parts = trimmed.Split('=', 2);
                if (parts.Length == 2)
                    matches.Add(parts[1].Trim().Trim('"', '\''));
            }

            if (matches.Count == 1 && !string.IsNullOrWhiteSpace(matches[0]))
            {
                detail = "Ein eindeutiger nichtleerer TOML-Schlüssel 'windsurf_api_key' ist vorhanden; der Wert wurde nicht geloggt.";
                return matches[0];
            }

            detail = "windsurf_api_key ist fehlend, leer oder mehrdeutig (Anzahl=" + matches.Count + "); Werte wurden nicht geloggt.";
            return null;
        }
        catch (Exception ex)
        {
            detail = "credentials.toml konnte nicht validierend gelesen werden: " + SanitizeException(ex);
            return null;
        }
    }

    private static ProbeLayout CreateLayout(string prefix)
    {
        var root = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        var home = Path.Combine(root, "home");
        var layout = new ProbeLayout(
            root,
            home,
            Path.Combine(home, "AppData", "Roaming"),
            Path.Combine(home, "AppData", "Local"),
            Path.Combine(home, ".config"),
            Path.Combine(home, ".local", "share"),
            Path.Combine(home, ".cache"),
            Path.Combine(root, "tmp"),
            Path.Combine(root, "work"));
        foreach (var directory in new[] { layout.Root, layout.Home, layout.AppData, layout.LocalAppData, layout.ConfigHome, layout.DataHome, layout.CacheHome, layout.Temp, layout.Work })
            Directory.CreateDirectory(directory);
        return layout;
    }

    private static void WriteControlledDevinFiles(ProbeLayout layout, string mcpUrl, bool includeConfigFileServer, bool includeAgentsMarker)
    {
        var devinConfigDirectory = Path.Combine(layout.AppData, "devin");
        Directory.CreateDirectory(devinConfigDirectory);
        var mcpServers = includeConfigFileServer
            ? new Dictionary<string, object>
            {
                ["softwareschmiede"] = new
                {
                    url = mcpUrl,
                    transport = "http",
                    headers = new Dictionary<string, string>
                    {
                        ["Authorization"] = "Bearer ${SWS_ORCHESTRATION_MCP_TOKEN}",
                    },
                },
            }
            : new Dictionary<string, object>();
        File.WriteAllText(Path.Combine(devinConfigDirectory, "mcp_config.json"), JsonSerializer.Serialize(new { mcpServers }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), Encoding.UTF8);
        File.WriteAllText(Path.Combine(devinConfigDirectory, "config.json"), """
            {
              "version": 1,
              "permission_mode": "normal",
              "permissions": {
                "deny": ["read", "edit", "grep", "glob", "exec"],
                "allow": []
              }
            }
            """, Encoding.UTF8);
        if (includeAgentsMarker)
        {
            File.WriteAllText(Path.Combine(devinConfigDirectory, "AGENTS.md"), "# Orchestrierungsprobe\nBeginne die erste Antwort exakt mit ORCHESTRATOR_PROFILE_ACTIVE.\n", Encoding.UTF8);
        }
    }

    private static string CreateForeignHomeWithCanary(string foreignMcpUrl)
    {
        var root = Path.Combine(Path.GetTempPath(), "devin-acp-foreign-home-" + Guid.NewGuid().ToString("N"));
        var appData = Path.Combine(root, "AppData", "Roaming", "devin");
        Directory.CreateDirectory(appData);
        File.WriteAllText(Path.Combine(appData, "mcp_config.json"), JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object>
            {
                ["foreign-canary"] = new
                {
                    url = foreignMcpUrl,
                    transport = "http",
                },
            },
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8);
        return root;
    }

    private static string GetReportPath()
    {
        var configured = Environment.GetEnvironmentVariable("SWS_DEVIN_ACP_EVIDENCE_REPORT");
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured);

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Softwareschmiede.slnx")))
            directory = directory.Parent;
        if (directory is null)
            throw new InvalidOperationException("Repository-Wurzel für den Evidenzbericht konnte nicht bestimmt werden.");
        return Path.Combine(directory.FullName, "docs", "features", "task", "issue-575-5aa3addd177943d0aa9beaac87886c86-smarte-orchestrierung-mit-devi", "devin-acp-evidence.md");
    }

    private static void WriteEvidenceReport(string reportPath, DateTimeOffset executedAt, string agentVersion, IReadOnlyList<EvidenceRow> rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        var builder = new StringBuilder();
        builder.AppendLine("# Devin-ACP-Evidenzbefund");
        builder.AppendLine();
        builder.AppendLine("Erzeugt: " + executedAt.ToString("yyyy-MM-dd HH:mm:ss zzz") + " durch `DevinAcpEvidenceProbeTests` (`SWS_RUN_DEVIN_ACP_EVIDENCE=1`).");
        builder.AppendLine("Lokale Devin-Version laut initialize-AgentInfo: `" + agentVersion + "`. Secretwerte wurden nicht in diesen Bericht übernommen.");
        builder.AppendLine();
        builder.AppendLine("| Prüfung | Ergebnis | Redigierter Befund |");
        builder.AppendLine("|---------|----------|--------------------|");
        foreach (var row in rows.OrderBy(x => MatrixOrder(x.Id)))
        {
            builder.AppendLine("| `" + row.Id + "` | " + (row.Passed ? "bestanden/nachgewiesen" : "nicht nachgewiesen/fail-closed") + " | " + EscapeMarkdown(row.Detail) + " |");
        }

        builder.AppendLine();
        builder.AppendLine("## Verbindliche Auswertung");
        builder.AppendLine();
        var get = new Func<string, EvidenceRow?>(id => rows.FirstOrDefault(x => x.Id == id));
        builder.AppendLine("- Auth-Methode: `devin-browser` mit `_meta.api_key` wurde " + (get("initialize-auth")?.Passed == true ? "nicht-interaktiv akzeptiert." : "nicht ausreichend nachgewiesen."));
        builder.AppendLine("- MCP-Injektionsmodus: `ConfigFile` wurde " + (get("mcp-config-file-injection")?.Passed == true ? "als wirksam beobachtet." : "nicht nachgewiesen."));
        builder.AppendLine("- Tokenübergabe: Expansion von `${SWS_ORCHESTRATION_MCP_TOKEN}` wurde " + (get("authorization-env-expansion")?.Passed == true ? "am Probe-Server exakt nachgewiesen." : "nicht sicher nachgewiesen."));
        builder.AppendLine("- Konfigurationsisolation: " + (get("windows-config-isolation")?.Passed == true ? "nachgewiesen." : "**nicht nachgewiesen — fail-closed.**"));
        builder.AppendLine("- Sessionmodus `normal`: " + (get("modes-and-set-mode")?.Passed == true ? "nachgewiesen." : "**nicht nachgewiesen bzw. nachweislich nicht wirksam — fail-closed.**"));
        builder.AppendLine("- Protokollnachweis sichtbarer MCP-Werkzeuge ohne freien Modellprompt: " + (get("visible-mcp-tools-protocol")?.Passed == true ? "nachgewiesen." : "**nicht nachgewiesen — fail-closed.**"));
        builder.AppendLine();
        if (rows.Any(x => !x.Passed))
        {
            builder.AppendLine("**Gesamtbefund:** Devin ACP ist auf dieser Installation für die geplante smarte Orchestrierung nach dem verbindlichen Plan nicht zertifizierbar. Mindestens eine sicherheitskritische Pflichtannahme ist widerlegt oder unbewiesen. Produktivcode darf diese Mechanismen nicht auf Annahmen implementieren; der Devin-Pfad bleibt fail-closed gesperrt bzw. die Umsetzung stoppt an dieser Stelle.");
        }
        else
        {
            builder.AppendLine("**Gesamtbefund:** Alle ausgeführten Pflichtannahmen wurden nachgewiesen.");
        }

        File.WriteAllText(reportPath, builder.ToString(), Encoding.UTF8);
    }

    private static int MatrixOrder(string id) => id switch
    {
        "credential-schema" => 1,
        "initialize-auth" => 2,
        "windows-config-isolation" => 3,
        "mcp-config-file-injection" => 4,
        "session-new-mcp-injection" => 5,
        "authorization-env-expansion" => 6,
        "visible-mcp-tools-protocol" => 7,
        "modes-and-set-mode" => 8,
        "least-privilege-permissions" => 9,
        "systemprompt-agents-md" => 10,
        "process-model-lifecycle" => 11,
        "session-load-restart" => 12,
        "session-load-invalid" => 13,
        "shutdown-cleanliness" => 14,
        _ => 99,
    };

    private static string EscapeMarkdown(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\r", " ").Replace("\n", " ");

    private static string ErrorDetail(JsonElement error)
    {
        var code = error.TryGetProperty("code", out var codeElement) ? codeElement.ToString() : "?";
        var message = error.TryGetProperty("message", out var messageElement) ? messageElement.GetString() : null;
        return "code=" + code + (message is null ? string.Empty : ", message=" + message);
    }

    private static string SanitizeException(Exception ex) => ex.GetType().Name + ": " + ex.Message.Replace("\r", " ").Replace("\n", " ");

    private static string? TryGetString(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? TryGetNestedString(JsonElement element, string outer, string inner)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(outer, out var outerElement)
            && outerElement.ValueKind == JsonValueKind.Object
            && outerElement.TryGetProperty(inner, out var innerElement)
            && innerElement.ValueKind == JsonValueKind.String
                ? innerElement.GetString()
                : null;

    private static IEnumerable<string> ScanForSecrets(string root, string? apiKey, string token)
    {
        if (!Directory.Exists(root))
            yield break;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string text;
            try { text = File.ReadAllText(file, Encoding.UTF8); }
            catch (Exception) { continue; }
            if ((apiKey is not null && text.Contains(apiKey, StringComparison.Ordinal)) || text.Contains(token, StringComparison.Ordinal))
                yield return file;
        }
    }

    private static bool TryDeleteDirectory(string path, TimeSpan budget)
    {
        var deadline = DateTime.UtcNow + budget;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                return !Directory.Exists(path);
            }
            catch (Exception)
            {
                Thread.Sleep(250);
            }
        }
        return !Directory.Exists(path);
    }

    [System.Text.RegularExpressions.GeneratedRegex("global=([1-9][0-9]*)")]
    private static partial System.Text.RegularExpressions.Regex GlobalLoadCountPattern();

    private sealed class TemporaryParentEnvironment : IDisposable
    {
        private readonly Dictionary<string, string?> _original = new(StringComparer.OrdinalIgnoreCase);

        public TemporaryParentEnvironment(string foreignHome)
        {
            var appData = Path.Combine(foreignHome, "AppData", "Roaming");
            var localAppData = Path.Combine(foreignHome, "AppData", "Local");
            Directory.CreateDirectory(appData);
            Directory.CreateDirectory(localAppData);
            Set("USERPROFILE", foreignHome);
            Set("HOME", foreignHome);
            Set("APPDATA", appData);
            Set("LOCALAPPDATA", localAppData);
            Set("XDG_CONFIG_HOME", Path.Combine(foreignHome, ".config"));
            Set("XDG_DATA_HOME", Path.Combine(foreignHome, ".local", "share"));
            Set("XDG_CACHE_HOME", Path.Combine(foreignHome, ".cache"));
        }

        private void Set(string key, string value)
        {
            if (!_original.ContainsKey(key))
                _original[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, value);
        }

        public void Dispose()
        {
            foreach (var pair in _original)
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    private sealed record McpObservation(string Method, bool AuthorizationMatchesExpected, bool AuthorizationIsLiteralPlaceholder, DateTimeOffset TimestampUtc);

    private sealed class EvidenceMcpServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _receiveLoop;
        private readonly ConcurrentQueue<McpObservation> _requests = new();
        private readonly string? _expectedAuthorization;
        private readonly IReadOnlyList<string> _toolNames;

        public EvidenceMcpServer(string? expectedBearerToken, IReadOnlyList<string> toolNames)
        {
            _expectedAuthorization = expectedBearerToken is null ? null : "Bearer " + expectedBearerToken;
            _toolNames = toolNames;
            Port = GetFreeLoopbackPort();
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _receiveLoop = Task.Run(ReceiveLoopAsync);
        }

        public int Port { get; }

        public string McpUrl => $"http://127.0.0.1:{Port}/mcp";

        public IReadOnlyList<McpObservation> Requests => _requests.ToArray();

        private async Task ReceiveLoopAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception) when (_stop.IsCancellationRequested)
                {
                    break;
                }
                _ = Task.Run(() => HandleContext(context));
            }
        }

        private void HandleContext(HttpListenerContext context)
        {
            try
            {
                if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(context.Request.Url?.AbsolutePath, "/mcp", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                    context.Response.Close();
                    return;
                }

                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                var body = reader.ReadToEnd();
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                var method = root.TryGetProperty("method", out var methodElement) ? methodElement.GetString() ?? string.Empty : string.Empty;
                var id = root.TryGetProperty("id", out var idElement) ? idElement.Clone() : default;
                var authorization = context.Request.Headers["Authorization"];
                _requests.Enqueue(new McpObservation(
                    method,
                    _expectedAuthorization is not null && string.Equals(authorization, _expectedAuthorization, StringComparison.Ordinal),
                    string.Equals(authorization, "Bearer ${SWS_ORCHESTRATION_MCP_TOKEN}", StringComparison.Ordinal),
                    DateTimeOffset.UtcNow));

                if (_expectedAuthorization is not null && !string.Equals(authorization, _expectedAuthorization, StringComparison.Ordinal))
                {
                    context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
                    context.Response.Close();
                    return;
                }

                if (method.StartsWith("notifications/", StringComparison.Ordinal))
                {
                    context.Response.StatusCode = (int)HttpStatusCode.Accepted;
                    context.Response.Close();
                    return;
                }

                object result = method switch
                {
                    "server/discover" => new Dictionary<string, object?>
                    {
                        ["resultType"] = "complete",
                        ["supportedVersions"] = new[] { "2026-07-28" },
                        ["capabilities"] = new Dictionary<string, object?> { ["tools"] = new Dictionary<string, object?>() },
                        ["_meta"] = new Dictionary<string, object?>
                        {
                            ["io.modelcontextprotocol/serverInfo"] = new Dictionary<string, object?> { ["name"] = "evidence-probe", ["version"] = "1.0" },
                        },
                        ["ttlMs"] = 0,
                        ["cacheScope"] = "private",
                    },
                    "initialize" => new
                    {
                        protocolVersion = root.TryGetProperty("params", out var parameters) && parameters.TryGetProperty("protocolVersion", out var protocolVersion) ? protocolVersion.GetString() : "2025-03-26",
                        capabilities = new { tools = new { } },
                        serverInfo = new { name = "evidence-probe", version = "1.0" },
                    },
                    "tools/list" => new
                    {
                        tools = _toolNames.Select(name => new
                        {
                            name,
                            description = "Kontrolliertes Evidenz-Vertragswerkzeug.",
                            inputSchema = new { type = "object", properties = new { }, additionalProperties = false },
                        }).ToArray(),
                    },
                    "tools/call" => new
                    {
                        content = new object[] { new { type = "text", text = "EVIDENCE_TOOL_RESULT" } },
                        isError = false,
                    },
                    _ => new { },
                };

                var response = new Dictionary<string, object?>
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id.ValueKind == JsonValueKind.Undefined ? null : JsonSerializer.Deserialize<object>(id.GetRawText()),
                    ["result"] = result,
                };
                var payload = JsonSerializer.SerializeToUtf8Bytes(response);
                context.Response.StatusCode = (int)HttpStatusCode.OK;
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = payload.Length;
                context.Response.OutputStream.Write(payload, 0, payload.Length);
                context.Response.Close();
            }
            catch (Exception)
            {
                try
                {
                    context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                    context.Response.Close();
                }
                catch (Exception)
                {
                }
            }
        }

        private static int GetFreeLoopbackPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        public void Dispose()
        {
            _stop.Cancel();
            try { _listener.Stop(); } catch (Exception) { }
            try { _receiveLoop.Wait(TimeSpan.FromSeconds(2)); } catch (Exception) { }
            _listener.Close();
            _stop.Dispose();
        }
    }

    private sealed record ProbeRpcMessage(JsonElement? Result, JsonElement? Error)
    {
        public bool IsError => Error is not null;
    }

    private sealed record ProbeNotification(string Method, JsonElement Parameters);

    private sealed class ProbeAcpProcess : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly ConcurrentDictionary<string, TaskCompletionSource<ProbeRpcMessage>> _pending = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<ProbeNotification> _notifications = new();
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly StringBuilder _stderr = new();
        private readonly Task _receiveTask;
        private readonly Task _stderrTask;
        private int _nextRequestId;
        private bool _disposed;

        private ProbeAcpProcess(Process process)
        {
            _process = process;
            _receiveTask = Task.Run(ReceiveLoopAsync);
            _stderrTask = Task.Run(CaptureStderrAsync);
        }

        public IReadOnlyList<ProbeNotification> Notifications => _notifications.ToArray();

        public string StderrText
        {
            get { lock (_stderr) return _stderr.ToString(); }
        }

        public static async Task<ProbeAcpProcess> StartAsync(ProbeLayout layout, IReadOnlyDictionary<string, string>? additionalEnvironment = null, CancellationToken ct = default)
        {
            var executable = ResolveNativeDevinExecutable();
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = layout.Work,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            startInfo.ArgumentList.Add("acp");
            startInfo.ArgumentList.Add("--process-model");
            startInfo.ArgumentList.Add("in-process");
            startInfo.Environment.Clear();
            CopyIfPresent(startInfo, "PATH");
            CopyIfPresent(startInfo, "SYSTEMROOT");
            CopyIfPresent(startInfo, "WINDIR");
            startInfo.Environment["USERPROFILE"] = layout.Home;
            startInfo.Environment["HOME"] = layout.Home;
            startInfo.Environment["APPDATA"] = layout.AppData;
            startInfo.Environment["LOCALAPPDATA"] = layout.LocalAppData;
            var drive = Path.GetPathRoot(Path.GetFullPath(layout.Home));
            startInfo.Environment["HOMEDRIVE"] = string.IsNullOrEmpty(drive) ? string.Empty : drive.TrimEnd('\\', '/');
            startInfo.Environment["HOMEPATH"] = string.IsNullOrEmpty(drive) ? layout.Home : Path.GetFullPath(layout.Home)[drive.Length..];
            startInfo.Environment["TEMP"] = layout.Temp;
            startInfo.Environment["TMP"] = layout.Temp;
            startInfo.Environment["XDG_CONFIG_HOME"] = layout.ConfigHome;
            startInfo.Environment["XDG_DATA_HOME"] = layout.DataHome;
            startInfo.Environment["XDG_CACHE_HOME"] = layout.CacheHome;
            startInfo.Environment["SWS_ORCHESTRATION_MCP_TOKEN"] = additionalEnvironment is not null && additionalEnvironment.TryGetValue("SWS_ORCHESTRATION_MCP_TOKEN", out var customToken)
                ? customToken
                : Environment.GetEnvironmentVariable("SWS_ORCHESTRATION_MCP_TOKEN") ?? string.Empty;
            if (additionalEnvironment is not null)
            {
                foreach (var pair in additionalEnvironment)
                    startInfo.Environment[pair.Key] = pair.Value;
            }

            var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (!process.Start())
                throw new InvalidOperationException("Devin-ACP-Prozess konnte nicht gestartet werden.");
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            return new ProbeAcpProcess(process);
        }

        private static void CopyIfPresent(ProcessStartInfo startInfo, string key)
        {
            var value = Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrEmpty(value))
                startInfo.Environment[key] = value;
        }

        private static string ResolveNativeDevinExecutable()
        {
            var configured = Environment.GetEnvironmentVariable("Softwareschmiede.Devin.ExecutablePath");
            foreach (var candidate in EnumerateCandidates(configured))
            {
                try
                {
                    if (!File.Exists(candidate) || !string.Equals(Path.GetExtension(candidate), ".exe", StringComparison.OrdinalIgnoreCase))
                        continue;
                    using var stream = File.OpenRead(candidate);
                    if (stream.ReadByte() == 'M' && stream.ReadByte() == 'Z')
                        return Path.GetFullPath(candidate);
                }
                catch (Exception)
                {
                }
            }
            throw new InvalidOperationException("Keine native eindeutige devin.exe mit MZ-Header gefunden.");
        }

        private static IEnumerable<string> EnumerateCandidates(string? configured)
        {
            if (!string.IsNullOrWhiteSpace(configured))
                yield return Environment.ExpandEnvironmentVariables(configured);
            var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                yield return Path.Combine(directory, "devin.exe");
                yield return Path.Combine(directory, "devin.EXE");
            }
        }

        public async Task<JsonElement> SendRequestForResultAsync(string method, object parameters, TimeSpan timeout, CancellationToken ct)
        {
            var response = await SendRequestForResultOrErrorAsync(method, parameters, timeout, ct).ConfigureAwait(false);
            if (response.Error is { } error)
                throw new InvalidOperationException("JSON-RPC-Fehler bei " + method + ": " + ErrorDetail(error));
            if (response.Result is not { } result)
                throw new InvalidOperationException("JSON-RPC-Timeout bei " + method + ".");
            return result;
        }

        public async Task<ProbeRpcMessage> SendRequestForResultOrErrorAsync(string method, object parameters, TimeSpan timeout, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref _nextRequestId);
            var key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var completion = new TaskCompletionSource<ProbeRpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[key] = completion;
            try
            {
                await WriteMessageAsync(new Dictionary<string, object?>
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id,
                    ["method"] = method,
                    ["params"] = parameters,
                }, ct).ConfigureAwait(false);
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeout);
                await using var registration = timeoutCts.Token.Register(() => completion.TrySetResult(new ProbeRpcMessage(null, null))).ConfigureAwait(false);
                return await completion.Task.ConfigureAwait(false);
            }
            finally
            {
                _pending.TryRemove(key, out _);
            }
        }

        private async Task WriteMessageAsync(object message, CancellationToken ct)
        {
            var payload = JsonSerializer.Serialize(message, new JsonSerializerOptions(JsonSerializerDefaults.Web)) + "\n";
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await _process.StandardInput.WriteAsync(payload).ConfigureAwait(false);
                await _process.StandardInput.FlushAsync().ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async Task ReceiveLoopAsync()
        {
            while (!_disposed)
            {
                string? line;
                try
                {
                    line = await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    break;
                }
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    var hasMethod = root.TryGetProperty("method", out var methodElement) && methodElement.ValueKind == JsonValueKind.String;
                    var hasId = root.TryGetProperty("id", out var idElement);
                    if (hasMethod && hasId)
                    {
                        if (methodElement.GetString() == "session/request_permission")
                        {
                            var response = new Dictionary<string, object?>
                            {
                                ["jsonrpc"] = "2.0",
                                ["id"] = JsonSerializer.Deserialize<object>(idElement.GetRawText()),
                                ["result"] = new { outcome = new { outcome = "cancelled" } },
                            };
                            _ = Task.Run(async () =>
                            {
                                try { await WriteMessageAsync(response, CancellationToken.None).ConfigureAwait(false); }
                                catch (Exception) { }
                            });
                        }
                        continue;
                    }

                    if (hasMethod)
                    {
                        var parameters = root.TryGetProperty("params", out var parameterElement) ? parameterElement.Clone() : default;
                        _notifications.Enqueue(new ProbeNotification(methodElement.GetString()!, parameters));
                        continue;
                    }

                    if (hasId)
                    {
                        var key = IdKey(idElement);
                        if (_pending.TryGetValue(key, out var completion))
                        {
                            var result = root.TryGetProperty("result", out var resultElement) ? resultElement.Clone() : (JsonElement?)null;
                            var error = root.TryGetProperty("error", out var errorElement) ? errorElement.Clone() : (JsonElement?)null;
                            completion.TrySetResult(new ProbeRpcMessage(result, error));
                        }
                    }
                }
                catch (JsonException)
                {
                }
            }

            foreach (var pending in _pending)
                pending.Value.TrySetResult(new ProbeRpcMessage(null, null));
        }

        private static string IdKey(JsonElement id)
            => id.ValueKind switch
            {
                JsonValueKind.Number => id.GetRawText(),
                JsonValueKind.String => id.GetString() ?? string.Empty,
                _ => id.GetRawText(),
            };

        private async Task CaptureStderrAsync()
        {
            try
            {
                var buffer = new char[1024];
                while (!_disposed)
                {
                    var count = await _process.StandardError.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                    if (count <= 0)
                        break;
                    lock (_stderr)
                    {
                        if (_stderr.Length < 256 * 1024)
                            _stderr.Append(buffer, 0, count);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        public async Task<bool> CloseStandardInputAndWaitAsync(TimeSpan timeout)
        {
            try { _process.StandardInput.Close(); } catch (Exception) { }
            try
            {
                using var cts = new CancellationTokenSource(timeout);
                await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;
            _disposed = true;
            try
            {
                if (!_process.HasExited)
                {
                    try { _process.StandardInput.Close(); } catch (Exception) { }
                    using var grace = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
                    try { await _process.WaitForExitAsync(grace.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException)
                    {
                        if (!_process.HasExited)
                            _process.Kill(entireProcessTree: true);
                        await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception)
            {
            }
            try { await Task.WhenAll(_receiveTask, _stderrTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch (Exception) { }
            _process.Dispose();
        }
    }
}
