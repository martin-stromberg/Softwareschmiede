using System.Diagnostics;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Abstractions;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Terminal;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Integrationstests der ACP-Verzweigung im <see cref="AiExecutionService"/>.</summary>
public sealed class AiExecutionServiceAcpTests
{
    /// <summary>Ohne gespeicherten Wert bleibt der konservative Konsolen-Modus aktiv, obwohl das Plugin ACP kann.</summary>
    [Fact]
    public async Task StartTerminalSession_DefaultMode_UsesConsolePath()
    {
        using var harness = new Harness();
        harness.AcpFactory.StartCallCount.Should().Be(0);
        var plugin = new AcpCapableTestPlugin();

        var handle = await harness.Service.StartTerminalSessionAsync(Guid.NewGuid(), plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        handle.Session.Should().BeOfType<ScmCoordinatedTerminalSession>();
        harness.Service.GetTerminalSession(handle.WorkItemId).Should().NotBeNull();
        harness.Service.GetAcpSession(handle.WorkItemId).Should().BeNull();
        harness.AcpFactory.StartCallCount.Should().Be(0, "im Default darf die ACP-Verzweigung nicht aktiviert werden");
    }

    /// <summary>Der gespeicherte ACP-Modus startet den Testserver über stdio, registriert Session und Transkript
    /// und überträgt strukturierte Updates inklusive Permission-Beantwortung. Die manuelle Beantwortung ist ein
    /// beaufsichtigtes Szenario: Der Test registriert deshalb — wie die geöffnete Taskansicht in der Produktion —
    /// einen InteractionRequested-Subscriber, der bewusst nicht antwortet. Ohne Aufsicht würde der hostseitige
    /// Auto-Response (Issue #598) die Berechtigung sofort selbst beantworten und sie nie sichtbar pendeln;
    /// jener unbeaufsichtigte Pfad ist separat in
    /// <c>AcpSessionServiceTests.SendPrompt_UnattendedExitPlanModePermission_AutoGrantsAllowOnceAgainstRealServer</c>
    /// gegen denselben echten Testserver nachgewiesen.</summary>
    [OsInterfaceFact]
    public async Task StartTerminalSession_AcpMode_StartsAcpSessionAndRecordsTranscript()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin();
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = Guid.NewGuid();

        var handle = await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        handle.Session.Should().BeAssignableTo<IAcpSession>();
        harness.Service.GetAcpSession(workItemId).Should().NotBeNull();
        harness.Service.GetTerminalSession(workItemId).Should().BeNull();
        harness.AcpFactory.LastSpec.Should().NotBeNull();
        harness.AcpFactory.LastSpec!.FileName.Should().Be(AcpTestServerPath());

        var session = harness.Service.GetAcpSession(workItemId)!;
        session.InteractionRequested += HoldPermissionOpen;
        var promptTask = session.SendPromptAsync("ACP_INTEGRATION_PROMPT", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        await session.RespondToInteractionAsync(session.PendingInteraction!.RequestId, "allow_once", TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.UserMessage && e.Text == "ACP_INTEGRATION_PROMPT");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.Plan);
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.ToolCall && e.ToolCallId == "tool-1" && e.Status == "completed");
        harness.Service.GetAcpTranscript(workItemId).Should().NotBeNull("der Service muss den Protokollmitschnitt registrieren");
        harness.Service.GetAcpTranscript(workItemId)!.Entries.Should().Contain(e => e.MethodOrType == "session/prompt");
    }

    /// <summary>Die vergebene ACP-Session-ID wird an der Aufgabe persistiert, damit die Sitzung
    /// auch nach einem Neustart dieser Anwendung per session/load fortgesetzt werden kann.</summary>
    [OsInterfaceFact]
    public async Task StartTerminalSession_AcpMode_PersistsSessionIdOnWorkItem()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin();
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = await harness.SeedWorkItemAsync();

        await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => harness.ReadAcpSessionId(workItemId) == "acp-test-session-1");
    }

    /// <summary>Bei leerem In-Memory-Zwischenspeicher (Anwendungsneustart) wird die an der Aufgabe
    /// persistierte Session-ID als Fortsetzungs-ID an den Session-Start übergeben.</summary>
    [OsInterfaceFact]
    public async Task StartTerminalSession_AcpMode_UsesPersistedSessionIdForResume()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin();
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = await harness.SeedWorkItemAsync("persistierte-session");

        await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        harness.AcpFactory.LastPreviousSessionId.Should().Be("persistierte-session");
    }

    /// <summary>Ein gewählter ACP-Modus ohne SupportsAcp-Capability muss konservativ auf den Konsolenpfad zurückfallen.</summary>
    [Fact]
    public async Task AcpMode_WithoutSupportsAcp_FallsBack()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin { IncludeAcpCapability = false };
        harness.SetSessionMode(plugin, "ACP");

        var handle = await harness.Service.StartTerminalSessionAsync(Guid.NewGuid(), plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        handle.Session.Should().BeOfType<ScmCoordinatedTerminalSession>();
        harness.Service.GetAcpSession(handle.WorkItemId).Should().BeNull();
        harness.AcpFactory.StartCallCount.Should().Be(0);
    }

    /// <summary>Ein ACP-Startfehler muss als sichtbarer Error-Status gemeldet werden und darf nicht als laufende Session erscheinen.</summary>
    [Fact]
    public async Task AcpStartFailure_SetsErrorVisibleNotRunning()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin { MissingExecutable = true };
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = Guid.NewGuid();
        var statuses = new List<CliProcessStatus>();
        harness.Service.CliProcessStatusChanged += (_, status) => statuses.Add(status);

        var act = () => harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
        statuses.Should().Equal(CliProcessStatus.Error);
        harness.Service.GetCliSession(workItemId).Should().BeNull();
        harness.Service.GetLiveRunStatus(workItemId).Should().BeNull();
    }

    /// <summary>Der ACP-Mitschnitt muss nach Prozessende und Handle-Entfernung weiter abrufbar bleiben.</summary>
    [OsInterfaceFact]
    public async Task GetAcpTranscript_SurvivesSessionEnd()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin();
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = Guid.NewGuid();
        var handle = await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        handle.Process.Kill(entireProcessTree: true);
        await WaitUntilAsync(() => harness.Service.GetAcpSession(workItemId) is null);

        var transcript = harness.Service.GetAcpTranscript(workItemId);
        transcript.Should().NotBeNull();
        transcript!.Entries.Should().Contain(e => e.MethodOrType == "initialize");
        transcript.IsComplete.Should().BeTrue();
    }

    /// <summary>Ein späterer Konsolenstart ersetzt den aktuellen Aufzeichnungsmodus: Ein früherer
    /// flüchtiger ACP-Mitschnitt wird invalidiert und darf Konsolenexporte nicht mehr unterdrücken.</summary>
    [OsInterfaceFact]
    public async Task ConsoleStartAfterAcp_InvalidatesStaleAcpTranscript()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin();
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = Guid.NewGuid();
        var acpHandle = await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);
        harness.Service.GetAcpTranscript(workItemId).Should().NotBeNull();

        acpHandle.Process.Kill(entireProcessTree: true);
        await WaitUntilAsync(() => harness.Service.GetCliSession(workItemId) is null);
        harness.SetSessionMode(plugin, "Konsole");

        var consoleHandle = await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        consoleHandle.Session.Should().BeOfType<ScmCoordinatedTerminalSession>();
        harness.Service.GetAcpTranscript(workItemId).Should().BeNull("der Konsolenstart muss den stale ACP-Modusmitschnitt verwerfen");
    }

    /// <summary>Das geordnete ACP-Stoppen muss auch im WaitingForInput-Zustand einer offenen
    /// Permission den aktiven Turn per session/cancel abbrechen und den Agenten kontrolliert beenden.
    /// Die offene Permission ist ein beaufsichtigtes Szenario (geöffnete Taskansicht): Der Test registriert
    /// einen InteractionRequested-Subscriber, der nicht antwortet — sonst würde der Auto-Response für
    /// unbeaufsichtigte Sessions (Issue #598) die Anfrage korrekterweise sofort selbst schließen und es
    /// gäbe beim Stop gar keine pendelnde Permission mehr.</summary>
    [OsInterfaceFact]
    public async Task StopCliAsync_DuringPermission_SendsSessionCancelAndStopsProcess()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin();
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = Guid.NewGuid();
        var handle = await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);
        var session = (IAcpSession)handle.Session!;
        session.InteractionRequested += HoldPermissionOpen;
        var promptTask = session.SendPromptAsync("Stop während Permission", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null && session.RuntimeStatus == CliRuntimeStatus.WaitingForInput);

        await harness.Service.StopCliAsync(workItemId, TestContext.Current.CancellationToken);

        await promptTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => HasProcessEnded(handle.Process));
        var transcript = harness.Service.GetAcpTranscript(workItemId);
        transcript.Should().NotBeNull();
        transcript!.Entries.Should().Contain(e => e.Direction == "out" && e.MethodOrType == "session/cancel");
        transcript.Entries.Should().Contain(e => e.Direction == "out" && e.MethodOrType == "session/request_permission.response" && e.Payload.Contains("cancelled", StringComparison.Ordinal));
    }

    /// <summary>Eine Cancellation des Stop-Aufrufers ist kein Timeout und darf nicht als regulärer Fehler
    /// verschluckt werden — sie propagiert zum Aufrufer. Die Prozessbereinigung als letzte Barriere ist davon
    /// aber ausgenommen: Ein bereits halb gestoppter Agentenprozess darf nicht als Waise weiterlaufen.</summary>
    [OsInterfaceFact]
    public async Task StopCliAsync_CallerCancellation_Propagates_ButProcessIsFinallyKilled()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin();
        harness.SetSessionMode(plugin, "ACP");
        var workItemId = Guid.NewGuid();
        var handle = await harness.Service.StartTerminalSessionAsync(workItemId, plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);
        var session = (IAcpSession)handle.Session!;
        // Beaufsichtigte Ausgangslage wie beim ersten Stop-Test: Ohne diesen nicht antwortenden
        // Subscriber wäre die Permission durch den Auto-Response unbeaufsichtigter Sessions längst
        // geschlossen und der Test würde keine reale Stop-Situation mehr abbilden.
        session.InteractionRequested += HoldPermissionOpen;
        _ = session.SendPromptAsync("Abbruch während Permission", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var act = () => harness.Service.StopCliAsync(workItemId, cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await WaitUntilAsync(() => HasProcessEnded(handle.Process));
        HasProcessEnded(handle.Process).Should().BeTrue(
            "die finale Prozessend-Barriere muss auch bei Aufrufer-Cancellation den halb gestoppten Prozess bereinigen");
    }

    /// <summary>Ein konkreter ACP-Startfehler bleibt mit der einheitlichen Diagnosemarkierung sichtbar statt still auf Konsole zu fallen.</summary>
    [Fact]
    public async Task StartTerminalSession_AcpStartFailure_ThrowsDiagnosticError()
    {
        using var harness = new Harness();
        var plugin = new AcpCapableTestPlugin { MissingExecutable = true };
        harness.SetSessionMode(plugin, "ACP");

        var act = () => harness.Service.StartTerminalSessionAsync(Guid.NewGuid(), plugin, AppContext.BaseDirectory, ct: TestContext.Current.CancellationToken);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.WithMessage("*[Acp-Diagnose]*");
    }

    /// <summary>Die Session-Bereinigung disposed das Prozess-Handle nach dem Prozessende — ein bereits
    /// disposed Process-Objekt (<see cref="InvalidOperationException"/> bei HasExited) ist damit ebenfalls
    /// ein Nachweis des erfolgreichen Endes, kein Testfehler.</summary>
    private static bool HasProcessEnded(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    /// <summary>Aufsichts-Subscriber, der eine eingegangene Berechtigungsanfrage bewusst unbeantwortet
    /// pendelnd hält. Seine bloße Registrierung macht die Session beaufsichtigt — der hostseitige
    /// Auto-Response für unbeaufsichtigte Sessions greift dann korrekterweise nicht, und der Test kann
    /// die manuellen Antwort- und Stop-Pfade gegen die real pendelnde Permission nachweisen.</summary>
    private static void HoldPermissionOpen(AcpPendingInteraction interaction)
    {
    }

    private static string AcpTestServerPath()
        => Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe");

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(25, TestContext.Current.CancellationToken);
        condition().Should().BeTrue("der erwartete ACP-Zustand muss erreicht werden");
    }

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly string _dbPath;
        private readonly InMemoryCredentialStore _credentials = new();
        public ThrowingOrDelegatingAcpFactory AcpFactory { get; } = new();
        public AiExecutionService Service { get; }

        public Harness()
        {
            var services = new ServiceCollection();
            services.AddSingleton<ICredentialStore>(_credentials);
            services.AddSingleton<ILogger<PluginSettingsService>>(NullLogger<PluginSettingsService>.Instance);
            services.AddSingleton<PluginSettingsService>();
            _dbPath = Path.Combine(Path.GetTempPath(), "acp-tests-" + Guid.NewGuid().ToString("N") + ".db");
            services.AddDbContext<SoftwareschmiedeDbContext>(options =>
                options.UseSqlite($"Data Source={_dbPath}"));
            _provider = services.BuildServiceProvider();
            using (var scope = _provider.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>().Database.EnsureCreated();
            }
            Service = new AiExecutionService(
                NullLogger<AiExecutionService>.Instance,
                NullLoggerFactory.Instance,
                _provider.GetRequiredService<IServiceScopeFactory>(),
                new TestTerminalSessionFactory(),
                Options.Create(new TerminalSessionOptions()),
                TimeProvider.System,
                acpSessionFactory: AcpFactory);
        }

        public void SetSessionMode(AcpCapableTestPlugin plugin, string value)
        {
            var field = plugin.GetSettingGroups().SelectMany(group => group.Fields).Single(field => field.Key == "SessionMode");
            _provider.GetRequiredService<PluginSettingsService>().SetValue(plugin, field, value);
        }

        public async Task<Guid> SeedWorkItemAsync(string? acpSessionId = null)
        {
            var workItemId = Guid.NewGuid();
            using var scope = _provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var projectId = Guid.NewGuid();
            db.Projects.Add(new Project
            {
                Id = projectId,
                Name = "ACP-Testprojekt",
                Status = ProjectStatus.Active,
                CreatedAt = DateTimeOffset.UtcNow
            });
            db.WorkItems.Add(new WorkItem
            {
                Id = workItemId,
                ProjectId = projectId,
                Title = "ACP-Testaufgabe",
                Status = WorkItemStatus.Started,
                AcpSessionId = acpSessionId
            });
            await db.SaveChangesAsync();
            return workItemId;
        }

        public string? ReadAcpSessionId(Guid workItemId)
        {
            using var scope = _provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            return db.WorkItems.Where(x => x.Id == workItemId).Select(x => x.AcpSessionId).FirstOrDefault();
        }

        public void Dispose()
        {
            Service.Dispose();
            _provider.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }
    }

    private sealed class ThrowingOrDelegatingAcpFactory : IAcpSessionFactory
    {
        private readonly AcpSessionService _inner = new();
        public int StartCallCount { get; private set; }
        public AcpSessionSpec? LastSpec { get; private set; }
        public string? LastPreviousSessionId { get; private set; }

        public Task<AcpSessionStartResult> StartAsync(Guid workItemId, AcpSessionSpec spec,
            AcpTranscriptRecorder? transcriptSink = null, Func<CancellationToken, Task<bool>>? healthCheck = null,
            CancellationToken ct = default)
            => StartAsync(workItemId, spec, null, transcriptSink, healthCheck, ct);

        public Task<AcpSessionStartResult> StartAsync(Guid workItemId, AcpSessionSpec spec, string? previousSessionId,
            AcpTranscriptRecorder? transcriptSink = null, Func<CancellationToken, Task<bool>>? healthCheck = null,
            CancellationToken ct = default)
        {
            StartCallCount++;
            LastSpec = spec;
            LastPreviousSessionId = previousSessionId;
            return _inner.StartAsync(workItemId, spec, previousSessionId, transcriptSink, healthCheck, ct);
        }
    }

    private sealed class AcpCapableTestPlugin : CliAiPluginBase
    {
        public bool MissingExecutable { get; init; }
        public bool IncludeAcpCapability { get; init; } = true;
        public override string ProviderFilePrefix => "acp-test";
        public override string PluginName => "ACP-Test";
        public override string PluginPrefix => "Softwareschmiede.AcpTest";
        public override PluginType PluginType => PluginType.DevelopmentAutomation;
        public override TerminalProviderCapabilities TerminalCapabilities => IncludeAcpCapability
            ? TerminalProviderCapabilities.SupportsPty | TerminalProviderCapabilities.SupportsAcp
            : TerminalProviderCapabilities.SupportsPty;
        public override IReadOnlyList<PluginSettingGroup> GetSettingGroups()
            => [new PluginSettingGroup("Session", [new PluginSettingField("SessionMode", "Session-Modus", PluginSettingFieldType.Enum,
                EnumOptions: ["Konsole", "ACP"], DefaultValue: "Konsole")])];
        public override bool SupportsSessionContinuation() => false;
        public override Task<bool> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(true);

        public override Task<AcpSessionSpec?> GetAcpSessionSpecAsync(string localRepoPath, string? parameters = null, CancellationToken ct = default)
        {
            var psi = new ProcessStartInfo
            {
                FileName = MissingExecutable ? Path.Combine(localRepoPath, "missing-acp-agent.exe") : AcpTestServerPath(),
                Arguments = "permission",
                WorkingDirectory = localRepoPath,
                UseShellExecute = false,
            };
            return Task.FromResult<AcpSessionSpec?>(BuildAcpSessionSpec(psi, parameters));
        }

        protected override ProcessStartInfo BuildProcessStartInfo(string localRepoPath, string? parameters)
            => new() { FileName = "acp-test-console", WorkingDirectory = localRepoPath };
    }

    private sealed class InMemoryCredentialStore : ICredentialStore
    {
        private readonly Dictionary<string, string> _values = new();
        public string? GetCredential(string key) => _values.TryGetValue(key, out var value) ? value : null;
        public void SetCredential(string key, string value) => _values[key] = value;
        public void DeleteCredential(string key) => _values.Remove(key);
    }
}
