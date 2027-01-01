using Microsoft.Extensions.Logging;

namespace Softwareschmiede.Application.Services;

/// <summary>Zeitliche Wiederanstoß- und Quarantäne-Aufsicht der Orchestrierung. Die Komponente
/// besitzt keine Fachdaten und erzeugt keine Hosts selbst; sie ruft ausschließlich den vom Manager
/// injizierten idempotenten pending-Rescan erneut auf. Dadurch sind Retry-Begrenzung, parallele
/// Requeue-Verhinderung und Reaper-Nachweisführung von der eigentlichen Host-/Persistenzorchestrierung
/// getrennt und isoliert testbar.</summary>
internal sealed class ProjectOrchestrationRecoverySupervisor
{
    private readonly ProjectOrchestrationPluginSwitchCoordinator _pluginSwitch;
    private readonly CancellationTokenSource _lifetimeCancellation;
    private readonly ILogger _logger;
    private readonly Func<CancellationToken, IReadOnlySet<Guid>?, bool, Task<int>> _runPendingWorkRescan;
    private readonly SmartOrchestrationRuntimeStatus? _runtimeStatus;
    private readonly Func<IReadOnlyList<Guid>, CancellationToken, Task<IReadOnlyList<string>>>? _quarantineProjectNameResolver;
    private int _quarantineReaperActive;
    private int _recoveryRequeueActive;

    internal ProjectOrchestrationRecoverySupervisor(
        ProjectOrchestrationPluginSwitchCoordinator pluginSwitch,
        CancellationTokenSource lifetimeCancellation,
        ILogger logger,
        Func<CancellationToken, IReadOnlySet<Guid>?, bool, Task<int>> runPendingWorkRescan,
        SmartOrchestrationRuntimeStatus? runtimeStatus = null,
        Func<IReadOnlyList<Guid>, CancellationToken, Task<IReadOnlyList<string>>>? quarantineProjectNameResolver = null)
    {
        _pluginSwitch = pluginSwitch;
        _lifetimeCancellation = lifetimeCancellation;
        _logger = logger;
        _runPendingWorkRescan = runPendingWorkRescan;
        _runtimeStatus = runtimeStatus;
        _quarantineProjectNameResolver = quarantineProjectNameResolver;
    }

    /// <summary>Spiegelt den Quarantänezustand in die sichtbare Laufzeitdiagnose: Bestehende
    /// Quarantänen werden als verständlicher projektbezogener Laufzeitzustand gemeldet, ihre
    /// vollständige Aufhebung löscht ausschließlich diesen unabhängigen Zustand wieder. Die
    /// Meldung benennt die betroffenen Projekte namentlich, damit die Anwenderin die Stelle in
    /// der Projektansicht unmittelbar findet; kann der Name nicht aufgelöst werden, bleibt die
    /// Nennung bei der Anzahl statt die Meldung ganz zu unterdrücken.</summary>
    internal async Task ReportQuarantineRuntimeStateAsync()
    {
        if (_runtimeStatus is null)
            return;
        var quarantined = _pluginSwitch.GetQuarantinedProjects();
        if (quarantined.Count == 0)
        {
            _runtimeStatus.ClearQuarantine();
            return;
        }
        var projectNames = Array.Empty<string>();
        if (_quarantineProjectNameResolver is not null)
        {
            try
            {
                projectNames = (await _quarantineProjectNameResolver(
                        quarantined.Select(x => x.ProjectId).ToArray(), _lifetimeCancellation.Token).ConfigureAwait(false))
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .ToArray();
            }
            catch (Exception ex)
            {
                // Die Namensauflösung ist reine Anzeigequalität: Ihr Fehlschlag darf die
                // Quarantänemeldung niemals ganz unterdrücken — die Anzahlmeldung bleibt.
                _logger.LogDebug(ex, "Die Projektnamen der Quarantänediagnose konnten nicht aufgelöst werden; die Meldung beschränkt sich auf die Anzahl.");
            }
        }
        var projectPart = projectNames.Length == 0
            ? quarantined.Count == 1 ? "ein Projekt" : quarantined.Count + " Projekte"
            : quarantined.Count == 1
                ? $"das Projekt „{projectNames[0]}“"
                : $"die Projekte „{string.Join("“, „", projectNames)}“";
        _runtimeStatus.ReportQuarantine(
            $"Für {projectPart} steht der Nachweis aus, dass eine frühere Orchestrierungs-Session vollständig beendet wurde. "
            + $"{(quarantined.Count == 1 ? "Das betroffene Projekt ist" : "Die betroffenen Projekte sind")} vorübergehend von der Orchestrierung ausgeschlossen (Quarantäne). Der Nachweis wird im Hintergrund automatisch wiederholt; ein Pluginwechsel ist erst nach der Aufhebung wieder möglich.",
            DateTimeOffset.UtcNow);
    }

