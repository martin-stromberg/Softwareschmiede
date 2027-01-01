using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Automatische Retention der appseitigen Orchestrierungsdaten. Der Dienst erzwingt
/// die verbindlichen v1-Defaults: Audit 90 Tage, abgeschlossene projektbezogene Ereignisse samt
/// Rohpayloads 30 Tage nach Verarbeitungsabschluss und verwaiste <c>COPILOT_HOME</c>-
/// Sessionverzeichnisse spätestens 7 Tage nach ihrer letzten Änderung. Offene Ereignisse,
/// aktive Hosts und Verzeichnisse mit persistierter SessionId werden niemals entfernt.</summary>
public sealed class OrchestrationRetentionService : BackgroundService
{
    /// <summary>Verbindliche v1-Default-Retention des Orchestrierungs-Audits.</summary>
    public static readonly TimeSpan AuditRetention = TimeSpan.FromDays(90);

    /// <summary>Verbindliche v1-Default-Retention abgeschlossener projektbezogener Ereignisse.</summary>
    public static readonly TimeSpan CompletedEventRetention = TimeSpan.FromDays(30);

    /// <summary>Verbindliche v1-Default-Retention verwaister Sessiondaten.</summary>
    public static readonly TimeSpan OrphanedSessionRetention = TimeSpan.FromDays(7);

    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DefaultPollingInterval = TimeSpan.FromHours(6);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeSpan _pollingInterval;
    private readonly ProjectOrchestrationSessionManager _sessionManager;
    private readonly ILogger<OrchestrationRetentionService> _logger;
    private readonly string _sessionRootBase;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Retention-Dienst.</summary>
    /// <param name="scopeFactory">Scope-Fabrik für die scoped Persistenzdienste.</param>
    /// <param name="sessionManager">Laufzeitverwaltung aktiver Orchestrierungs-Hosts.</param>
    /// <param name="timeProvider">Zeitquelle.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="sessionRootBase">Optional abweichendes Sessionwurzelverzeichnis für Tests.</param>
    /// <param name="pollingInterval">Optional abweichendes Prüfintervall für Tests.</param>
    public OrchestrationRetentionService(
        IServiceScopeFactory scopeFactory,
        ProjectOrchestrationSessionManager sessionManager,
        TimeProvider timeProvider,
        ILogger<OrchestrationRetentionService> logger,
        string? sessionRootBase = null,
        TimeSpan? pollingInterval = null)
    {
        _scopeFactory = scopeFactory;
        _pollingInterval = pollingInterval ?? DefaultPollingInterval;
        _sessionManager = sessionManager;
        _timeProvider = timeProvider;
        _logger = logger;
        _sessionRootBase = sessionRootBase ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Softwareschmiede", "orchestration-sessions");
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Die WPF-Startsequenz migriert die Datenbank erst nach dem Start der HostedServices.
            // Die kurze Startverzögerung verhindert daher einen fehlerhaften Erstlauf gegen ein
            // noch nicht migriertes Schema; danach wird die Frist regelmäßig erzwungen.
            await Task.Delay(InitialDelay, _timeProvider, stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Die Orchestrierungs-Retention ist fehlgeschlagen.");
                }

                await Task.Delay(_pollingInterval, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Führt einen einzelnen Retention-Durchlauf aus (testbar). Die drei Datenarten
    /// sind fehlerisoliert: Eine Störung in einer Kategorie blockiert weder die übrigen
    /// Retention-Pfade noch den nächsten periodischen Lauf.</summary>
    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        var now = _timeProvider.GetUtcNow();
        var auditRemoved = await TryCleanupAuditAsync(now, ct).ConfigureAwait(false);
        var eventsRemoved = await TryCleanupCompletedEventsAsync(now, ct).ConfigureAwait(false);
        var sessionsRemoved = 0;
        try
        {
            sessionsRemoved = CleanupOrphanedSessionDirectories(now);
        }
        catch (Exception ex)
        {
            // Die Sessiondaten-Retention bleibt bewusst fehlerisoliert: Eine vorübergehende
            // Persistenz- oder Dateisystemstörung darf weder die anderen Retention-Pfade noch
            // den nächsten periodischen Lauf blockieren. Im Zweifel wird nichts gelöscht.
            _logger.LogError(ex, "Die Retention-Bereinigung verwaister Orchestrierungs-Sessionverzeichnisse ist fehlgeschlagen.");
        }

        if (auditRemoved > 0 || eventsRemoved > 0 || sessionsRemoved > 0)
        {
            _logger.LogInformation(
                "Orchestrierungs-Retention: {AuditAnzahl} Audit-Einträge, {EreignisAnzahl} abgeschlossene Ereignisse und {SessionAnzahl} verwaiste Sessionverzeichnisse entfernt.",
                auditRemoved, eventsRemoved, sessionsRemoved);
        }
    }

    private async Task<int> TryCleanupAuditAsync(DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            return await db.ProjectOrchestrationAuditEntries
                .Where(x => x.TimestampUtc < now.Subtract(AuditRetention))
                .ExecuteDeleteAsync(ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Die Retention-Bereinigung des Orchestrierungs-Audits ist fehlgeschlagen.");
            return 0;
        }
    }

    private async Task<int> TryCleanupCompletedEventsAsync(DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
            var eventCutoff = now.Subtract(CompletedEventRetention);
            var projectIds = await db.ProjectOrchestrationEvents.AsNoTracking()
                .Where(x => x.Status == ProjectOrchestrationEventStatus.Completed
                            && x.CompletedUtc < eventCutoff)
                .Select(x => x.ProjectId)
                .Distinct()
                .ToListAsync(ct)
                .ConfigureAwait(false);
            var removed = 0;
            foreach (var projectId in projectIds)
            {
                try
                {
                    removed += await store.DeleteCompletedBeforeAsync(projectId, eventCutoff, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Die Retention abgeschlossener Orchestrierungsereignisse für Projekt {ProjektId} ist fehlgeschlagen.", projectId);
                }
            }

            return removed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Die Retention-Bereinigung abgeschlossener Orchestrierungsereignisse ist fehlgeschlagen.");
            return 0;
        }
    }

    private int CleanupOrphanedSessionDirectories(DateTimeOffset now)
    {
        if (!Directory.Exists(_sessionRootBase))
        {
            return 0;
        }

        var removed = 0;
        foreach (var directory in Directory.EnumerateDirectories(_sessionRootBase))
        {
            try
            {
                if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out var projectId))
                {
                    continue;
                }

                if (!IsOrphaned(projectId) || !IsInactiveForRetention(directory, now))
                {
                    continue;
                }

                Directory.Delete(directory, recursive: true);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Das verwaiste Orchestrierungs-Sessionverzeichnis {Verzeichnis} konnte nicht entfernt werden.", directory);
            }
        }

