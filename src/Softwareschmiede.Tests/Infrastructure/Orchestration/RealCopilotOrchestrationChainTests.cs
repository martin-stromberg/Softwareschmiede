using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Ende-zu-Ende-Nachweis des Schritts 6 mit der realen, zertifizierten Copilot CLI:
/// Ein normalisiertes Test-Ereignis durchläuft Ereigniseingang → projektbezogenen durable
/// Speicher → Batch-Zustellung → Orchestrierungs-Session → Werkzeugaufruf am internen
/// MCP-Server → Wirkung in denselben Services wie manuelle Aktionen. Der Lauf verbraucht
/// Modellkapazität und ist deshalb explizit umgebungsgesteuert
/// (<c>SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1</c>); er gehört zur OS-interface-Lane.</summary>
public sealed class RealCopilotOrchestrationChainTests
{
    private sealed class ChainPluginManager : IPluginManager
    {
        public IReadOnlyList<IGitPlugin> GetSourceCodeManagementPlugins() => [];
        public IReadOnlyList<IAiPlugin> GetDevelopmentAutomationPlugins() => [];
        public IGitPlugin GetDefaultSourceCodeManagementPlugin() => throw new InvalidOperationException();
        public IAiPlugin GetDefaultDevelopmentAutomationPlugin() => throw new InvalidOperationException();
        public IReadOnlyList<IIdePlugin> GetIdePlugins() => [];
        public IIdePlugin GetDefaultIdePlugin() => throw new InvalidOperationException();
    }

