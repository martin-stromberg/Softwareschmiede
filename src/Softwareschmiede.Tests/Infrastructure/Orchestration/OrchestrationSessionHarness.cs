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

/// <summary>Gemeinsames Test-Harness der Orchestrierungs-Sessions: InMemory-Persistenz, echter
/// Loopback-MCP-Server, gefälschtes Agenten-Backend und Manager mit verkürztem
/// Leerlauf-Intervall für schnelle, deterministische Tests.</summary>
internal sealed class OrchestrationSessionHarness : IAsyncDisposable
{
    private readonly string _root;
    private readonly string _databasePath;

    /// <summary>Pfad der SQLite-Harness-Datenbank; zusätzliche Test-Contexts (z. B. mit
    /// Interceptoren) können auf dieselbe Datei zeigen.</summary>
    public string DatabasePath => _databasePath;

    public ServiceProvider Provider { get; }
    public OrchestrationMcpServer McpServer { get; }
    public FakeOrchestrationAgentBackend Backend { get; }
    public FixedOrchestrationAgentBackendFactory BackendFactory { get; }
    public FakeOrchestrationAgentBackend.PersistedStore AgentStore { get; } = new();
    public ProjectOrchestrationSessionManager Manager { get; }
    public Guid ProjectId { get; }

    /// <summary>Der geschützte sessionbezogene COPILOT_HOME-Pfad dieses Projekts im Testharness.</summary>
    public string SessionRootPath => Path.Combine(_root, ProjectId.ToString("N"));

    public OrchestrationSessionHarness(
        TimeSpan? hostSwitchTerminationTimeout = null,
        TimeSpan? pluginSwitchTotalBudget = null,
        IOrchestrationAgentBackendFactory? backendFactoryOverride = null,
        TimeSpan? shutdownPerHostDisposeBudget = null,
        TimeSpan? shutdownTotalDisposeBudget = null,
        TimeSpan? sessionDisposeTimeout = null,
        TimeSpan? turnTimeout = null,
        TimeSpan? watchdogInterval = null,
        Func<string, Task>? hostCleanupFailureHook = null,
        TimeSpan? eventBatchCollectionWindow = null)
    {
        var services = new ServiceCollection();
        _databasePath = Path.Combine(Path.GetTempPath(), "sws-orch-host-" + Guid.NewGuid().ToString("N") + ".db");
        var databasePath = _databasePath;
        services.AddDbContext<SoftwareschmiedeDbContext>(o => o
            .UseSqlite($"Data Source={databasePath}")
            // Dieselbe produktive Lock-Haertung wie die Anwendung: Die Orchestrierungstests erzeugen
            // absichtlich echte nebenlaeufige Schreibkonkurrenz (Host-Schleifen, MCP-Server, Ingest),
            // die ohne Busy-Timeout/WAL endogen mit "database is locked" scheiterte.
            .AddInterceptors(new SqliteHardeningConnectionInterceptor()));
        services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
        services.AddSingleton<IPluginManager>(new FakePluginManager());
        services.AddSingleton<IOrchestrationExecutionGateway, FakeExecutionGateway>();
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
        Provider = services.BuildServiceProvider();
        using (var scope = Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            ProjectId = Guid.NewGuid();
            db.Database.Migrate();
            // Das Harness prüft das Orchestrierungsverhalten selbst; der projektbezogene
            // Schalter (sicherer Default: deaktiviert) wird daher als Fixture-Vorgabe aktiviert.
            // Tests der Schaltersemantik schalten explizit über SetSmartOrchestrationEnabledAsync um.
            db.Projects.Add(new Project { Id = ProjectId, Name = "Orchestrierungs-Projekt", CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true });
            // Das Harness prüft Orchestrierungsmechanik unter einem wirksamen DF-4-Regelwerk.
            // Tests der Regelwerkpflicht können diesen Fixture-Wert gezielt leeren; produktive
            // Neuinstallationen erhalten dagegen keinen automatischen Inhalt.
            db.OrchestrationPrompts.Add(new OrchestrationPrompt { Key = OrchestrationPrompt.GlobalKey, PromptText = "Harness-Regelwerk" });
            db.GitRepositories.Add(new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = ProjectId,
                PluginType = "test-scm",
                RepositoryUrl = "https://github.com/owner/repo",
                RepositoryName = "repo",
                CanonicalAddress = "test-scm|github.com/owner/repo",
            });
            db.SaveChanges();
        }