        return removed;
    }

    private bool IsOrphaned(Guid projectId)
    {
        if (_sessionManager.GetRuntimeSnapshot(projectId) is not null)
        {
            return false;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var persistedSessionId = db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationSessionId)
            .FirstOrDefault();
        return persistedSessionId is null;
    }

    private bool IsInactiveForRetention(string directory, DateTimeOffset now)
    {
        var lastWriteUtc = GetLastWriteTimeUtc(directory);
        return lastWriteUtc is null || now - lastWriteUtc.Value >= OrphanedSessionRetention;
    }

    /// <summary>Ermittelt den jüngsten Änderungszeitpunkt eines Sessionverzeichnisses inklusive
    /// aller enthaltenen Dateien/Unterverzeichnisse. Fehlerhafte oder verschwindende Einträge
    /// werden übersprungen; ein nicht mehr lesbares Wurzelverzeichnis gilt als verwaist.</summary>
    internal static DateTimeOffset? GetLastWriteTimeUtc(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return null;
            }

            var newest = new DateTimeOffset(Directory.GetLastWriteTimeUtc(directory), TimeSpan.Zero);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var writeTime = File.GetLastWriteTimeUtc(entry);
                    var value = new DateTimeOffset(writeTime, TimeSpan.Zero);
                    if (value > newest)
                    {
                        newest = value;
                    }
                }
                catch (Exception) when (Directory.Exists(directory))
                {
                    // Einzelne transient verschwindende Einträge dürfen die Altersbestimmung nicht verklemmen.
                }
            }

            return newest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