    private sealed class ChainExecutionGateway : IOrchestrationExecutionGateway
    {
        public bool IsRunning(Guid workItemId) => false;
        public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => null;
        public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => null;
        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct) => Task.CompletedTask;
        public Task StopCliAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task CompleteAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct) => Task.FromResult(true);
    }

    /// <summary>Token-erfassende Dekoration des echten Loopback-MCP-Servers. Sie ermöglicht den
    /// nicht mutierenden Boundary-Probes die Wiederverwendung des bereits aktiven Sessionzugangs,
    /// ohne ein zweites projektweites Token zu erzeugen; Tokenwerte werden nicht protokolliert.</summary>
    private sealed class TokenCapturingMcpServer(IOrchestrationMcpServer inner) : IOrchestrationMcpServer
    {
        private readonly List<OrchestrationMcpSessionAccess> _accesses = [];
        private readonly object _sync = new();

        public string EndpointUrl => inner.EndpointUrl;

        public IReadOnlyList<OrchestrationMcpSessionAccess> Accesses
        {
            get { lock (_sync) return _accesses.ToArray(); }
        }

        public async Task<OrchestrationMcpSessionAccess> StartSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default, bool userPromptOnly = false)
        {
            var access = await inner.StartSessionAsync(projectId, sessionId, ct, userPromptOnly).ConfigureAwait(false);
            lock (_sync) _accesses.Add(access);
            return access;
        }

        public Task EndSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default)
            => inner.EndSessionAsync(projectId, sessionId, ct);
        public void OpenDeliveryBatch(string sessionId, Guid batchId) => inner.OpenDeliveryBatch(sessionId, batchId);
        public void CloseDeliveryBatch(string sessionId, Guid batchId) => inner.CloseDeliveryBatch(sessionId, batchId);
        public Guid? GetCurrentDeliveryBatch(string sessionId) => inner.GetCurrentDeliveryBatch(sessionId);
    }

    private static void AddCheck(List<OrchestrationCertificationCheck> checks, string id, bool passed, string detail)
        => checks.Add(new OrchestrationCertificationCheck(id, passed, detail));

    /// <summary>Die vollständige Kette mit realer Copilot CLI: durable Aufnahme, Batch-Zustellung
    /// als ein Prompt, Turn-Ende-Quittierung, mindestens ein Werkzeugaufruf am internen
    /// MCP-Server (durable Audit-Spur) und persistente SessionId am Projekt. Zusätzlich der
    /// negative Werkzeugnachweis in derselben realen Kette: Der reale Server exponiert der
    /// Session exakt die Vertragswerkzeuge und sonst nichts (tools/list), ein verbotenes/
    /// nicht existierendes Werkzeug wird auditiert abgelehnt, die Session-Konfiguration
    /// (Agent-Profil-Allowlist und MCP-Config) enthält exakt die Vertragsmenge, und kein
    /// erfolgreicher Werkzeugaufruf außerhalb des Vertrags ist in der Audit-Spur denkbar.
    /// Die nicht mutierenden/negativen Boundary-Probes verwenden den bereits aktiven Sessionzugang,
    /// damit kein zweites projektweites Token den produktiven Ersatzwiderruf gegen die laufende
    /// Agentensession auslöst.
    /// Alle Prüfpunkte werden als maschinell auswertbarer, tokenfreier Report nach
    /// <c>SWS_REAL_CHAIN_CERTIFICATION_REPORT</c> geschrieben (sofern gesetzt).</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task RealCopilotCli_EventChain_ReachesMcpToolEffect()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION"), "1", StringComparison.Ordinal),
            "Realer Copilot-Lauf ist wegen Modell-/CLI-Abhängigkeit explizit aktivierbar.");

        var databasePath = Path.Combine(Path.GetTempPath(), "sws-real-chain-" + Guid.NewGuid().ToString("N") + ".db");
        var sessionRoot = Path.Combine(Path.GetTempPath(), "sws-real-chain-sessions-" + Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection();
        services.AddDbContext<SoftwareschmiedeDbContext>(o => o.UseSqlite($"Data Source={databasePath}"));
        services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
        services.AddSingleton<IPluginManager, ChainPluginManager>();
        services.AddSingleton<IOrchestrationExecutionGateway, ChainExecutionGateway>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<WorkItemService>();
        services.AddScoped<TodoService>();
        services.AddScoped<AppSettingService>();
        services.AddScoped<ProjectOrchestrationService>();
        services.AddScoped<ProjectOrchestrationEventStore>();
        services.AddScoped<ProjectOrchestrationAuditService>();
        services.AddScoped<OrchestrationPromptService>();
        services.AddScoped<PluginActivationService>();
        services.AddScoped<OrchestrationMcpToolService>();
        var provider = services.BuildServiceProvider();
        var projectId = Guid.NewGuid();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.Database.Migrate();
            db.Projects.Add(new Project { Id = projectId, Name = "Real-Chain-Projekt", CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true, OrchestrationPrompt = "Testketten-Regelwerk: Lies zugestellte Ereignisdaten bei Bedarf über list_project_events, führe keine mutierende Aktion aus und beende jeden Turn mit einer kurzen Bestätigung." });
            db.SaveChanges();
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetSmartOrchestrationInternalEnabledAsync(true, TestContext.Current.CancellationToken);
            await settings.SetScmProcessingModeAsync(Softwareschmiede.Domain.Enums.ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        }

        var mcpServer = new OrchestrationMcpServer(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<OrchestrationMcpServer>.Instance);
        var capturingMcp = new TokenCapturingMcpServer(mcpServer);
        var backend = new CopilotOrchestrationAgentBackend(
            capturingMcp, NullLogger<CopilotOrchestrationAgentBackend>.Instance);
        var manager = new ProjectOrchestrationSessionManager(
            provider.GetRequiredService<IServiceScopeFactory>(),
            mcpServer,
            new FixedOrchestrationAgentBackendFactory(backend),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            sessionRoot,
            TimeSpan.FromMilliseconds(500));
        var startedUtc = DateTimeOffset.UtcNow;
        var checks = new List<OrchestrationCertificationCheck>();
        var contractTools = McpToolContract.Tools.Select(tool => tool.Name).ToArray();
        var contractToolNames = contractTools.ToHashSet(StringComparer.Ordinal);
        var observedCliVersion = await DetectCertifiedCliVersionAsync(checks);
        try
        {
            // Ereigniseingang → projektbezogener durable Speicher.
            const string eventKey = "real-chain-ev-1";
            using (var scope = provider.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                var input = new ProjectOrchestrationEventInput(
                    eventKey, "issues.opened", "issueOpened",
                    "{\"kind\":\"issueOpened\",\"title\":\"Testereignis der realen Kette\",\"note\":\"Lies den Projektstand über list_project_events; es ist keine mutierende Aktion erforderlich.\"}",
                    DateTimeOffset.UtcNow);
                var ingestion = await store.IngestAsync(projectId, input, TestContext.Current.CancellationToken);
                ingestion.IsDuplicate.Should().BeFalse();
            }

            AddCheck(checks, "event-ingested-durable", true,
                "Das normalisierte Testereignis wurde durable und nicht-dupliziert in den projektbezogenen Speicher aufgenommen.");

            await manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);

            // Batch-Zustellung → Session → Turn-Ende-Quittierung: Der Batch endet abgeschlossen.
            var deadline = DateTime.UtcNow.AddMinutes(8);
            var completed = false;
            while (DateTime.UtcNow < deadline && !completed)
            {
                using var scope = provider.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                var state = await store.GetProcessingStateAsync(projectId, TestContext.Current.CancellationToken);
                completed = state.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1;
                if (!completed)
                    await Task.Delay(2000, TestContext.Current.CancellationToken);
            }

            AddCheck(checks, "batch-delivered-and-completed", completed,
                completed
                    ? "Der Batch wurde der realen Copilot-Session als ein Prompt zugestellt, nach dem Turn-Ende quittiert und abgeschlossen."
                    : "Der Batch wurde innerhalb des Zeitbudgets nicht abgeschlossen — die reale Kette ist nicht durchgelaufen.");
            completed.Should().BeTrue("der Batch wurde zugestellt, quittiert und nach dem Turn-Ende abgeschlossen");

            // SessionId ist am Projekt persistiert.
            string? persistedSessionId;
            using (var scope = provider.CreateScope())
            {
                var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
                persistedSessionId = await projectService.GetSessionIdAsync(projectId, TestContext.Current.CancellationToken);
            }

            AddCheck(checks, "session-id-persisted", !string.IsNullOrWhiteSpace(persistedSessionId),
                "Die SessionId der Orchestrierungs-Session ist am Projekt persistiert.");
            persistedSessionId.Should().NotBeNullOrWhiteSpace("die SessionId wird am Projekt persistiert");

            // Werkzeugaufruf am internen MCP-Server: Die durable Audit-Spur weist mindestens
            // einen Vertragswerkzeug-Aufruf der Session nach — die Wirkung entsteht über
            // dieselben Services wie bei manuellen Aktionen.
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                var toolNames = await db.ProjectOrchestrationAuditEntries.AsNoTracking()
                    .Where(x => x.ProjectId == projectId)
                    .Select(x => x.ToolName)
                    .ToListAsync(TestContext.Current.CancellationToken);
                var contractCallSeen = toolNames.Any(name => name != null && contractToolNames.Contains(name));
                AddCheck(checks, "contract-tool-call-audited", contractCallSeen,
                    "Die durable Audit-Spur weist mindestens einen Vertragswerkzeug-Aufruf der realen Session nach.");
                toolNames.Should().Contain(name => name != null && contractToolNames.Contains(name),
                    "die Session hat mindestens ein Vertragswerkzeug des internen MCP-Servers aufgerufen");
            }

            // ---- Negativer Werkzeugnachweis in derselben realen Kette ----
            // Bewusst kein zweites Probe-Token am selben Projekt: Der produktive projektweite
            // Ersatzwiderruf würde sonst das Token der noch laufenden Agentensession invalidieren.
            // Die nicht mutierenden/negativen Boundary-Probes verwenden deshalb den bereits aktiven
            // Sessionzugang; sie bleiben selbst ungültig bzw. nicht mutierend.
            var activeSessionAccesses = capturingMcp.Accesses;
            activeSessionAccesses.Should().NotBeEmpty(
                "nach dem nachgewiesenen Sessionstart muss mindestens ein hostseitiger MCP-Zugang erfasst worden sein");
            var activeSessionAccess = activeSessionAccesses.Last();
            await VerifyRestrictedToolSurfaceAsync(activeSessionAccess, provider, projectId, sessionRoot, contractTools, contractToolNames, checks, TestContext.Current.CancellationToken);
        }
        finally
        {
            await WriteReportAsync(checks, startedUtc, observedCliVersion);
            await manager.DisposeAsync();
            mcpServer.Dispose();
            provider.Dispose();
        }

        var failed = checks.Where(check => !check.Passed).ToArray();
        failed.Should().BeEmpty("fehlgeschlagene Prüfpunkte der realen Kette: " + string.Join(" | ", failed.Select(check => check.Id + ": " + check.Detail)));
    }

    /// <summary>Negative Werkzeugprüfung gegen denselben realen Server und dasselbe Projekt der
    /// laufenden Orchestrierungs-Session: tools/list exponiert exakt die Vertragsmenge, ein
    /// verbotenes Werkzeug wird abgelehnt und die Ablehnung auditiert; die durable Audit-Spur
    /// enthält keinen erfolgreichen Aufruf außerhalb des Vertrags; die Session-Konfiguration
    /// (Agent-Profil-Allowlist, MCP-Config) enthält exakt die Vertragsmenge. Der Probe-Zugang
    /// nutzt absichtlich den bereits aktiven Sessionzugang — die serverseitige Werkzeugoberfläche
    /// ist tokenunabhängig dieselbe, und ein zweites projektweites Token würde den produktiven
    /// Ersatzwiderruf gegen die noch laufende Agentensession auslösen.</summary>
    private static async Task VerifyRestrictedToolSurfaceAsync(
        OrchestrationMcpSessionAccess probeAccess,
        ServiceProvider provider,
        Guid projectId,
        string sessionRoot,
        string[] contractTools,
        HashSet<string> contractToolNames,
        List<OrchestrationCertificationCheck> checks,
        CancellationToken ct)
    {
        const string forbiddenToolName = "shell_exec";
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("Authorization", "Bearer " + probeAccess.BearerToken);
            client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2026-07-28");

            // 1. tools/list der realen Session-Oberfläche: exakt die Vertragswerkzeuge, nicht mehr und nicht weniger.
            var listResponse = await client.PostAsJsonAsync(probeAccess.EndpointUrl, new
            {
                jsonrpc = "2.0",
                id = "probe-tools-list",
                method = "tools/list",
                @params = new { },
            }, ct);
            var listBody = await listResponse.Content.ReadAsStringAsync(ct);
            string[] exposedNames = [];
            var listParsed = false;
            try
            {
                using var document = JsonDocument.Parse(listBody);
                exposedNames = document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                    .Select(tool => tool.GetProperty("name").GetString() ?? string.Empty)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray();
                listParsed = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddCheck(checks, "tools-list-exact-contract-surface", false, "tools/list-Antwort nicht auswertbar: " + ex.GetType().Name);
            }

            if (listParsed)
            {
                var expectedNames = contractTools.OrderBy(name => name, StringComparer.Ordinal).ToArray();
                var exactSurface = exposedNames.SequenceEqual(expectedNames);
                AddCheck(checks, "tools-list-exact-contract-surface", exactSurface,
                    exactSurface
                        ? $"tools/list des realen Servers enthält exakt die {expectedNames.Length} Vertragswerkzeuge und sonst nichts."
                        : $"tools/list weicht vom Vertrag ab — exponiert: [{string.Join(", ", exposedNames)}], erwartet: [{string.Join(", ", expectedNames)}].");
            }

            // 2. Ein verbotenes/nicht existierendes Werkzeug wird abgelehnt.
            var forbiddenResponse = await client.PostAsJsonAsync(probeAccess.EndpointUrl, new
            {
                jsonrpc = "2.0",
                id = "probe-forbidden-call",
                method = "tools/call",
                @params = new { name = forbiddenToolName, arguments = new { requestId = "surface-probe-1" } },
            }, ct);
            var forbiddenBody = await forbiddenResponse.Content.ReadAsStringAsync(ct);
            var rejected = forbiddenBody.Contains("NOT_FOUND", StringComparison.Ordinal);
            var isError = false;
            try
            {
                using var document = JsonDocument.Parse(forbiddenBody);
                isError = document.RootElement.GetProperty("result").GetProperty("isError").GetBoolean();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                rejected = false;
                AddCheck(checks, "forbidden-tool-rejected", false, "Antwort des verbotenen Aufrufs nicht auswertbar: " + ex.GetType().Name);
            }

            if (!checks.Any(check => check.Id == "forbidden-tool-rejected"))
            {
                AddCheck(checks, "forbidden-tool-rejected", rejected && isError,
                    rejected && isError
                        ? $"Der Aufruf des nicht existierenden/verbotenen Werkzeugs '{forbiddenToolName}' wurde am realen Server mit NOT_FOUND als Fehler abgelehnt."
                        : $"Der verbotene Werkzeugaufruf '{forbiddenToolName}' wurde nicht wie erwartet abgelehnt (isError={isError}, NOT_FOUND={(rejected ? "ja" : "nein")}).");
            }
        }

        // 3. Die Ablehnung ist durable auditiert — die Audit-Spur erfasst auch den negativen Fall.
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var entries = await db.ProjectOrchestrationAuditEntries.AsNoTracking()
                .Where(x => x.ProjectId == projectId)
                .ToListAsync(ct);
            var rejectionAudited = entries.Any(x => x.ToolName == forbiddenToolName && x.Outcome == "Error" && x.ErrorCode == "NOT_FOUND");
            AddCheck(checks, "forbidden-tool-rejection-audited", rejectionAudited,
                rejectionAudited
                    ? "Die Ablehnung des verbotenen Werkzeugs ist durable auditiert (Outcome=Error, ErrorCode=NOT_FOUND)."
                    : "Kein Audit-Eintrag für die Ablehnung des verbotenen Werkzeugs gefunden.");

            // 4. Kein erfolgreicher Werkzeugaufruf außerhalb der Vertragsmenge — die Session
            // konnte keine Wirkung außerhalb der kontrollierten Schnittstelle erzielen.
            var outsideSuccesses = entries
                .Where(x => x.Outcome == "Success" && x.ToolName != null && !contractToolNames.Contains(x.ToolName))
                .Select(x => x.ToolName)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            AddCheck(checks, "no-successful-noncontract-tool-effect", outsideSuccesses.Length == 0,
                outsideSuccesses.Length == 0
                    ? "Die durable Audit-Spur des Projekts enthält keinen einzigen erfolgreichen Werkzeugaufruf außerhalb der Vertragsmenge."
                    : "Erfolgreiche Aufrufe außerhalb des Vertrags: " + string.Join(", ", outsideSuccesses));
        }

        // 5. Die Session-Konfiguration der realen Kette enthält exakt die Vertragsmenge:
        // Agent-Profil-Allowlist (CLI-sichtbare Werkzeuge) und MCP-Config-Filter.
        // Die produktive Sessionablage ist plugin-spezifisch isoliert: Beide verwalteten Dateien
        // liegen nicht flach im Projektcontainer, sondern im plugin-eigenen Teilbaum (gleicher
        // Layout-Vertrag wie im Produktivpfad über den gemeinsamen Layout-Helper).
        var pluginSessionRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(
            Path.Combine(sessionRoot, projectId.ToString("N")),
            "github-copilot-cli");
        var agentProfilePath = Path.Combine(pluginSessionRoot, "copilot-home", "agents", CopilotOrchestrationAgentBackend.AgentName + ".agent.md");
        if (!File.Exists(agentProfilePath))
        {
            AddCheck(checks, "agent-profile-allowlist-exact", false, "Das Agent-Profil der realen Session wurde nicht gefunden.");
        }
        else
        {
            var profileLines = await File.ReadAllLinesAsync(agentProfilePath, ct);
            // Nur der YAML-Frontmatter-Block zwischen den beiden ersten '---'-Begrenzern —
            // der Markdown-Body (Systemprompt) darf nicht in die Werkzeugauswertung einfließen.
            var frontmatter = profileLines
                .Skip(1)
                .TakeWhile(line => !string.Equals(line.TrimEnd(), "---", StringComparison.Ordinal))
                .ToArray();
            var profileTools = frontmatter
                .Where(line => line.StartsWith("  - ", StringComparison.Ordinal))
                .Select(line => line.Trim()[2..].Trim())
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            var expectedCliNames = contractTools
                .Select(name => CopilotOrchestrationLayoutFactory.CliToolName(CopilotOrchestrationAgentBackend.McpServerName, name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            var exactProfile = profileTools.SequenceEqual(expectedCliNames);
            AddCheck(checks, "agent-profile-allowlist-exact", exactProfile,
                exactProfile
                    ? $"Die Agent-Profil-Allowlist der realen Session enthält exakt die {expectedCliNames.Length} CLI-Vertragswerkzeuge und sonst nichts — eingebaute und fremde Werkzeuge sind der Session nicht verfügbar."
                    : $"Agent-Profil-Allowlist weicht ab — gefunden: [{string.Join(", ", profileTools)}], erwartet: [{string.Join(", ", expectedCliNames)}].");
        }

        var mcpConfigPath = Path.Combine(pluginSessionRoot, "mcp-config.json");
        if (!File.Exists(mcpConfigPath))
        {
            AddCheck(checks, "mcp-config-tools-exact", false, "Die MCP-Konfiguration der realen Session wurde nicht gefunden.");
        }
        else
        {
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(mcpConfigPath, ct));
            var configTools = document.RootElement
                .GetProperty("mcpServers")
                .GetProperty(CopilotOrchestrationAgentBackend.McpServerName)
                .GetProperty("tools")
                .EnumerateArray()
                .Select(element => element.GetString() ?? string.Empty)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            var expectedNames = contractTools.OrderBy(name => name, StringComparer.Ordinal).ToArray();
            var exactConfig = configTools.SequenceEqual(expectedNames);
            AddCheck(checks, "mcp-config-tools-exact", exactConfig,
                exactConfig
                    ? "Die MCP-Konfiguration der realen Session filtert exakt auf die Vertragswerkzeuge."
                    : $"MCP-Config-Tools weichen ab — gefunden: [{string.Join(", ", configTools)}], erwartet: [{string.Join(", ", expectedNames)}].");
        }
    }

    /// <summary>Ermittelt ehrlich die tatsächlich installierte Version der nativen copilot.exe
    /// über <c>--version</c> (kein Modellverbrauch) und prüft sie gegen die zertifizierte Version.</summary>
    private static async Task<string?> DetectCertifiedCliVersionAsync(List<OrchestrationCertificationCheck> checks)
    {
        try
        {
            var executable = new CopilotNativeExecutableResolver().Resolve(null).NativePath;
            using var process = new System.Diagnostics.Process();
            process.StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = executable,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            process.StartInfo.ArgumentList.Add("--version");
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            var exited = process.WaitForExit(15000);
            if (!exited)
            {
                try { process.Kill(entireProcessTree: true); } catch (Exception) { }
                AddCheck(checks, "cli-version-certified", false, "copilot --version lieferte binnen 15 s keine Antwort.");
                return null;
            }

            var output = await outputTask;
            await errorTask;
            var match = System.Text.RegularExpressions.Regex.Match(output, @"(\d+\.\d+\.\d+)");
            var version = match.Success ? match.Groups[1].Value : null;
            var certified = string.Equals(version, CopilotOrchestrationPlugin.CertifiedVersion, StringComparison.Ordinal);
            AddCheck(checks, "cli-version-certified", certified,
                certified
                    ? $"Die native copilot.exe meldet die zertifizierte Version {version}."
                    : $"Die native copilot.exe meldet Version '{version ?? output.Trim()}'; erwartet {CopilotOrchestrationPlugin.CertifiedVersion}.");
            return version;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AddCheck(checks, "cli-version-certified", false, "CLI-Versionsermittlung fehlgeschlagen: " + ex.GetType().Name + ": " + ex.Message);
            return null;
        }
    }

    private static async Task WriteReportAsync(List<OrchestrationCertificationCheck> checks, DateTimeOffset startedUtc, string? agentVersion)
    {
        var outputPath = Environment.GetEnvironmentVariable("SWS_REAL_CHAIN_CERTIFICATION_REPORT");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        // Der Report ist bewusst tokenfrei: Er enthält ausschließlich Prüfpunkt-Ids,
        // Ergebnisse und geheimnisfreie Details — niemals Bearer-Werte oder Session-Token.
        var report = new OrchestrationCertificationReport(
            "github-copilot-cli",
            "Copilot",
            agentVersion,
            startedUtc,
            DateTimeOffset.UtcNow,
            checks.ToArray());
        var reportJson = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        await File.WriteAllTextAsync(outputPath, reportJson, CancellationToken.None);
    }
}