    /// <summary>Begrenzter, nicht paralleler Recovery-Wiederanstoß nach einem transienten
    /// Fehler des Commit-/Rollback-Rescans. Der durable Stand bleibt führend; der Requeue läuft
    /// unter dem Manager-Lebenszyklustoken und erzeugt niemals eine zweite parallele Retry-Phase.</summary>
    internal void SchedulePendingWorkRecoveryRequeue(string reason)
    {
        if (Interlocked.CompareExchange(ref _recoveryRequeueActive, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                const int maxAttempts = 5;
                for (var attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500), _lifetimeCancellation.Token).ConfigureAwait(false);
                    try
                    {
                        var unproven = _pluginSwitch.GetUnprovenTerminationProjectIds();
                        var resumed = await _runPendingWorkRescan(_lifetimeCancellation.Token, unproven, false).ConfigureAwait(false);
                        _logger.LogInformation("Der Recovery-Wiederanstoß nach {Grund} war im Versuch {Versuch} erfolgreich und hat {Anzahl} Projekte erneut angestoßen.", reason, attempt, resumed);
                        return;
                    }
                    catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Der Recovery-Wiederanstoß nach {Grund} ist im Versuch {Versuch} erneut fehlgeschlagen.", reason, attempt);
                    }
                }

                _logger.LogError("Der Recovery-Wiederanstoß nach {Grund} bleibt nach {Versuche} Versuchen ohne Erfolg; durable pending Arbeit bleibt erhalten, aber der Zustand ist als offener Laufzeitfehler im Protokoll sichtbar.", reason, maxAttempts);
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
            }
            finally
            {
                Interlocked.Exchange(ref _recoveryRequeueActive, 0);
            }
        }, CancellationToken.None);
    }

    /// <summary>Hintergrund-Reaper der Quarantäne: Er prüft nur im stabilen Zustand, ob ein
    /// zunächst unaufgelöster Alt-Host inzwischen nachweisbar beendet ist. Dabei liest er nicht
    /// nur den einmal eingefrorenen Nachweis: Für fällige Einträge wiederholt er die getrennten
    /// Nachweise aktiv und mit exponentiellem Backoff — das Prozessende wird dynamisch anhand der
    /// beim Teardown behaltenen nicht-geheimen Referenzen nachträglich erkannt, der idempotente
    /// MCP-Tokenwiderruf wird nach transienten Fehlern erneut ausgeführt. Ein transienter
    /// Teardown-/Widerrufsfehler ist dadurch nicht mehr terminal. Erst bei vollständigem Nachweis
    /// wird die projektbezogene Startsperre aufgehoben und durable pending Arbeit erneut angestoßen.</summary>
    internal void EnsureQuarantineReaper()
    {
        if (!_pluginSwitch.HasQuarantinedProjects)
            return;
        if (Interlocked.CompareExchange(ref _quarantineReaperActive, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                while (!_lifetimeCancellation.IsCancellationRequested && _pluginSwitch.HasQuarantinedProjects)
                {
                    if (_pluginSwitch.IsInProgress)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(250), _lifetimeCancellation.Token).ConfigureAwait(false);
                        continue;
                    }

                    await ReportQuarantineRuntimeStateAsync().ConfigureAwait(false);
                    await RetryQuarantineEvidenceAsync().ConfigureAwait(false);

                    var released = _pluginSwitch.ReleaseProvenTerminations();
                    if (released.Count > 0)
                    {
                        foreach (var release in released)
                        {
                            _logger.LogWarning("Die Quarantäne für Projekt {ProjektId} wurde aufgehoben: Der zuvor unaufgelöste Alt-Host (ursprünglicher Ausgang '{Ausgang}') endete nachträglich nachweisbar; durable pending Arbeit wird kontrolliert erneut angestoßen.",
                                release.ProjectId, release.Outcome);
                        }

                        try
                        {
                            await _runPendingWorkRescan(_lifetimeCancellation.Token, null, false).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
                        {
                            return;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Der pending-Wiederanstoß nach der Quarantäne-Aufhebung ist fehlgeschlagen; der durable Stand bleibt erhalten.");
                        }
                        continue;
                    }

                    await Task.Delay(TimeSpan.FromMilliseconds(250), _lifetimeCancellation.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
            }
            finally
            {
                Interlocked.Exchange(ref _quarantineReaperActive, 0);
                if (!_lifetimeCancellation.IsCancellationRequested && _pluginSwitch.HasQuarantinedProjects)
                {
                    EnsureQuarantineReaper();
                }
                else
                {
                    // Die letzte Quarantäne ist aufgehoben (oder der Manager endet): Die sichtbare
                    // Quarantänediagnose wird gelöscht, ohne fremde Pull-/Verbindungszustände anzutasten.
                    try
                    {
                        await ReportQuarantineRuntimeStateAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        // Der abschließende Diagnose-Abgleich darf die Reaper-Beendigung selbst
                        // niemals stören — insbesondere nicht bei bereits angefordertem Shutdown.
                        _logger.LogDebug(ex, "Der abschließende Quarantäne-Diagnoseabgleich des Reapers ist fehlgeschlagen.");
                    }
                }
            }
        }, CancellationToken.None);
    }

    /// <summary>Wiederholt die getrennten Teardown-Nachweise aller fälligen quarantänierten Hosts
    /// genau einmal je Backoff-Fenster. Der Retry-Zähler wird bereits vor dem Versuch verbucht,
    /// damit auch ein hängender oder erneut fehlschlagender Nachweis das exponentielle Backoff
    /// vorantreibt und der Reaper-Takt den transienten Fehlerpfad niemals hämmert. Einzelne
    /// Nachweisfehler werden protokolliert und verzögern lediglich den nächsten Versuch.</summary>
    private async Task RetryQuarantineEvidenceAsync()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var quarantined in _pluginSwitch.GetQuarantinedEntries())
        {
            if (_lifetimeCancellation.IsCancellationRequested)
                return;
            // Bereits zuverlässig nachgewiesene oder noch nicht fällige Einträge werden übersprungen;
            // die Freigabe selbst bleibt dem anschließenden ReleaseProvenTerminations vorbehalten.
            if (quarantined.Entry.Host.PluginSwitchTeardownEvidence?.IsReliable == true
                || quarantined.NextEvidenceRetryUtc > now)
            {
                continue;
            }

            _pluginSwitch.RecordEvidenceRetry(quarantined.ProjectId);
            try
            {
                await quarantined.Entry.Host.RetryTeardownEvidenceAsync(_lifetimeCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Die nachträgliche Nachweis-Wiederholung für das quarantänierte Projekt {ProjektId} ist fehlgeschlagen; der nächste Versuch folgt nach dem Backoff.", quarantined.ProjectId);
            }
        }
    }
}
