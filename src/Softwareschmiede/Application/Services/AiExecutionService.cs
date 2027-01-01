using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Application.Services;

/// <summary>
/// Singleton-Service, der laufende CLI-Prozesse für KI-Ausführungen verwaltet.
/// Startet, stoppt und überwacht CLI-Prozesse pro Aufgabe.
/// </summary>
public sealed class AiExecutionService : IRunningAutomationStatusSource, ICliExecutionLimitSource, IDisposable
{
    private static readonly TimeSpan ConPtyOutputDrainTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CliOutputWriterDrainTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Maximale Anzahl gleichzeitig vorgehaltener CLI-Aufzeichnungen (ältere werden verworfen).</summary>
    internal const int MaxRecordingCount = 8;

    private readonly ConcurrentDictionary<Guid, CliProcessHandle> _handles = new();
    private readonly ConcurrentDictionary<Guid, CliOutputRecorder> _recordings = new();
    private readonly ConcurrentDictionary<Guid, AcpTranscriptRecorder> _acpTranscripts = new();
    private readonly ConcurrentDictionary<Guid, string> _acpSessionIds = new();
    private readonly LinkedList<Guid> _acpTranscriptOrder = new();
    private readonly LinkedList<Guid> _recordingOrder = new();
    private readonly object _recordingsLock = new();
    private readonly ILogger<AiExecutionService> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ITerminalSessionFactory _sessionFactory;
    private readonly IAcpSessionFactory? _acpSessionFactory;
    private readonly IOptions<TerminalSessionOptions> _terminalOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ScmStartCheckTrigger? _startCheckTrigger;
    private volatile bool _isDisposed;

    /// <summary>Erstellt eine neue Instanz des <see cref="AiExecutionService"/>.</summary>
    /// <param name="logger">Logger-Instanz.</param>
    /// <param name="loggerFactory">Factory zum Erzeugen kategoriespezifischer Logger (z. B. für <see cref="PseudoConsoleSession"/>).</param>
    /// <param name="scopeFactory">Factory für DI-Scopes (wird für Fehler-Persistierung verwendet).</param>
    /// <param name="sessionFactory">Zentrale Erzeugung der interaktiven Terminal-Session (Auflösung, Preflight, Backend-Wahl).</param>
    /// <param name="terminalOptions">Terminal-Laufzeitparameter (u. a. <see cref="TerminalSessionOptions.RecordingByteBudget"/>).</param>
    /// <param name="timeProvider">Zeitquelle für die Aufzeichnungs-Zeitstempel.</param>
    /// <param name="startCheckTrigger">Optionaler Auslöser der SCM-Startprüfung: Erreicht eine
    /// SCM-Promptsitzung den verifizierten Eingabeprompt, kann ihr Ausführungsplatz für ein
    /// wartendes Ereignis frei werden — die angeforderte Prüfung füllt ihn ohne Poll-Wartezeit.</param>
    /// <param name="acpSessionFactory">Optionale Factory für ACP-Sitzungen; ohne Registrierung fällt der ACP-Modus auf Konsole zurück.</param>
    public AiExecutionService(
        ILogger<AiExecutionService> logger,
        ILoggerFactory loggerFactory,
        IServiceScopeFactory scopeFactory,
        ITerminalSessionFactory sessionFactory,
        IOptions<TerminalSessionOptions> terminalOptions,
        TimeProvider timeProvider,
        ScmStartCheckTrigger? startCheckTrigger = null,
        IAcpSessionFactory? acpSessionFactory = null)
    {
        _logger = logger;
        _loggerFactory = loggerFactory;
        _scopeFactory = scopeFactory;
        _sessionFactory = sessionFactory;
        _terminalOptions = terminalOptions;
        _timeProvider = timeProvider;
        _startCheckTrigger = startCheckTrigger;
        _acpSessionFactory = acpSessionFactory;
    }

    /// <summary>Wird ausgelöst, wenn ein CLI-Prozess gestartet, gestoppt oder ein Fehler aufgetreten ist.</summary>
    /// <remarks>
    /// Der <see cref="CliProcessStatus.Started"/>-Invoke läuft unter der klassenweiten Start-Sperre
    /// (<c>_startLock</c>). Abonnenten müssen daher non-blocking sein und dürfen nicht reentrant
    /// <see cref="StartCliAsync"/>/<see cref="StartTerminalSessionAsync"/> aufrufen — sonst
    /// blockieren/deadlocken sie sämtliche Prozessstarts aller Aufgaben.
    /// </remarks>
    public event Action<Guid, CliProcessStatus>? CliProcessStatusChanged;

    /// <summary>
    /// Wird ausgelöst, wenn eine Startanforderung einen bereits laufenden Prozess zurückgibt
    /// (Early-Return ohne <see cref="CliProcessStatus.Started"/>-Ereignis) bzw. ein laufender
    /// Prozess über <see cref="NotifyRunActive"/> bestätigt wird. Abonnenten können damit die
    /// Laufdaten-Persistenz für laufende Prozesse ohne Gestartet-Ereignis sicherstellen.
    /// </summary>
    /// <remarks>
    /// Vertrag wie bei <see cref="CliProcessStatusChanged"/>: Der Invoke aus den Startpfaden läuft
    /// unter der klassenweiten Start-Sperre (<c>_startLock</c>). Abonnenten müssen non-blocking sein
    /// und dürfen nicht reentrant <see cref="StartCliAsync"/>/<see cref="StartTerminalSessionAsync"/>
    /// aufrufen — sonst blockieren/deadlocken sie sämtliche Prozessstarts aller Aufgaben.
    /// </remarks>
    public event Action<Guid>? CliRunActive;

    /// <inheritdoc/>
    public event Action<int, int>? RunningCountChanged;

    /// <inheritdoc/>
    public bool IsRunning(Guid workItemId)
    {
        if (!_handles.TryGetValue(workItemId, out var handle))
        {
            return false;
        }

        try { return !handle.Process.HasExited; }
        catch { return false; }
    }

    /// <summary>Gibt den laufenden Prozess für eine Aufgabe zurück, oder null wenn kein Prozess läuft.</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <returns>Den laufenden <see cref="System.Diagnostics.Process"/>, oder null.</returns>
    public System.Diagnostics.Process? GetRunningProcess(Guid workItemId)
    {
        if (!_handles.TryGetValue(workItemId, out var handle))
            return null;
        try { return !handle.Process.HasExited ? handle.Process : null; }
        catch { return null; }
    }

    /// <inheritdoc/>
    public int GetRunningCount()
        => _handles.Values.Count(h =>
        {
            try { return !h.Process.HasExited; }
            catch { return false; }
        });

    /// <summary>
    /// Feuert <see cref="CliRunActive"/> für eine Aufgabe, sofern für sie ein Prozess läuft —
    /// sonst No-Op. Für Aufrufer außerhalb des Service, die einen laufenden Prozess bestätigt
    /// haben (z. B. der Session-Alive-Early-Return in <c>EntwicklungsprozessService</c>).
    /// </summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    public void NotifyRunActive(Guid workItemId)
    {
        if (IsRunning(workItemId))
        {
            CliRunActive?.Invoke(workItemId);
        }
    }

    /// <summary>Liefert die IDs aller Aufgaben mit einem laufenden Handle (<c>!HasExited</c>,
    /// Exception-tolerant wie <see cref="GetRunningCount"/>).</summary>
    /// <returns>Die Aufgaben-IDs mit nachweislich laufendem Prozess.</returns>
    public IReadOnlyCollection<Guid> GetRunningWorkItemIds()
        => _handles
            .Where(pair =>
            {
                try { return !pair.Value.Process.HasExited; }
                catch { return false; }
            })
            .Select(pair => pair.Key)
            .ToList();