        McpServer = new OrchestrationMcpServer(
            Provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<OrchestrationMcpServer>.Instance);
        Backend = new FakeOrchestrationAgentBackend(AgentStore, McpServer);
        BackendFactory = new FixedOrchestrationAgentBackendFactory(Backend);
        _root = Path.Combine(Path.GetTempPath(), "orch-test-" + Guid.NewGuid().ToString("N"));
        Manager = new ProjectOrchestrationSessionManager(
            Provider.GetRequiredService<IServiceScopeFactory>(),
            McpServer,
            backendFactoryOverride ?? BackendFactory,
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            _root,
            TimeSpan.FromMilliseconds(120),
            hostSwitchTerminationTimeout,
            pluginSwitchTotalBudget,
            RuntimeStatus,
            shutdownPerHostDisposeBudget,
            shutdownTotalDisposeBudget,
            sessionDisposeTimeout,
            null,
            turnTimeout,
            watchdogInterval,
            hostCleanupFailureHook,
            // Das Harness bleibt standardmäßig bei der alten, unverzögerten Zustellung, damit die
            // große bestehende Orchestrierungssuite nicht je Batch real um das produktive
            // Sammelfenster verlängert wird. Die neuen Schritt-7-Tests injizieren ihr positives
            // Kurzfenster ausdrücklich.
            eventBatchCollectionWindow ?? TimeSpan.Zero);
    }

    /// <summary>Der dem Manager übergebene sichtbare Laufzeitstatus der smarten Orchestrierung;
    /// Tests können darin die Spiegelung des projektbezogenen Quarantänezustands prüfen.</summary>
    public SmartOrchestrationRuntimeStatus RuntimeStatus { get; } = new();

    /// <summary>Fügt ein weiteres Projekt mit Repository-Zuordnung hinzu (Mehrprojekt-Tests des
    /// Pluginwechsels) und liefert seine Projekt-ID.</summary>
    public async Task<Guid> AddProjectAsync(string name)
    {
        using var scope = Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var projectId = Guid.NewGuid();
        db.Projects.Add(new Project { Id = projectId, Name = name, CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true });
        db.GitRepositories.Add(new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            PluginType = "test-scm",
            RepositoryUrl = "https://github.com/owner/" + name,
            RepositoryName = name,
            CanonicalAddress = "test-scm|github.com/owner/" + name,
        });
        await db.SaveChangesAsync();
        return projectId;
    }

    /// <summary>Setzt die persistierte Orchestrierungs-Plugin-Auswahl direkt (Testaufbau bzw.
    /// Nachbildung des atomaren Auswahl-Commits der Modussteuerung).</summary>
    public async Task SetPluginSelectionAsync(string pluginId)
    {
        using var scope = Provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppSettingService>().SetScmOrchestrationPluginIdAsync(pluginId);
    }

    /// <summary>Liest die persistierte Orchestrierungs-Plugin-Auswahl.</summary>
    public async Task<string> GetPluginSelectionAsync()
    {
        using var scope = Provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppSettingService>().GetScmOrchestrationPluginIdAsync();
    }

    /// <summary>Aktiviert die interne smarte Orchestrierung.</summary>
    public async Task EnableSmartOrchestrationAsync()
    {
        using var scope = Provider.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        await settings.SetSmartOrchestrationInternalEnabledAsync(true);
        await settings.SetScmProcessingModeAsync(Softwareschmiede.Domain.Enums.ScmProcessingMode.SmartOrchestration);
    }

    /// <summary>Setzt den globalen Orchestrierungs-Prompt.</summary>
    public async Task SetGlobalPromptAsync(string prompt)
    {
        using var scope = Provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OrchestrationPromptService>().SetAsync(prompt);
    }

    /// <summary>Setzt den projektbezogenen Orchestrierungs-Prompt.</summary>
    public async Task SetProjectPromptAsync(string prompt)
    {
        using var scope = Provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>().SetOrchestrationPromptAsync(ProjectId, prompt);
    }

    /// <summary>Nimmt ein Ereignis direkt in den projektbezogenen Speicher auf.</summary>
    public async Task<long> IngestEventAsync(string eventKey, int payloadSizeBytes = 0, string kind = "issueOpened", Guid? projectId = null)
    {
        using var scope = Provider.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
        var payload = payloadSizeBytes > 0
            ? "{\"fill\":\"" + new string('x', payloadSizeBytes) + "\"}"
            : "{\"eventKey\":\"" + eventKey + "\"}";
        var result = await store.IngestAsync(projectId ?? ProjectId, new ProjectOrchestrationEventInput(
            eventKey, "issues.opened", kind, payload, DateTimeOffset.UtcNow));
        return result.Event.LocalSequence;
    }

    /// <summary>Nimmt einen Benutzer-Zwischenprompt direkt durable auf und weckt den Host.
    /// Die fachlichen Ablehnungsregeln des UI-seitigen Enqueue-Dienstes sind separat in
    /// <see cref="UserPromptEnqueueTests"/> testbelegt; hier steht die Laufzeitsequenzierung im Vordergrund.</summary>
    public async Task<Guid> IngestUserPromptAsync(string promptText, Guid? promptProjectId = null)
    {
        using var scope = Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var prompt = new ProjectOrchestrationUserPrompt
        {
            ProjectId = promptProjectId ?? ProjectId,
            PromptText = promptText,
            Status = ProjectOrchestrationUserPromptStatus.Pending,
            CreatedUtc = DateTimeOffset.UtcNow,
        };
        db.ProjectOrchestrationUserPrompts.Add(prompt);
        await db.SaveChangesAsync();
        await Manager.NotifyUserPromptEnqueuedAsync(promptProjectId ?? ProjectId, TestContext.Current.CancellationToken);
        return prompt.Id;
    }

    /// <summary>Setzt oder hebt die projektbezogene Pause.</summary>
    public async Task SetPausedAsync(bool paused)
    {
        using var scope = Provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>().SetPausedAsync(ProjectId, paused);
        Manager.NotifyExistingHost(ProjectId);
    }

    /// <summary>Setzt den projektbezogenen Schalter der smarten Orchestrierung. Der gezielte
    /// Wiederanstoß nach einer Aktivierung (<see cref="ProjectOrchestrationSessionManager.NotifyProjectReactivatedAsync"/>)
    /// erfolgt testseitig explizit am jeweils lebenden Manager — bei Neustart-Simulationen ist
    /// das nicht notwendigerweise der Harness-Manager.</summary>
    public async Task SetSmartOrchestrationEnabledAsync(bool enabled, Guid? projectId = null)
    {
        using var scope = Provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>().SetSmartOrchestrationEnabledAsync(projectId ?? ProjectId, enabled);
    }

    /// <summary>Liest den Verarbeitungsstand des Projekts.</summary>
    public async Task<IReadOnlyDictionary<ProjectOrchestrationEventStatus, int>> GetProcessingStateAsync()
    {
        using var scope = Provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>().GetProcessingStateAsync(ProjectId);
    }

    /// <summary>Liest die persistierte SessionId des Projekts.</summary>
    public async Task<string?> GetPersistedSessionIdAsync()
    {
        using var scope = Provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>().GetSessionIdAsync(ProjectId);
    }

    /// <summary>Setzt die persistierte SessionId des Projekts direkt.</summary>
    public async Task SetPersistedSessionIdAsync(string sessionId)
    {
        using var scope = Provider.CreateScope();
        var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
        // Der Host bindet session/load seit der Vertragskontext-Bindung an den Modus-/Regelwerk-
        // Fingerabdruck. Das Harness persistiert daher denselben Fingerabdruck, den der Host beim
        // nächsten Start selbst berechnen würde — nur so bildet der Test den ehrlichen
        // Wiederherstellungspfad „gleicher Vertragskontext" ab statt versehentlich den
        // Neuaufbauweg bei unbekanntem Kontext (Altbestand ohne Fingerabdruck) zu prüfen.
        var promptService = scope.ServiceProvider.GetRequiredService<OrchestrationPromptService>();
        var globalPrompt = await promptService.GetAsync(TestContext.Current.CancellationToken);
        var projectPrompt = await projectService.GetOrchestrationPromptAsync(ProjectId, TestContext.Current.CancellationToken);
        var enabled = await projectService.IsSmartOrchestrationEnabledAsync(ProjectId, TestContext.Current.CancellationToken);
        var hasRulebook = await projectService.HasEffectiveOrchestrationRulebookAsync(ProjectId, TestContext.Current.CancellationToken);
        var userPromptOnly = !enabled || !hasRulebook;
        var fingerprint = userPromptOnly
            ? "prompt-only"
            : "governed-sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(OrchestrationPromptComposer.BuildOrchestrationRulebook(globalPrompt, projectPrompt)))).ToLowerInvariant();
        await projectService.SetSessionIdAsync(ProjectId, sessionId, sessionFingerprint: fingerprint);
    }

    /// <summary>Wartet bis eine Bedingung eintritt; schlägt nach dem Timeout fehl.</summary>
    public static async Task WaitForAsync(Func<bool> condition, string description, int timeoutMilliseconds = 20000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Die Bedingung '{description}' trat nicht innerhalb von {timeoutMilliseconds} ms ein.");
            await Task.Delay(40);
        }
    }

    /// <summary>Wartet asynchron auf eine Bedingung mit asynchronem Prüfer.</summary>
    public static async Task WaitForAsync(Func<Task<bool>> condition, string description, int timeoutMilliseconds = 20000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Die Bedingung '{description}' trat nicht innerhalb von {timeoutMilliseconds} ms ein.");
            await Task.Delay(40);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Manager.DisposeAsync();
        McpServer.Dispose();
        Provider.Dispose();
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (Exception)
        {
        }

        try
        {
            if (File.Exists(_databasePath))
                File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FakePluginManager : IPluginManager
    {
        public IReadOnlyList<IGitPlugin> GetSourceCodeManagementPlugins() => [];
        public IReadOnlyList<IAiPlugin> GetDevelopmentAutomationPlugins() => [];
        public IGitPlugin GetDefaultSourceCodeManagementPlugin() => throw new InvalidOperationException();
        public IAiPlugin GetDefaultDevelopmentAutomationPlugin() => throw new InvalidOperationException();
        public IReadOnlyList<IIdePlugin> GetIdePlugins() => [];
        public IIdePlugin GetDefaultIdePlugin() => throw new InvalidOperationException();
    }

    private sealed class FakeExecutionGateway : IOrchestrationExecutionGateway
    {
        public bool IsRunning(Guid workItemId) => false;
        public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => null;
        public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => null;
        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct) => Task.CompletedTask;
        public Task StopCliAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task CompleteAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct) => Task.FromResult(true);
    }
}