    /// <inheritdoc/>
    public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId)
    {
        if (!IsRunning(workItemId))
        {
            return null;
        }

        // Abweichung bewusst explizit: Der Live-Substatus kennt kein "null bei Inaktiv/keiner Session"
        // — ein nachweislich laufender Prozess ohne Wartet-Meldung ist fachlich "Läuft" (Issue 342:
        // Live-Zweig des Klassifikators darf nie auf Bereit zurückfallen, solange ein Handle lebt).
        return GetCliSession(workItemId)?.RuntimeStatus.ToWorkItemRunStatus()
            ?? WorkItemRunStatus.Running;
    }

    private readonly SemaphoreSlim _startLock = new(1, 1);

    /// <summary>Startet einen CLI-Prozess für eine Aufgabe und gibt das Handle zurück.</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <param name="aiPlugin">Das zu verwendende KI-Plugin.</param>
    /// <param name="localRepoPath">Pfad zum lokalen Repository-Verzeichnis.</param>
    /// <param name="optionalParameters">Optionale zusätzliche Parameter für den CLI-Start.</param>
    /// <param name="ct">Abbruch-Token.</param>
    /// <param name="startConfig">Optionale Startkonfiguration des Repositories (z. B. Arbeitsverzeichnis).</param>
    /// <param name="gitPlugin">
    /// Optionales Git-Plugin, das zum Klonen des Repositories verwendet wurde (für die Auflösung des
    /// tatsächlichen Repository-Pfads, z. B. bei <c>LocalDirectoryPlugin</c> im <c>InSourceDirectory</c>-Modus).
    /// </param>
    /// <returns>Das <see cref="CliProcessHandle"/> des gestarteten Prozesses.</returns>
    public Task<CliProcessHandle> StartCliAsync(
        Guid workItemId,
        IAiPlugin aiPlugin,
        string localRepoPath,
        string? optionalParameters = null,
        CancellationToken ct = default,
        RepositoryStartConfiguration? startConfig = null,
        IGitPlugin? gitPlugin = null)
        => ScmTaskCoordinator.Shared.RunAsync(workItemId,
            () => StartCliCoreAsync(workItemId, aiPlugin, localRepoPath, optionalParameters, ct, startConfig, gitPlugin), ct);

    private async Task<CliProcessHandle> StartCliCoreAsync(Guid workItemId, IAiPlugin aiPlugin, string localRepoPath,
        string? optionalParameters, CancellationToken ct, RepositoryStartConfiguration? startConfig, IGitPlugin? gitPlugin)
    {
        await _startLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_handles.TryGetValue(workItemId, out var existing))
            {
                bool istNochAktiv;
                try { istNochAktiv = !existing.Process.HasExited; }
                catch { istNochAktiv = false; }

                if (istNochAktiv)
                {
                    _logger.LogWarning("CLI-Prozess für Aufgabe {AufgabeId} läuft bereits – zweiter Start abgewiesen.", workItemId);
                    CliRunActive?.Invoke(workItemId);
                    return existing;
                }
            }

            var effectiveWorkdir = await WorkingDirectoryResolver.DetermineEffectiveWorkingDirectoryAsync(localRepoPath, startConfig, gitPlugin, ct).ConfigureAwait(false);

            var psi = await aiPlugin.StartCliAsync(effectiveWorkdir, optionalParameters, ct).ConfigureAwait(false);

            // Sicherstellen, dass der vollständige PATH des aktuellen Prozesses übergeben wird.
            // Bei UseShellExecute=false wird nur der Prozess-PATH genutzt — der kann bei WPF-Apps
            // kürzer sein als der vollständige Nutzer-PATH (z. B. fehlt npm/node bin-Verzeichnis).
            if (!psi.UseShellExecute && !psi.EnvironmentVariables.ContainsKey("PATH"))
            {
                psi.EnvironmentVariables["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            }

            _logger.LogInformation("CLI-Prozess für Aufgabe {AufgabeId} starten.", workItemId);

            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var handle = new CliProcessHandle(workItemId, process);

            process.Exited += (_, _) => HandleProcessExitedAsync(workItemId, process, handle, "Standard").SafeFireAndForget(_logger, "AiExecutionService.HandleProcessExitedAsync");

            // Handle VOR process.Start() eintragen, damit der Exited-Handler
            // das Handle immer vorfindet (Race-Condition bei sehr kurzlebigen Prozessen).
            _handles[workItemId] = handle;

            bool started;
            try
            {
                started = process.Start();
            }
            catch
            {
                _handles.TryRemove(workItemId, out _);
                throw;
            }

            if (!started)
            {
                _handles.TryRemove(workItemId, out _);
                throw new InvalidOperationException("Prozess konnte nicht gestartet werden.");
            }

            _logger.LogInformation("CLI-Prozess für Aufgabe {AufgabeId} gestartet (PID: {Pid}).", workItemId, process.Id);
            RaiseRunningCountChanged();
            CliProcessStatusChanged?.Invoke(workItemId, CliProcessStatus.Started);

            return handle;
        }
        finally
        {
            _startLock.Release();
        }
    }

    /// <summary>Startet einen CLI-Prozess für eine Aufgabe über eine interaktive Terminal-Session
    /// (PTY-Backend oder diagnostizierter Pipe-Fallback, gewählt durch <see cref="ITerminalSessionFactory"/>).</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <param name="aiPlugin">Das zu verwendende KI-Plugin.</param>
    /// <param name="localRepoPath">Pfad zum lokalen Repository-Verzeichnis.</param>
    /// <param name="optionalParameters">Optionale zusätzliche Parameter für den CLI-Start.</param>
    /// <param name="ct">Abbruch-Token.</param>
    /// <param name="startConfig">Optionale Startkonfiguration des Repositories (z. B. Arbeitsverzeichnis).</param>
    /// <param name="gitPlugin">
    /// Optionales Git-Plugin, das zum Klonen des Repositories verwendet wurde (für die Auflösung des
    /// tatsächlichen Repository-Pfads, z. B. bei <c>LocalDirectoryPlugin</c> im <c>InSourceDirectory</c>-Modus).
    /// </param>
    /// <param name="repositoryUrl">Optionale Repository-URL der Arbeitskopie; Quelle des Zielhosts
    /// für die hostgebundene SCM-Anbindung des Agenten (<see cref="IScmAgentAccess"/>).</param>
    /// <returns>Das <see cref="CliProcessHandle"/> des gestarteten Prozesses.</returns>
    public Task<CliProcessHandle> StartTerminalSessionAsync(
        Guid workItemId,
        IAiPlugin aiPlugin,
        string localRepoPath,
        string? optionalParameters = null,
        CancellationToken ct = default,
        RepositoryStartConfiguration? startConfig = null,
        IGitPlugin? gitPlugin = null,
        string? repositoryUrl = null)
        => ScmTaskCoordinator.Shared.RunAsync(workItemId,
            () => StartTerminalSessionCoreAsync(workItemId, aiPlugin, localRepoPath, optionalParameters, ct, startConfig, gitPlugin, repositoryUrl), ct);

    private async Task<CliProcessHandle> StartTerminalSessionCoreAsync(Guid workItemId, IAiPlugin aiPlugin, string localRepoPath,
        string? optionalParameters, CancellationToken ct, RepositoryStartConfiguration? startConfig, IGitPlugin? gitPlugin,
        string? repositoryUrl)
    {
        await _startLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_handles.TryGetValue(workItemId, out var existing))
            {
                bool istNochAktiv;
                try { istNochAktiv = !existing.Process.HasExited; }
                catch { istNochAktiv = false; }

                if (istNochAktiv)
                {
                    _logger.LogWarning("CLI-Prozess für Aufgabe {AufgabeId} läuft bereits – zweiter Start abgewiesen.", workItemId);
                    CliRunActive?.Invoke(workItemId);
                    return existing;
                }
            }

            var effectiveWorkdir = await WorkingDirectoryResolver.DetermineEffectiveWorkingDirectoryAsync(localRepoPath, startConfig, gitPlugin, ct).ConfigureAwait(false);

            if (await TryStartAcpSessionCoreAsync(workItemId, aiPlugin, effectiveWorkdir, optionalParameters, gitPlugin, repositoryUrl, ct).ConfigureAwait(false) is { } acpHandle)
            {
                return acpHandle;
            }

            var spec = await aiPlugin.GetTerminalStartSpecAsync(effectiveWorkdir, optionalParameters, ct).ConfigureAwait(false);
            spec = await WithScmAgentEnvironmentAsync(spec, gitPlugin, repositoryUrl, ct).ConfigureAwait(false);
            try { ScmCliWorkspaceTrust.EnsureTrusted(aiPlugin.PluginPrefix, spec); }
            catch (Exception ex)
            {
                // Eine nicht vorbereitete Vertrauensentscheidung darf den CLI-Start nie blockieren;
                // der Adapter erkennt den Dialog anschließend als eigenen Wartezustand.
                _logger.LogWarning(ex, "Vertrauensstatus des CLI-Arbeitsverzeichnisses konnte nicht vorbereitet werden.");
            }
            IReadOnlyList<ScmCliConfigurationFile> scmConfiguration;
            try { scmConfiguration = ScmCliAccessEvaluator.Capture(aiPlugin.PluginPrefix, spec); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Ein nicht verfügbarer SCM-Kanal darf einen regulären manuellen CLI-Start niemals brechen.
                scmConfiguration = [new ScmCliConfigurationFile("unavailable-managed-configuration", "unknown")];
            }

            var outputWriter = new CliOutputLogWriter(
                workItemId,
                _scopeFactory,
                _loggerFactory.CreateLogger<CliOutputLogWriter>());

            // Rohbyte-Mitschnitt (Diagnose-Werkzeug): läuft ab Session-Erzeugung mit und erfasst
            // damit auch frühe Chunks ohne Race-Bedingung. Bei deaktiviertem Budget wird der
            // Protokoll-Writer direkt übergeben (kein einelementiges Composite).
            var options = _terminalOptions.Value;
            CliOutputRecorder? recorder = options.RecordingByteBudget > 0
                ? new CliOutputRecorder(
                    workItemId,
                    spec.PluginName,
                    options.DefaultCols,
                    options.DefaultRows,
                    options.RecordingByteBudget,
                    _timeProvider,
                    _loggerFactory.CreateLogger<CliOutputRecorder>())
                : null;
            ITerminalOutputSink outputSink = recorder is not null
                ? new CompositeTerminalOutputSink(outputWriter, recorder)
                : outputWriter;

            TerminalSessionStartResult startResult;
            try
            {
                startResult = await _sessionFactory.StartAsync(workItemId, spec, outputSink, aiPlugin.CheckHealthAsync, ct).ConfigureAwait(false);
            }
            catch
            {
                await outputSink.CompleteAsync(CliOutputWriterDrainTimeout, ct).ConfigureAwait(false);
                throw;
            }

            var process = startResult.Process;
            var session = new ScmCoordinatedTerminalSession(workItemId, startResult.Session);
            var handle = new CliProcessHandle(workItemId, process)
            {
                Session = session,
                OutputSink = outputSink
            };

            // Ein erfolgreich gestarteter Konsolenlauf ist der neue aktuelle Mitschnitt-Modus der
            // Aufgabe. Ein historischer ACP-Mitschnitt aus derselben laufenden App-Instanz darf die
            // jetzt wieder zutreffenden Roh-/Replay-Exporte nicht mehr als stale Modusrest ausblenden.
            RemoveAcpTranscript(workItemId);

            // Der Recorder-Eintrag überlebt das Session-Ende (der CliProcessHandle wird bei Exited
            // entfernt) und wird beim nächsten Start derselben Aufgabe ersetzt.
            if (recorder is not null)
                RegisterRecording(workItemId, recorder);

            // Exit-/Fehlerbehandlung läuft über die Session — sie besitzt das native Prozess-Handle und
            // erkennt das Prozessende selbst (Process.Exited bzw. Ende des Output-Streams). Das Handle wird
            // vor der Event-Verdrahtung eingetragen, damit ein bereits ausgelöstes Exited/Failed das
            // Handle vorfindet (sonst würde HandleExitedCoreAsync es stillschweigend verwerfen).
            _handles[workItemId] = handle;

            var promptAdapter = new ScmPromptSessionAdapter(workItemId, handle.CliRunId, aiPlugin.PluginPrefix,
                spec, session, scmConfiguration, () => _handles.TryGetValue(workItemId, out var active) && ReferenceEquals(active, handle), _timeProvider);
            handle.ScmPromptSession = promptAdapter;
            session.InputStarted = promptAdapter.MarkInputStarted;
            // Erreicht die Sitzung ihren verifizierten Eingabeprompt, kann die Aufgabe ihren
            // Ausführungsplatz freigeben — die angeforderte Startprüfung füllt ihn ereignisgesteuert.
            handle.ScmPromptSession.ReadyStatusChanged += status =>
            {
                if (status == ScmPromptReadyStatus.Ready)
                    _startCheckTrigger?.RequestStartCheck();
            };
            // RefreshScreen im Adapter-Konstruktor kann bereits vor der Verdrahtung Ready gesetzt
            // haben — ein solcher Zustand ohne Übergang wird einmalig nachgemeldet.
            if (handle.ScmPromptSession.ReadyStatus == ScmPromptReadyStatus.Ready)
                _startCheckTrigger?.RequestStartCheck();

            session.Exited += (_, e) => HandleSessionEndedAsync(workItemId, handle, e.ExitCode, "Terminal").SafeFireAndForget(_logger, "AiExecutionService.HandleSessionEndedAsync");
            session.Failed += (_, e) => HandleSessionFailedAsync(workItemId, handle, e).SafeFireAndForget(_logger, "AiExecutionService.HandleSessionFailedAsync");

            // Ein vor der Verdrahtung ausgelöstes Failed (z. B. Leseschleifen-Fehler bei noch
            // laufendem Prozess) ist ohne Subscriber verlorengegangen — über den auf der Session
            // sichtbaren Fehlerzustand nachträglich wie ein reguläres Failed behandeln. Der Check
            // steht vor dem HasExited-Recheck: Ein fataler Session-Fehler ist der schwerwiegendere
            // Zustand und führt gemäß Plan auf CliProcessStatus.Fehler (der Exit-Code wird dabei
            // mitgeführt, sofern er bereits bekannt ist).
            if (session.Failure is { } preWiringFailure)
            {
                await HandleSessionFailedAsync(workItemId, handle, preWiringFailure).ConfigureAwait(false);
                return handle;
            }

            // Wenn der Prozess bereits vor der Event-Verdrahtung beendet wurde, hat die Session ihr
            // Exited eventuell schon vor der Registrierung ausgelöst — dann hier über denselben Pfad
            // wie ein reguläres Exited-Event bereinigen: HandleExitedCoreAsync entfernt das Handle
            // atomar (Genau-einmal-Semantik auch gegen ein parallel zugestelltes Exited) und bildet
            // den Exit-Code korrekt auf Stopped/Fehler inkl. Fehler-Protokolleintrag ab (kein
            // Gestartet-Event für einen bereits beendeten Prozess).
            if (process.HasExited)
            {
                await HandleSessionEndedAsync(workItemId, handle, session.ExitCode ?? TryGetExitCode(process), "Terminal").ConfigureAwait(false);
                return handle;
            }

            // Hat ein zwischenzeitlich ausgelöstes Session-Event (Exited/Failed) das Handle bereits
            // entfernt und den Endzustand gemeldet, darf kein Gestartet-Event mehr folgen.
            if (!_handles.TryGetValue(workItemId, out var registered) || !ReferenceEquals(registered, handle))
            {
                return handle;
            }

            _logger.LogInformation("CLI-Prozess (Terminal-Session) für Aufgabe {AufgabeId} gestartet (PID: {Pid}).", workItemId, process.Id);
            RaiseRunningCountChanged();
            CliProcessStatusChanged?.Invoke(workItemId, CliProcessStatus.Started);

            return handle;
        }
        finally
        {
            _startLock.Release();
        }
    }

    /// <summary>Ermittelt den für ein KI-Plugin gespeicherten Session-Modus. Fehlerhafte oder
    /// fehlende Einstellungen führen bewusst auf den konservativen Konsolen-Modus zurück.</summary>
    private CliSessionMode ResolveCliSessionMode(IAiPlugin aiPlugin)
    {
        if (!aiPlugin.TerminalCapabilities.HasFlag(TerminalProviderCapabilities.SupportsAcp))
            return CliSessionMode.Konsole;

        try
        {
            var field = aiPlugin.GetSettingGroups()
                .SelectMany(group => group.Fields)
                .FirstOrDefault(field => string.Equals(field.Key, "SessionMode", StringComparison.OrdinalIgnoreCase));
            if (field is null)
                return CliSessionMode.Konsole;

            using var scope = _scopeFactory.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<PluginSettingsService>();
            var value = settings.GetValue(aiPlugin, field) ?? field.DefaultValue;
            return string.Equals(value, "ACP", StringComparison.OrdinalIgnoreCase)
                ? CliSessionMode.Acp
                : CliSessionMode.Konsole;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Session-Modus für Plugin {Plugin} konnte nicht gelesen werden; Konsolen-Modus wird verwendet.", aiPlugin.PluginName);
            return CliSessionMode.Konsole;
        }
    }

    /// <summary>Startet bei gewähltem ACP-Modus eine strukturierte Sitzung. Liefert <c>null</c>,
    /// wenn der Konsolenpfad verwendet werden soll; ein konkreter ACP-Startfehler wird dagegen
    /// nicht kaschiert, sondern mit Diagnose weitergeworfen.</summary>
    private async Task<CliProcessHandle?> TryStartAcpSessionCoreAsync(
        Guid workItemId,
        IAiPlugin aiPlugin,
        string effectiveWorkdir,
        string? optionalParameters,
        IGitPlugin? gitPlugin,
        string? repositoryUrl,
        CancellationToken ct)
    {
        if (ResolveCliSessionMode(aiPlugin) != CliSessionMode.Acp)
            return null;

        if (_acpSessionFactory is null)
        {
            _logger.LogWarning("ACP-Modus für Plugin {Plugin} ist gewählt, aber keine ACP-Session-Factory registriert; Konsolen-Modus wird verwendet.", aiPlugin.PluginName);
            return null;
        }

        var acpSpec = await aiPlugin.GetAcpSessionSpecAsync(effectiveWorkdir, optionalParameters, ct).ConfigureAwait(false);
        if (acpSpec is null)
        {
            _logger.LogWarning("Plugin {Plugin} liefert keine ACP-Startspec; Konsolen-Modus wird verwendet.", aiPlugin.PluginName);
            return null;
        }

        acpSpec = await WithScmAgentEnvironmentAsync(acpSpec, gitPlugin, repositoryUrl, ct).ConfigureAwait(false);
        var terminalSpec = ToTerminalSpec(acpSpec);
        try { ScmCliWorkspaceTrust.EnsureTrusted(aiPlugin.PluginPrefix, terminalSpec); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Vertrauensstatus des CLI-Arbeitsverzeichnisses konnte nicht vorbereitet werden.");
        }

        IReadOnlyList<ScmCliConfigurationFile> scmConfiguration;
        try { scmConfiguration = ScmCliAccessEvaluator.Capture(aiPlugin.PluginPrefix, terminalSpec); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            scmConfiguration = [new ScmCliConfigurationFile("unavailable-managed-configuration", "unknown")];
        }

        // Im ACP-Modus entsteht bewusst kein CliOutputLogWriter: Die strukturierte Protokollaufzeichnung
        // (AcpTranscriptRecorder) ersetzt die Konsolen-Roh-/Replay-Artefakte vollständig. Dadurch bleiben
        // die terminalspezifischen Exporte auch nach Session-Ende korrekt leer bzw. ausgeblendet.
        var transcriptRecorder = new AcpTranscriptRecorder(
            workItemId,
            acpSpec.PluginName,
            _terminalOptions.Value.RecordingByteBudget > 0 ? _terminalOptions.Value.RecordingByteBudget : AcpTranscriptRecorder.DefaultByteBudget,
            _timeProvider,
            _loggerFactory.CreateLogger<AcpTranscriptRecorder>());

        AcpSessionStartResult startResult;
        try
        {
            if (!_acpSessionIds.TryGetValue(workItemId, out var previousSessionId))
            {
                // Nach einem Neustart dieser Anwendung ist der In-Memory-Zwischenspeicher leer:
                // Die zuletzt persistierte ACP-Session-ID der Aufgabe ermöglicht die Fortsetzung
                // per session/load trotzdem — veraltete IDs fängt der Handshake-Fallback ab.
                previousSessionId = await LoadPersistedAcpSessionIdAsync(workItemId, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(previousSessionId))
                    _acpSessionIds[workItemId] = previousSessionId;
            }
            startResult = await _acpSessionFactory.StartAsync(
                workItemId,
                acpSpec,
                previousSessionId,
                transcriptRecorder,
                aiPlugin.CheckHealthAsync,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            transcriptRecorder.Complete();
            if (ex is OperationCanceledException && ct.IsCancellationRequested)
                throw;

            // Ein ACP-Handshake-/Startfehler hat noch kein lebendiges Session-Objekt, das über sein
            // Failed-Ereignis in die normale Pipeline einmünden könnte. Status und Fehlerursache werden
            // deshalb hier direkt über denselben sichtbaren CliProcessStatus-/Persistenzpfad gemeldet;
            // die Ausnahme bleibt für den unmittelbaren Startaufrufer erhalten.
            _logger.LogError(ex, "ACP-Sitzung für Aufgabe {AufgabeId} konnte nicht gestartet werden.", workItemId);
            PersistFailureAsync(workItemId, null, ex.Message).SafeFireAndForget(_logger, "AiExecutionService.PersistFailureAsync");
            CliProcessStatusChanged?.Invoke(workItemId, CliProcessStatus.Error);
            throw;
        }

        var process = startResult.Process;
        var session = startResult.Session;
        var handle = new CliProcessHandle(workItemId, process)
        {
            Session = session
        };
        RegisterAcpTranscript(workItemId, transcriptRecorder);
        _acpSessionIds[workItemId] = session.SessionId;
        PersistAcpSessionIdAsync(workItemId, session.SessionId).SafeFireAndForget(_logger, "AiExecutionService.PersistAcpSessionIdAsync");
        _handles[workItemId] = handle;

        var promptAdapter = new ScmAcpPromptSessionAdapter(workItemId, handle.CliRunId, aiPlugin.PluginPrefix,
            acpSpec, session, scmConfiguration, () => _handles.TryGetValue(workItemId, out var active) && ReferenceEquals(active, handle), _timeProvider);
        handle.ScmPromptSession = promptAdapter;
        handle.ScmPromptSession.ReadyStatusChanged += status =>
        {
            if (status == ScmPromptReadyStatus.Ready)
                _startCheckTrigger?.RequestStartCheck();
        };
        if (handle.ScmPromptSession.ReadyStatus == ScmPromptReadyStatus.Ready)
            _startCheckTrigger?.RequestStartCheck();

        session.Exited += (_, e) => HandleSessionEndedAsync(workItemId, handle, e.ExitCode, "ACP").SafeFireAndForget(_logger, "AiExecutionService.HandleSessionEndedAsync");
        session.Failed += (_, e) => HandleSessionFailedAsync(workItemId, handle, e).SafeFireAndForget(_logger, "AiExecutionService.HandleSessionFailedAsync");

        if (session.Failure is { } preWiringFailure)
        {
            await HandleSessionFailedAsync(workItemId, handle, preWiringFailure).ConfigureAwait(false);
            return handle;
        }

        if (process.HasExited)
        {
            await HandleSessionEndedAsync(workItemId, handle, session.ExitCode ?? TryGetExitCode(process), "ACP").ConfigureAwait(false);
            return handle;
        }

        if (!_handles.TryGetValue(workItemId, out var registered) || !ReferenceEquals(registered, handle))
        {
            return handle;
        }

        _logger.LogInformation("CLI-Prozess (ACP-Session) für Aufgabe {AufgabeId} gestartet (PID: {Pid}, ACP-Session: {AcpSessionId}).", workItemId, process.Id, session.SessionId);
        PersistAcpTranscriptVolatilityNoticeAsync(workItemId).SafeFireAndForget(_logger, "AiExecutionService.PersistAcpTranscriptVolatilityNoticeAsync");
        RaiseRunningCountChanged();
        CliProcessStatusChanged?.Invoke(workItemId, CliProcessStatus.Started);
        return handle;
    }

    /// <summary>Schreibt einen dauerhaften, laienverständlichen Protokolleintrag in die Aufgabe:
    /// Der strukturierte ACP-Mitschnitt wird bewusst nicht persistent gespeichert — ohne diesen
    /// Hinweis ist nach einem App-Neustart nicht erkennbar, ob es nie ein Transkript gab oder ob
    /// das Fehlen erwartetes Verhalten ist.</summary>
    private async Task PersistAcpTranscriptVolatilityNoticeAsync(Guid workItemId)
    {
        if (_isDisposed)
            return;

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var logService = scope.ServiceProvider.GetRequiredService<LogService>();
            await logService.AddEntryAsync(
                workItemId,
                LogEntryType.SystemMessage,
                "Diese Aufgabe nutzt eine ACP-Sitzung. Der strukturierte Sitzungsmitschnitt wird nur flüchtig im Arbeitsspeicher gehalten "
                + "und steht nach einem Neustart dieser Anwendung nicht mehr zur Verfügung. "
                + "Exportieren Sie ihn bei Bedarf rechtzeitig über die Schaltfläche „ACP-Transkript“ in der CLI-Gruppe.").ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Flüchtigkeitshinweis zum ACP-Mitschnitt für Aufgabe {AufgabeId} konnte nicht protokolliert werden.", workItemId);
        }
    }

    private static TerminalSessionStartSpec ToTerminalSpec(AcpSessionSpec spec)
        => new()
        {
            FileName = spec.FileName,
            Arguments = spec.Arguments,
            WorkingDirectory = spec.WorkingDirectory,
            EnvironmentVariables = spec.EnvironmentVariables,
            PluginName = spec.PluginName,
            OptionalParameters = spec.OptionalParameters,
            Capabilities = TerminalProviderCapabilities.SupportsAcp,
        };

    private async Task<AcpSessionSpec> WithScmAgentEnvironmentAsync(
        AcpSessionSpec spec, IGitPlugin? gitPlugin, string? repositoryUrl, CancellationToken ct)
    {
        var terminalSpec = await WithScmAgentEnvironmentAsync(ToTerminalSpec(spec), gitPlugin, repositoryUrl, ct).ConfigureAwait(false);
        return ReferenceEquals(terminalSpec.EnvironmentVariables, spec.EnvironmentVariables)
            ? spec
            : spec with { EnvironmentVariables = terminalSpec.EnvironmentVariables };
    }


    /// <summary>Ergänzt die vom Repository-SCM-Plugin bereitgestellte Agenten-Anbindung (z. B.
    /// <c>GH_TOKEN</c> der <c>gh</c>-CLI) in der Prozessumgebung des CLI-Starts: Erlaubte
    /// Issue-/PR-Aktionen führt der Agent im Arbeitsverzeichnis selbst aus und arbeitet dafür
    /// mit denselben Berechtigungen wie der Host. Die Werte können Geheimnisse enthalten;
    /// sie werden ausschließlich in <see cref="TerminalSessionStartSpec.EnvironmentVariables"/>
    /// übergeben und niemals protokolliert — sie sind bewusst auch kein Bestandteil des
    /// <see cref="ScmCliAccessEvaluator"/>-Fingerprints. Eine fehlende oder fehlschlagende
    /// Anbindung blockiert den regulären CLI-Start nicht.</summary>
    private async Task<TerminalSessionStartSpec> WithScmAgentEnvironmentAsync(
        TerminalSessionStartSpec spec, IGitPlugin? gitPlugin, string? repositoryUrl, CancellationToken ct)
    {
        if (gitPlugin is not IScmAgentAccess agentAccess)
        {
            return spec;
        }

        IReadOnlyDictionary<string, string?> agentEnvironment;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var account = await scope.ServiceProvider.GetRequiredService<AppSettingService>().GetScmAccountModeAsync(ct).ConfigureAwait(false);
            agentEnvironment = await agentAccess.GetAgentEnvironmentAsync(account, repositoryUrl, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "SCM-Anbindung für die Agenten-Sitzung konnte nicht aufgelöst werden; der CLI-Start erfolgt ohne sie.");
            return spec;
        }

        if (agentEnvironment.Count == 0)
        {
            return spec;
        }

        var environment = new Dictionary<string, string?>(spec.EnvironmentVariables, StringComparer.Ordinal);
        foreach (var entry in agentEnvironment)
        {
            environment[entry.Key] = entry.Value;
        }
        return spec with { EnvironmentVariables = environment };
    }

    /// <summary>Gibt die <see cref="ICliSession"/> für eine Aufgabe zurück — die zentrale
    /// Session-Nachschlagestelle unabhängig vom Hosting-Modus (Konsole oder ACP).</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <returns>Die <see cref="ICliSession"/>, oder null wenn keine Session vorhanden ist.</returns>
    public ICliSession? GetCliSession(Guid workItemId)
    {
        if (!_handles.TryGetValue(workItemId, out var handle))
            return null;
        return handle.Session;
    }

    /// <summary>Gibt die <see cref="ITerminalSession"/> für eine Aufgabe zurück, oder null wenn keine
    /// Konsolen-Session vorhanden ist (klassischer Start oder ACP-Modus).</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <returns>Die <see cref="ITerminalSession"/>, oder null.</returns>
    public ITerminalSession? GetTerminalSession(Guid workItemId)
        => GetCliSession(workItemId) as ITerminalSession;

    /// <summary>Gibt die <see cref="IAcpSession"/> für eine Aufgabe zurück, oder null wenn keine
    /// ACP-Session vorhanden ist.</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <returns>Die <see cref="IAcpSession"/>, oder null.</returns>
    public IAcpSession? GetAcpSession(Guid workItemId)
        => GetCliSession(workItemId) as IAcpSession;

    /// <summary>Gibt das ACP-Sitzungstranskript der letzten ACP-Session einer Aufgabe zurück —
    /// auch nach dem Session-Ende abrufbar (der Eintrag überlebt das Handle).</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <returns>Ein Snapshot der <see cref="AcpTranscriptRecording"/>, oder null wenn keine
    /// Aufzeichnung existiert.</returns>
    public AcpTranscriptRecording? GetAcpTranscript(Guid workItemId)
        => _acpTranscripts.TryGetValue(workItemId, out var recorder) ? recorder.GetRecording() : null;

    /// <summary>Entfernt den flüchtigen ACP-Mitschnitt einer Aufgabe, wenn eine neue Konsolen-Session
    /// den aktuellen Aufzeichnungsmodus ersetzt.</summary>
    private void RemoveAcpTranscript(Guid workItemId)
    {
        lock (_recordingsLock)
        {
            _acpTranscripts.TryRemove(workItemId, out _);
            _acpTranscriptOrder.Remove(workItemId);
        }
    }

    /// <summary>Registriert einen ACP-Transkript-Recorder für den Export; analog
    /// <see cref="RegisterRecording"/> auf <see cref="MaxRecordingCount"/> begrenzt.</summary>
    private void RegisterAcpTranscript(Guid workItemId, AcpTranscriptRecorder recorder)
    {
        lock (_recordingsLock)
        {
            _acpTranscripts[workItemId] = recorder;
            _acpTranscriptOrder.Remove(workItemId);
            _acpTranscriptOrder.AddLast(workItemId);
            while (_acpTranscriptOrder.Count > MaxRecordingCount)
            {
                _acpTranscripts.TryRemove(_acpTranscriptOrder.First!.Value, out _);
                _acpTranscriptOrder.RemoveFirst();
            }
        }
    }

    /// <summary>Gibt den an den tatsächlichen Start gebundenen SCM-Adapter zurück; Alt-/Shellstarts haben keinen sicheren Vertrag.</summary>
    public IScmPromptSessionAdapter? GetScmPromptSession(Guid workItemId)
        => _handles.TryGetValue(workItemId, out var handle) ? handle.ScmPromptSession : null;

    /// <summary>Gibt die Rohbyte-Aufzeichnung der letzten Terminal-Session einer Aufgabe zurück —
    /// auch nach dem Session-Ende abrufbar (der Eintrag überlebt das Handle).</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <returns>Ein Snapshot der <see cref="CliOutputRecording"/>, oder null wenn keine Aufzeichnung
    /// existiert (kein Session-Start oder Aufzeichnung via <c>RecordingByteBudget</c> deaktiviert).</returns>
    public CliOutputRecording? GetCliRecording(Guid workItemId)
        => _recordings.TryGetValue(workItemId, out var recorder) ? recorder.GetRecording() : null;

    /// <summary>Registriert einen Recorder für den Export. Die Registry ist auf die letzten
    /// <see cref="MaxRecordingCount"/> Aufgaben begrenzt — ältere Mitschnitte werden
    /// verworfen, damit der Speicherverbrauch nicht unbegrenzt mit der Zahl gestarteter
    /// Sessions wächst (ein Eintrag kann bis zu <c>RecordingByteBudget</c> Bytes halten).
    /// Ein Neustart derselben Aufgabe zählt als jüngster Eintrag.</summary>
    private void RegisterRecording(Guid workItemId, CliOutputRecorder recorder)
    {
        lock (_recordingsLock)
        {
            _recordings[workItemId] = recorder;
            _recordingOrder.Remove(workItemId);
            _recordingOrder.AddLast(workItemId);
            while (_recordingOrder.Count > MaxRecordingCount)
            {
                _recordings.TryRemove(_recordingOrder.First!.Value, out _);
                _recordingOrder.RemoveFirst();
            }
        }
    }

    /// <summary>Stoppt den laufenden CLI-Prozess für eine Aufgabe (SIGTERM → 5s → Kill).</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <param name="ct">Abbruch-Token.</param>
    public async Task StopCliAsync(Guid workItemId, CancellationToken ct = default)
    {
        if (!_handles.TryGetValue(workItemId, out var handle))
        {
            return;
        }

        var process = handle.Process;
        handle.IntentionallyStopped = true;

        _logger.LogInformation("CLI-Prozess für Aufgabe {AufgabeId} beenden.", workItemId);

        try
        {
            if (process.HasExited)
            {
                return;
            }

            if (handle.Session is IAcpSession acpSession)
            {
                // Geordnetes ACP-Ende statt Fenster-/Terminalheuristik: offene Berechtigungen zuerst
                // mit cancelled schließen, einen laufenden Turn per session/cancel abbrechen, dann stdin
                // schließen und erst nach einer kurzen Gnadenfrist den Prozessbaum killen.
                // Der Turn-Zustand wird zu Stop-Beginn erfasst: Das cancelled-Schließen der Berechtigung
                // kann den Turn bereits regulär beenden, bevor die Cancel-Entscheidung fällt — ein zum
                // Stop-Zeitpunkt laufender Turn muss trotzdem verlässlich per session/cancel abgebrochen
                // werden (auf einem bereits beendeten Turn ist die Notification protokollseitig ein No-op).
                var turnInFlightAtStop = acpSession.RuntimeStatus == CliRuntimeStatus.Running || acpSession.PendingInteraction is not null;
                var answeredPermissions = new HashSet<string>(StringComparer.Ordinal);
                while (acpSession.PendingInteraction is { } pending && answeredPermissions.Add(pending.RequestId))
                {
                    try
                    {
                        await acpSession.RespondToInteractionAsync(pending.RequestId, "cancelled", ct).ConfigureAwait(false);
                    }
                    catch (InvalidOperationException ex)
                    {
                        _logger.LogDebug(ex, "Offene ACP-Berechtigung {RequestId} war beim Stoppen bereits geschlossen.", pending.RequestId);
                        break;
                    }
                }

                // Running markiert den aktiven Turn direkt. Während einer offenen Permission lautet
                // der sichtbare Status dagegen WaitingForInput, obwohl ebenfalls noch ein Turn in
                // flight ist — genau dieser Fall muss beim Stoppen ebenfalls session/cancel senden.
                if (turnInFlightAtStop || acpSession.RuntimeStatus == CliRuntimeStatus.Running || acpSession.PendingInteraction is not null)
                {
                    try
                    {
                        await acpSession.CancelTurnAsync(ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogDebug(ex, "session/cancel für Aufgabe {AufgabeId} konnte beim Stoppen nicht zugestellt werden.", workItemId);
                    }
                }

                try { process.StandardInput.Close(); }
                catch (InvalidOperationException) { }
                catch (IOException) { }

                var acpExited = await WaitForExitAsync(process, TimeSpan.FromMilliseconds(1500), ct).ConfigureAwait(false);
                if (!acpExited)
                {
                    _logger.LogWarning("ACP-Agentenprozess für Aufgabe {AufgabeId} antwortet nach stdin-Schließung nicht – Kill.", workItemId);
                    process.Kill(entireProcessTree: true);
                    await WaitForExitAsync(process, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                }
                return;
            }

            process.CloseMainWindow();
            var exited = await WaitForExitAsync(process, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            if (!exited)
            {
                _logger.LogWarning("CLI-Prozess für Aufgabe {AufgabeId} antwortet nicht – Kill.", workItemId);
                process.Kill(entireProcessTree: true);
                await WaitForExitAsync(process, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Fehler beim Beenden des CLI-Prozesses für Aufgabe {AufgabeId}.", workItemId);
        }
        finally
        {
            // Die Prozessend-Barriere ist bewusst von der Aufrufer-Cancellation ausgenommen: Wird
            // der Stop mitten in der Gnadenfrist oder der Permission-/Cancel-Phase abgebrochen,
            // propagiert der Abbruch zwar weiter — ein bereits halb gestoppter Agentenprozess
            // (stdin geschlossen, aber nicht beendet) darf aber nicht als Waise weiterlaufen.
            try
            {
                if (!process.HasExited)
                {
                    _logger.LogWarning("CLI-Prozess für Aufgabe {AufgabeId} läuft nach der Stop-Sequenz noch – finaler Kill.", workItemId);
                    process.Kill(entireProcessTree: true);
                    await WaitForExitAsync(process, TimeSpan.FromSeconds(2), CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Finale Prozessbereinigung für Aufgabe {AufgabeId} fehlgeschlagen.", workItemId);
            }
        }
    }

    /// <summary>Gibt den Exit-Code des letzten Prozesses zurück.</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <returns>Der Exit-Code, oder null wenn kein Prozess bekannt ist.</returns>
    public int? GetLastExitCode(Guid workItemId)
    {
        if (!_handles.TryGetValue(workItemId, out var handle))
        {
            return null;
        }

        return handle.Session?.ExitCode ?? TryGetExitCode(handle.Process);
    }

    /// <summary>Aktualisiert LastHeartbeatUtc der Aufgabe (für externe Nutzung durch AufgabeService).</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    public void UpdateHeartbeat(Guid workItemId)
    {
        if (_handles.TryGetValue(workItemId, out var handle))
        {
            handle.LastHeartbeat = DateTimeOffset.UtcNow;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _isDisposed = true;

        foreach (var handle in _handles.Values)
        {
            try
            {
                if (!handle.Process.HasExited)
                {
                    handle.Process.Kill(entireProcessTree: true);
                }

                DisposeSessionResourcesAsync(handle).GetAwaiter().GetResult();
                handle.Process.Dispose();
            }
            catch (Exception)
            {
            }
        }

        _handles.Clear();
        _startLock.Dispose();
    }

    /// <summary>Liest die zuletzt persistierte ACP-Session-ID einer Aufgabe. Lese- oder
    /// Datenbankfehler dürfen einen CLI-Start niemals blockieren — im Fehlerfall wird ohne
    /// Fortsetzungs-ID gestartet (frische session/new).</summary>
    private async Task<string?> LoadPersistedAcpSessionIdAsync(Guid workItemId, CancellationToken ct)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            return await db.WorkItems
                .Where(x => x.Id == workItemId)
                .Select(x => x.AcpSessionId)
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Persistierte ACP-Session-ID für Aufgabe {AufgabeId} konnte nicht gelesen werden; die Sitzung wird ohne Fortsetzung gestartet.", workItemId);
            return null;
        }
    }

    /// <summary>Persistiert die aktuelle ACP-Session-ID einer Aufgabe für die Fortsetzung nach
    /// einem Anwendungsneustart. Schreibfehler sind nicht kritisch: Der In-Memory-Eintrag bleibt
    /// für die laufende Anwendung wirksam, lediglich der Restart-Fallback entfällt dann.</summary>
    private async Task PersistAcpSessionIdAsync(Guid workItemId, string sessionId)
    {
        if (_isDisposed)
            return;

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            await db.WorkItems
                .Where(x => x.Id == workItemId && x.AcpSessionId != sessionId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.AcpSessionId, sessionId))
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ACP-Session-ID für Aufgabe {AufgabeId} konnte nicht persistiert werden.", workItemId);
        }
    }

    private async Task PersistFailureAsync(Guid workItemId, int? exitCode, string? failureMessage = null)
    {
        if (_isDisposed)
        {
            _logger.LogWarning(
                "Status nach Fehler für Aufgabe {AufgabeId} nicht persistiert, da der Dienst bereits beendet wird.",
                workItemId);
            return;
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();

            if (_isDisposed)
            {
                _logger.LogWarning(
                    "Status nach Fehler für Aufgabe {AufgabeId} nicht persistiert, da der Dienst bereits beendet wird.",
                    workItemId);
                return;
            }

            var logService = scope.ServiceProvider.GetRequiredService<LogService>();
            var message = failureMessage is not null
                ? $"CLI-Sitzung konnte nicht gestartet werden: {failureMessage.TrimEnd('.')}. Aufgabe bleibt im Status Gestartet — CLI-Start kann erneut versucht werden."
                : exitCode is not null and not 0
                    ? $"CLI-Prozess mit Fehler beendet (ExitCode: {exitCode.Value}). Aufgabe bleibt im Status Gestartet — CLI-Start kann erneut versucht werden."
                    : "Terminal-Session mit einem Laufzeitfehler beendet. Aufgabe bleibt im Status Gestartet — CLI-Start kann erneut versucht werden.";
            await logService.AddEntryAsync(
                workItemId,
                LogEntryType.SystemMessage,
                message).ConfigureAwait(false);

            _logger.LogInformation("Aufgabe {AufgabeId}: CLI-Prozess mit Fehler beendet (ExitCode: {ExitCode}), Status bleibt unverändert.", workItemId, exitCode);
        }
        catch (ObjectDisposedException ex)
        {
            _logger.LogWarning(
                ex,
                "Status nach Fehler für Aufgabe {AufgabeId} konnte nicht persistiert werden, da der ServiceProvider während des Shutdowns bereits disposed wurde.",
                workItemId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Persistieren des Beendet-Status für Aufgabe {AufgabeId}.", workItemId);
        }
    }

    /// <summary>
    /// Gemeinsame Behandlung des <see cref="Process.Exited"/>-Events für klassischen und ConPTY-Start:
    /// Ermittelt Exit-Code und Status, persistiert Fehler bei Bedarf und löst <see cref="CliProcessStatusChanged"/> aus.
    /// </summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <param name="process">Der beendete Prozess.</param>
    /// <param name="handle">Das zugehörige <see cref="CliProcessHandle"/>.</param>
    /// <param name="logContext">Bezeichnung des Start-Modus für die Log-Ausgabe (z. B. "Standard" oder "ConPTY").</param>
    /// <param name="preCleanupAsync">Optionale zusätzliche Aufräumlogik (z. B. Drain und Dispose der Session), die nach der Handle-Entfernung, aber vor der Statusermittlung ausgeführt wird.</param>
    private async Task HandleProcessExitedAsync(Guid workItemId, Process process, CliProcessHandle handle, string logContext, Func<Task>? preCleanupAsync = null)
    {
        await HandleExitedCoreAsync(workItemId, handle, TryGetExitCode(process), logContext, preCleanupAsync).ConfigureAwait(false);
    }

    /// <summary>Behandelt das <see cref="ICliSession.Exited"/>-Ereignis einer Terminal-Session:
    /// Exit-Code kommt aus <see cref="TerminalSessionExitedEventArgs"/>, die Session-Ressourcen werden
    /// über <see cref="DisposeSessionResourcesAsync"/> aufgeräumt.</summary>
    /// <param name="workItemId">ID der Aufgabe.</param>
    /// <param name="handle">Das zugehörige <see cref="CliProcessHandle"/>.</param>
    /// <param name="exitCode">Der ermittelte Exit-Code, oder <c>null</c>, wenn keiner bekannt ist.</param>
    /// <param name="logContext">Bezeichnung des Kontexts für die Log-Ausgabe (z. B. "Terminal").</param>
    /// <param name="isErrorEnd"><c>true</c>, wenn das Ende auf einem fatalen
    /// Laufzeitfehler der Session beruht (<see cref="ICliSession.Failed"/>) — dann wird auch ohne
    /// bekannten Exit-Code der Status <see cref="CliProcessStatus.Error"/> gemeldet.</param>
    private async Task HandleSessionEndedAsync(Guid workItemId, CliProcessHandle handle, int? exitCode, string logContext, bool isErrorEnd = false)
    {
        await HandleExitedCoreAsync(workItemId, handle, exitCode, logContext, () => DisposeSessionResourcesAsync(handle), isErrorEnd).ConfigureAwait(false);
    }

    /// <summary>Behandelt das <see cref="ICliSession.Failed"/>-Ereignis einer Terminal-Session:
    /// ein fataler Laufzeitfehler wird wie ein Exit mit Fehlercode behandelt (Status
    /// <see cref="CliProcessStatus.Error"/> inkl. Fehler-Protokolleintrag; ein bekannt gewordener
    /// Exit-Code wird dabei mitgeführt).</summary>
    private async Task HandleSessionFailedAsync(Guid workItemId, CliProcessHandle handle, TerminalSessionFailedEventArgs args)
    {
        _logger.LogError(args.Error, "Terminal-Session für Aufgabe {AufgabeId} fehlgeschlagen (Phase: {Phase}).", workItemId, args.Phase);
        await HandleSessionEndedAsync(workItemId, handle, handle.Session?.ExitCode ?? TryGetExitCode(handle.Process), "Terminal-Fehler", isErrorEnd: true).ConfigureAwait(false);
    }

    private async Task HandleExitedCoreAsync(Guid workItemId, CliProcessHandle handle, int? exitCode, string logContext, Func<Task>? preCleanupAsync, bool isErrorEnd = false)
    {
        try
        {
            // TryRemove ist atomar: gibt false zurück, wenn der Prozess bereits über den
            // HasExited-Check nach dem Start bereinigt wurde. So wird jede Aktion genau einmal ausgeführt.
            if (!_handles.TryRemove(workItemId, out var removedHandle))
            {
                return;
            }

            // Falls zwischen Prozess-Start und Exited-Event ein neuer Prozess für dieselbe Aufgabe
            // gestartet wurde (z. B. Plugin-Wechsel), wurde der neue Handle entfernt. Diesen wieder
            // einsetzen und den alten Exit-Event ignorieren.
            if (!ReferenceEquals(removedHandle, handle))
            {
                _handles.TryAdd(workItemId, removedHandle);
                return;
            }

            if (preCleanupAsync is not null)
                await preCleanupAsync().ConfigureAwait(false);

            _logger.LogInformation(
                "CLI-Prozess ({LogKontext}) für Aufgabe {AufgabeId} beendet (ExitCode: {ExitCode}).",
                logContext,
                workItemId,
                exitCode);

            RaiseRunningCountChanged();

            CliProcessStatus status;
            if (handle.IntentionallyStopped)
            {
                status = CliProcessStatus.Stopped;
            }
            else if (isErrorEnd || (exitCode.HasValue && exitCode.Value != 0))
            {
                status = CliProcessStatus.Error;
                PersistFailureAsync(workItemId, exitCode).SafeFireAndForget(_logger, "AiExecutionService.PersistFailureAsync");
            }
            else
            {
                status = CliProcessStatus.Stopped;
            }

            await PersistExecutionFinishedAsync(workItemId).ConfigureAwait(false);
            CliProcessStatusChanged?.Invoke(workItemId, status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler im Exited-Handler ({LogKontext}) für Aufgabe {AufgabeId}.", logContext, workItemId);
        }
    }

    private async Task PersistExecutionFinishedAsync(Guid workItemId)
    {
        if (_isDisposed)
        {
            _logger.LogWarning(
                "Ausführungsstatus für Aufgabe {AufgabeId} nicht persistiert, da der Dienst bereits beendet wird.",
                workItemId);
            return;
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();

            if (_isDisposed)
            {
                _logger.LogWarning(
                    "Ausführungsstatus für Aufgabe {AufgabeId} nicht persistiert, da der Dienst bereits beendet wird.",
                    workItemId);
                return;
            }

            var workItemService = scope.ServiceProvider.GetRequiredService<WorkItemService>();
            await workItemService.EndActiveRunAsync(workItemId).ConfigureAwait(false);
        }
        catch (ObjectDisposedException ex)
        {
            _logger.LogDebug(
                ex,
                "Ausführungsstatus für Aufgabe {AufgabeId} konnte nicht persistiert werden, da der ServiceProvider bereits disposed wurde.",
                workItemId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fehler beim Persistieren des beendeten Ausführungsstatus für Aufgabe {AufgabeId}.", workItemId);
        }
    }

    private void RaiseRunningCountChanged()
    {
        int previous;
        int current;
        lock (_runningCountLock)
        {
            previous = _previousRunningCount;
            current = GetRunningCount();
            _previousRunningCount = current;
        }

        RunningCountChanged?.Invoke(previous, current);
    }

    private int _previousRunningCount;
    private readonly object _runningCountLock = new();

    /// <summary>
    /// Ermittelt den Exit-Code eines beendeten Prozesses (nur klassischer Pipe-Start ohne Session —
    /// beim Terminal-Session-Pfad kommt der Code aus <see cref="TerminalSessionExitedEventArgs"/>).
    /// </summary>
    /// <param name="process">Der Prozess, dessen Exit-Code ermittelt werden soll.</param>
    /// <returns>Der Exit-Code, oder <c>null</c> wenn der Prozess noch läuft oder nicht ermittelbar ist.</returns>
    private int? TryGetExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : null;
        }
        catch (Exception ex)
        {
            // Bewusst geloggt statt stillschweigend verschluckt: Ein via Process.GetProcessById()
            // erzeugtes Process-Objekt kann hier InvalidOperationException ("No process is
            // associated with this object") werfen, wenn die PID zwischenzeitlich einem anderen
            // (bereits beendeten) Prozess zugeordnet wurde. Das vorherige "return null" verschleierte
            // diese Fehlerursache und liess einen echten Exit-Code faelschlich wie einen legitimen
            // "kein Exit-Code" (null) aussehen.
            _logger.LogWarning(ex, "Exit-Code für CLI-Prozess konnte nicht ermittelt werden.");
            return null;
        }
    }

    private static async Task<bool> WaitForExitAsync(Process process, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Das lokale CancelAfter ist der erwartete Timeout. Eine Cancellation des Aufrufers ist
            // dagegen kein Timeout und muss propagieren, damit sie nicht denselben Kill-Pfad auslöst.
            return false;
        }
    }

    /// <summary>
    /// Beendet die Session-Ressourcen eines Handles kontrolliert: erst auf den Leseschleifen-Drain
    /// warten (Tail-Output landet noch in der Protokoll-Senke), dann die Session und zuletzt die
    /// Output-Senke abschließen. Das native Prozess-Handle liegt in der Session und wird von deren
    /// <see cref="IDisposable.Dispose"/> geschlossen.
    /// </summary>
    /// <param name="handle">Das Handle, dessen Session-Ressourcen bereinigt werden sollen.</param>
    private async Task DisposeSessionResourcesAsync(CliProcessHandle handle)
    {
        if (handle.ScmPromptSession is IDisposable adapter)
            adapter.Dispose();
        if (handle.Session is ITerminalSession terminalSession)
            await terminalSession.DrainOutputAsync(ConPtyOutputDrainTimeout).ConfigureAwait(false);

        handle.Session?.Dispose();

        if (handle.OutputSink is not null)
            await handle.OutputSink.CompleteAsync(CliOutputWriterDrainTimeout).ConfigureAwait(false);
    }

}

/// <summary>Handle auf einen laufenden CLI-Prozess.</summary>
public sealed class CliProcessHandle
{
    /// <summary>Neue Identität für jeden tatsächlich erzeugten Prozess; unabhängig vom Aufgabenstatus.</summary>
    public Guid CliRunId { get; } = Guid.NewGuid();

    /// <summary>SCM-Vertrag des tatsächlichen interaktiven Starts.</summary>
    public IScmPromptSessionAdapter? ScmPromptSession { get; set; }
    /// <summary>Aufgaben-ID zu der dieser Prozess gehört.</summary>
    public Guid WorkItemId { get; }

    /// <summary>Der verwaltete Prozess.</summary>
    public Process Process { get; }

    /// <summary>Zeitstempel des letzten Heartbeats.</summary>
    public DateTimeOffset LastHeartbeat { get; set; } = DateTimeOffset.UtcNow;

    private volatile bool _intentionallyStopped;

    /// <summary>Gibt an, ob der Prozess absichtlich durch <see cref="AiExecutionService.StopCliAsync"/> beendet wurde.</summary>
    public bool IntentionallyStopped
    {
        get => _intentionallyStopped;
        set => _intentionallyStopped = value;
    }

    /// <summary>Die zugehörige <see cref="ICliSession"/> (Konsolen- oder ACP-Modus), oder null bei klassischem Start.</summary>
    public ICliSession? Session { get; set; }

    /// <summary>Optionale Senke fuer Terminal-Ausgabe, die beim Aufraeumen abgeschlossen wird.</summary>
    public ITerminalOutputSink? OutputSink { get; set; }

    /// <summary>Erstellt ein neues Handle.</summary>
    /// <param name="workItemId">ID der zugehörigen Aufgabe.</param>
    /// <param name="process">Der verwaltete Prozess.</param>
    public CliProcessHandle(Guid workItemId, Process process)
    {
        WorkItemId = workItemId;
        Process = process;
    }
}

/// <summary>Status eines CLI-Prozesses.</summary>
public enum CliProcessStatus
{
    /// <summary>Prozess läuft.</summary>
    Started,
    /// <summary>Prozess wurde gestoppt.</summary>
    Stopped,
    /// <summary>Prozess ist mit einem Fehler beendet.</summary>
    Error
}
