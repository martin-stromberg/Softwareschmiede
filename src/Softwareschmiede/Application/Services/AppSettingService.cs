using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services.Updates;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>
/// Generischer Service zum Lesen und Schreiben von Anwendungseinstellungen (Key-Value-Paare).
/// </summary>
public sealed class AppSettingService
{
    /// <summary>Schlüssel für die X-Koordinate des Hauptfensters.</summary>
    public const string WindowPositionXKey = "window.position.x";

    /// <summary>Schlüssel für die Y-Koordinate des Hauptfensters.</summary>
    public const string WindowPositionYKey = "window.position.y";

    /// <summary>Schlüssel für die Breite des Hauptfensters.</summary>
    public const string WindowWidthKey = "window.size.width";

    /// <summary>Schlüssel für die Höhe des Hauptfensters.</summary>
    public const string WindowHeightKey = "window.size.height";

    /// <summary>Schlüssel für den Dark-Mode-Status.</summary>
    public const string DesignModeKey = "ui.designmode.name";

    /// <summary>Schlüssel für das Standard-KI-Plugin.</summary>
    public const string DefaultAiPluginKey = "ki.plugin.default";

    /// <summary>Schlüssel für das Standard-SCM-Plugin.</summary>
    public const string DefaultScmPluginKey = "scm.plugin.default";

    /// <summary>Schlüssel für das Log-Level.</summary>
    public const string LogLevelKey = "logging.level";

    /// <summary>Schlüssel für die Prioritäts-Reihenfolge der IDE-Plugins (kommagetrennte Liste von Plugin-Prefixen).</summary>
    public const string IdePluginOrderKey = "plugins.ide.order";

    /// <summary>Schlüssel für den Laufzeit-Schalter "SCM-Ereignisüberwachung aktiviert".</summary>
    public const string ScmMonitoringEnabledKey = "scm.monitoring.enabled";

    /// <summary>Schlüssel für den globalen Schalter der Issue-Aufbereitung (Erkennung neu angelegter Issues und interner Aufbereitungsauftrag).</summary>
    public const string ScmIssuePreparationEnabledKey = "scm.issueaufbereitung.enabled";

    /// <summary>Schlüssel für den Plugin-Prefix, mit dem die Issue-Aufbereitung ausgeführt werden soll; leer bedeutet Fallback auf das globale Standard-Plugin.</summary>
    public const string ScmIssuePreparationPluginKey = "scm.issueaufbereitung.plugin";

    /// <summary>Schlüssel für den Schalter, ob die Issue-Aufbereitung ihre Analyse als Issue-Kommentar dokumentieren soll.</summary>
    public const string ScmIssuePreparationCommentEnabledKey = "scm.issueaufbereitung.comment.enabled";

    /// <summary>Schlüssel für das konfigurierbare SCM-Trigger-Keyword.</summary>
    public const string ScmTriggerKeywordKey = "scm.trigger.keyword";

    /// <summary>Schlüssel für das konfigurierbare SCM-Verzögerungs-Keyword.</summary>
    public const string ScmDelayKeywordKey = "scm.delay.keyword";

    /// <summary>Schlüssel für den SCM-Prompt-Anhang, der bei jeder Ereignisart angehängt wird.</summary>
    public const string ScmPromptAppendGeneralKey = "scm.prompt.append.general";

    /// <summary>Schlüssel für den SCM-Prompt-Anhang bei Issue-Beschreibungen (neues/geändertes Issue).</summary>
    public const string ScmPromptAppendIssueKey = "scm.prompt.append.issue";

    /// <summary>Schlüssel für den SCM-Prompt-Anhang bei Kommentaren auf Issues.</summary>
    public const string ScmPromptAppendIssueCommentKey = "scm.prompt.append.issuecomment";

    /// <summary>Schlüssel für den SCM-Prompt-Anhang bei Pull-Request-Beschreibungen (neuer/geänderter PR).</summary>
    public const string ScmPromptAppendPullRequestKey = "scm.prompt.append.pr";

    /// <summary>Schlüssel für den SCM-Prompt-Anhang bei Kommentaren und Reviews auf Pull Requests.</summary>
    public const string ScmPromptAppendPullRequestCommentKey = "scm.prompt.append.prcomment";

    /// <summary>Schlüssel für den Laufzeit-Schalter "SCM-Abschlussüberwachung aktiviert".</summary>
    public const string ScmTaskCompletionEnabledKey = "scm.taskcompletion.enabled";

    /// <summary>Schlüssel für die Wartezeit (Minuten) zwischen erkanntem Referenz-Schluss und dem Beenden der Aufgabe.</summary>
    public const string ScmTaskCompletionWaitMinutesKey = "scm.taskcompletion.wait.minutes";

    /// <summary>Standardwert der Abschluss-Wartezeit in Minuten.</summary>
    public const int ScmTaskCompletionDefaultWaitMinutes = 60;

    /// <summary>Schlüssel für den Update-Modus (<see cref="UpdateMode"/>-Wert als Zahl gespeichert).</summary>
    public const string UpdateModeKey = "updates.mode";

    /// <summary>Schlüssel für den Update-Pfad (Kanalselektor; siehe <c>UpdatePathChannelResolver</c>).</summary>
    public const string UpdatePathKey = "updates.pfad";

    /// <summary>Fester EF-Abfragetag der gemeinsamen Update-Einstellungs-Leseabfrage für gezielte Testinterception.</summary>
    public const string UpdateSettingsReadTag = "UpdateSettings.Read";

    /// <summary>Schlüssel für den Anzeigemodus der Aufgabenliste in der Seitenleiste (<c>AufgabenListenModus</c>-Name).</summary>
    public const string ActiveWorkItemsListModeKey = "aktiveaufgaben.listenmodus";

    /// <summary>Schlüssel für den Anzeigemodus der Aufgabenliste im Dashboard (<c>AufgabenListenModus</c>-Name).</summary>
    public const string ActiveWorkItemsListModeDashboardKey = "aktiveaufgaben.listenmodus.dashboard";

    /// <summary>Schlüssel für die zugeklappten Gruppen der Aufgabenliste in der Seitenleiste (JSON-Objekt: Anzeigemodus → Liste der Gruppenschlüssel).</summary>
    public const string ActiveWorkItemsGroupCollapseKey = "aktiveaufgaben.gruppen.zugeklappt";

    /// <summary>Schlüssel für die zugeklappten Gruppen der Aufgabenliste im Dashboard (JSON-Objekt: Anzeigemodus → Liste der Gruppenschlüssel).</summary>
    public const string ActiveWorkItemsGroupCollapseDashboardKey = "aktiveaufgaben.gruppen.zugeklappt.dashboard";

    /// <summary>Schlüssel für den Backmerge-Aktivierungsmodus (<see cref="ScmBackmergeMode"/>-Wert als Zahl gespeichert).</summary>
    public const string ScmBackmergeModeKey = "scm.backmerge.mode";

    /// <summary>Schlüssel für den Prüfmodus der SCM-Abschlussüberwachung (<see cref="ScmTaskCompletionCheckMode"/>-Wert als Zahl gespeichert).</summary>
    public const string ScmTaskCompletionCheckModeKey = "scm.taskcompletion.scope";

    /// <summary>Schlüssel für die automatische Aktivierung von Draft-Backmerge-PRs.</summary>
    public const string ScmBackmergeDraftActivationKey = "scm.backmerge.draft_activation";

    /// <summary>Schlüssel für die Admin-Merge-Fallback-Option des Backmerge-Dienstes.</summary>
    public const string ScmBackmergeAdminMergeKey = "scm.backmerge.admin_merge";

    /// <summary>Schlüssel für den Kontomodus der SCM-Ereignisüberwachung (<see cref="ScmAccountMode"/>-Wert als Zahl gespeichert).</summary>
    public const string ScmAccountModeKey = "scm.monitoring.accountmode";

    /// <summary>Schlüssel für den globalen Verarbeitungsmodus eingehender SCM-Ereignisse
    /// (<see cref="ScmProcessingMode"/>-Wert als Zahl gespeichert). Fehlende Werte bedeuten
    /// bei regulären Installationen die klassische Überwachung.</summary>
    public const string ScmProcessingModeKey = "scm.processing.mode";

    /// <summary>Schlüssel für die ausgewählte Plugin-ID der smarten Orchestrierung.</summary>
    public const string ScmOrchestrationPluginKey = "scm.processing.orchestration.plugin";

    /// <summary>Schlüssel für den globalen UTC-Watermark (Unix-Millisekunden), vor dem der
    /// pull-/timestamp-basierte klassische Weg nach einem smarten Verarbeitungszeitraum nicht
    /// mehr lesen darf.</summary>
    public const string ScmClassicResumeWatermarkUtcKey = "scm.processing.classic.resume-watermark-utc";

    /// <summary>Einzige in v1 zertifizierte Plugin-ID der smarten Orchestrierung.</summary>
    public const string DefaultOrchestrationPluginId = "github-copilot-cli";

    /// <summary>Schlüssel für die interne, noch nicht UI-exponierte Aktivierung der smarten
    /// Orchestrierung (Schritt 6; der öffentliche Modus-Schalter folgt in Schritt 7).
    /// Standard: <see langword="false"/> — der klassische Modus bleibt unverändert.</summary>
    public const string SmartOrchestrationInternalEnabledKey = "scm.orchestration.smart.internal.enabled";

    /// <summary>Schlüssel für den verifizierten Bot-Login der eigenen GitHub-App
    /// (<c>&lt;app-slug&gt;[bot]</c>) als Verifizierungskontext der Absenderprüfung.
    /// Interner, nicht UI-exponierter Wert aus den Installations-/App-Metadaten; leer bedeutet,
    /// dass die Eigene-App-Regel der Absenderprüfung nicht erfüllbar ist (fail-closed).</summary>
    public const string SmartOrchestrationAppBotLoginKey = "scm.orchestration.smart.appbotlogin";

    /// <summary>Schlüssel für den Beobachtungsmodus der SCM-Ereignisse (<see cref="ScmObservationMode"/>-Wert als Zahl gespeichert).</summary>
    public const string ScmObservationModeKey = "scm.observation.mode";

    /// <summary>Schlüsselpräfix für die projektbezogene Backmerge-Freigabe; der vollständige Schlüssel ist <c>plugins.backmerge.project.{projektId}</c>.</summary>
    public const string BackmergeProjectKeyPrefix = "plugins.backmerge.project.";

    /// <summary>Schlüssel für den Schalter "Herunterfahren erzwingen" des automatischen OS-Shutdowns.</summary>
    public const string AutoShutdownForceKey = "autoshutdown.force";

    /// <summary>Schlüssel für die Toleranzzeit (Minuten) des Auto-Shutdown-Countdowns.</summary>
    public const string AutoShutdownToleranceMinutesKey = "autoshutdown.toleranz.minuten";

    /// <summary>Standardwert der Auto-Shutdown-Toleranzzeit in Minuten.</summary>
    public const int AutoShutdownDefaultToleranceMinutes = 5;

    /// <summary>Maximalwert der Auto-Shutdown-Toleranzzeit in Minuten.</summary>
    public const int AutoShutdownMaxToleranceMinutes = 1440;

    /// <summary>Schlüssel für den Opt-in-Schalter der Remote-Übersicht (Status-Relay).</summary>
    public const string RemoteStatusEnabledKey = "status.remote.enabled";

    /// <summary>Schlüssel für die Basis-URL des Status-Servers (Relay-Endpunkt <c>/relay</c> wird angehängt).</summary>
    public const string RemoteStatusUrlKey = "status.remote.url";

    /// <summary>Schlüssel für die persistente Instanz-ID dieser Installation (systemseitig erzeugt, GUID im <c>N</c>-Format).</summary>
    public const string RemoteStatusInstanceIdKey = "status.remote.instanceid";

    /// <summary>Schlüssel für den optionalen Anzeigenamen der Instanz auf der Status-Seite.</summary>
    public const string RemoteStatusInstanceNameKey = "status.remote.instancename";

    /// <summary>Schlüssel für das Snapshot-Push-Intervall der Remote-Übersicht in Sekunden.</summary>
    public const string RemoteStatusSnapshotIntervalSecondsKey = "status.remote.snapshotinterval.seconds";

    /// <summary>Standardwert des Snapshot-Push-Intervalls in Sekunden.</summary>
    public const int RemoteStatusDefaultSnapshotIntervalSeconds = 60;

    /// <summary>Minimalwert des Snapshot-Push-Intervalls in Sekunden.</summary>
    public const int RemoteStatusMinSnapshotIntervalSeconds = 15;

    /// <summary>Maximalwert des Snapshot-Push-Intervalls in Sekunden.</summary>
    public const int RemoteStatusMaxSnapshotIntervalSeconds = 3600;

    /// <summary>CredentialStore-Ziel des Relay-Zugangstokens für die Remote-Übersicht
    /// (Haupttoken: Snapshot-Push, klassischer Pull und Admin-API-Zugriffe).</summary>
    public const string RemoteStatusRelayTokenCredentialTarget = "Softwareschmiede:RemoteStatus:RelayToken";

    /// <summary>CredentialStore-Ziel des dedizierten Tokens für die smarte Orchestrierung
    /// (Zwei-Token-Modell, Schritt-3-Entscheidung 2026-12-22): ausschließlich der smarte
    /// Orchestrierungs-Pull — Aktivierungsprobe und Laufzeit-Abruf — verwendet dieses Token.
    /// Es muss auf dem Status-Server für die Consumer-Art „Smarte Orchestrierung" registriert
    /// sein; das Haupttoken bleibt davon unberührt und kann gleichzeitig der Consumer-Art des
    /// klassischen Pulls dienen, damit beide Modi jederzeit verlustfrei wechselbar sind.</summary>
    public const string RemoteStatusSmartOrchestrationTokenCredentialTarget = "Softwareschmiede:RemoteStatus:SmartOrchestrationToken";

    private readonly SoftwareschmiedeDbContext _db;
    private readonly ILogger<AppSettingService> _logger;

    /// <inheritdoc cref="AppSettingService"/>
    public AppSettingService(
        SoftwareschmiedeDbContext db,
        ILogger<AppSettingService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>Liest den Wert einer Einstellung. Gibt <c>null</c> zurück, wenn kein Wert gespeichert ist.</summary>
    public async Task<string?> GetSettingAsync(string key, CancellationToken ct = default)
    {
        var setting = await _db.AppSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == key, ct);

        return setting?.Value;
    }

    /// <summary>Liest den Wert einer Einstellung als <see cref="int"/>. Gibt <c>null</c> zurück, wenn kein Wert gespeichert ist oder der Wert kein gültiger Integer ist.</summary>
    public async Task<int?> GetIntSettingAsync(string key, CancellationToken ct = default)
    {
        var value = await GetSettingAsync(key, ct);
        if (int.TryParse(value, out var result))
            return result;
        return null;
    }

    /// <summary>Liest den Wert einer Einstellung als <see cref="bool"/>. Gibt <c>null</c> zurück, wenn kein Wert gespeichert ist oder der Wert kein gültiger Boolean ist.</summary>
    public async Task<bool?> GetBoolSettingAsync(string key, CancellationToken ct = default)
    {
        var value = await GetSettingAsync(key, ct);
        if (bool.TryParse(value, out var result))
            return result;
        return null;
    }

    /// <summary>Speichert oder überschreibt eine Einstellung. Übergibt man <c>null</c>, wird der Wert auf null gesetzt (nicht gelöscht).</summary>
    public async Task SetSettingAsync(string key, string? value, CancellationToken ct = default)
    {
        var setting = await _db.AppSettings
            .FirstOrDefaultAsync(s => s.Key == key, ct);

        if (setting is null)
        {
            setting = new AppSetting
            {
                Id = Guid.NewGuid(),
                Key = key
            };
            _db.AppSettings.Add(setting);
        }

        setting.Value = value;
        setting.UpdatedAt = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(ct);
        _logger.LogDebug("Einstellung '{Schluessel}' gespeichert.", key);
    }

    /// <summary>Speichert mehrere kleine skalare Einstellungen in genau einem Datenbank-Commit.
    /// Diese Methode ist ausschließlich für eng zusammengehörende Schlüssel-/Wert-Paare vorgesehen;
    /// große Prompttexte gehören nicht in <see cref="AppSetting.Value"/>.</summary>
    public async Task SetSettingsAsync(IReadOnlyDictionary<string, string?> values, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            return;
        var keys = values.Keys.ToArray();
        var existing = await _db.AppSettings
            .Where(x => keys.Contains(x.Key))
            .ToListAsync(ct);
        foreach (var (key, value) in values)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            var setting = existing.FirstOrDefault(x => x.Key == key);
            if (setting is null)
            {
                setting = new AppSetting { Id = Guid.NewGuid(), Key = key };
                _db.AppSettings.Add(setting);
                existing.Add(setting);
            }
            setting.Value = value;
            setting.UpdatedAt = DateTimeOffset.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        _logger.LogDebug("{Anzahl} zusammengehörende Einstellungen gespeichert.", values.Count);
    }

    /// <summary>Speichert eine Ganzzahl-Einstellung.</summary>
    public Task SetIntSettingAsync(string key, int value, CancellationToken ct = default)
        => SetSettingAsync(key, value.ToString(), ct);

    /// <summary>Speichert eine Boolean-Einstellung.</summary>
    public Task SetBoolSettingAsync(string key, bool value, CancellationToken ct = default)
        => SetSettingAsync(key, value.ToString(), ct);

    /// <summary>
    /// Ermittelt, ob die SCM-Ereignisüberwachung aktuell aktiv ist. Der über
    /// <see cref="SetBoolSettingAsync"/> unter <see cref="ScmMonitoringEnabledKey"/> persistierte
    /// Laufzeit-Schalter (GUI-Einstellung) gilt ohne Neustart; ohne gespeicherten Eintrag ist die
    /// Überwachung aktiviert (<see langword="true"/>).
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die SCM-Ereignisüberwachung aktiv ist.</returns>
    public async Task<bool> GetScmMonitoringEnabledAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(ScmMonitoringEnabledKey, ct) ?? true;

    /// <summary>
    /// Ermittelt, ob die Issue-Aufbereitung (Erkennung neu angelegter Issues und interner
    /// Aufbereitungsauftrag) global freigeschaltet ist. Standard: <see langword="false"/> (opt-in).
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Issue-Aufbereitung global aktiviert ist.</returns>
    public async Task<bool> GetScmIssuePreparationEnabledAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(ScmIssuePreparationEnabledKey, ct) ?? false;

    /// <summary>
    /// Liest den konfigurierten Plugin-Prefix der Issue-Aufbereitung
    /// (<see cref="ScmIssuePreparationPluginKey"/>). Fehlende oder leere Werte liefern
    /// <see langword="null"/> (Fallback auf das globale Standard-Plugin); gespeicherte Werte werden
    /// getrimmt zurückgegeben.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Der Plugin-Prefix oder <see langword="null"/> für den Standard-Fallback.</returns>
    public async Task<string?> GetScmIssuePreparationPluginPrefixAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmIssuePreparationPluginKey, ct);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>
    /// Ermittelt, ob die Issue-Aufbereitung ihre Analyse als Issue-Kommentar dokumentieren soll
    /// (<see cref="ScmIssuePreparationCommentEnabledKey"/>). Standard: <see langword="true"/>.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Analyse kommentiert werden soll.</returns>
    public async Task<bool> GetScmIssuePreparationCommentEnabledAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(ScmIssuePreparationCommentEnabledKey, ct) ?? true;

    /// <summary>Ermittelt, ob die interne smarte Orchestrierung aktiviert ist
    /// (<see cref="SmartOrchestrationInternalEnabledKey"/>). Standard: <see langword="false"/>.</summary>
    /// <param name="ct">Abbruchtoken.</param>
    public async Task<bool> GetSmartOrchestrationInternalEnabledAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(SmartOrchestrationInternalEnabledKey, ct) ?? false;

    /// <summary>Setzt die interne smarte Orchestrierungs-Aktivierung (nicht UI-exponiert).</summary>
    public Task SetSmartOrchestrationInternalEnabledAsync(bool enabled, CancellationToken ct = default)
        => SetBoolSettingAsync(SmartOrchestrationInternalEnabledKey, enabled, ct);

    /// <summary>Liest den verifizierten Bot-Login der eigenen GitHub-App
    /// (<see cref="SmartOrchestrationAppBotLoginKey"/>); <see langword="null"/>, wenn nicht gesetzt.</summary>
    public async Task<string?> GetSmartOrchestrationAppBotLoginAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(SmartOrchestrationAppBotLoginKey, ct);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Speichert den verifizierten Bot-Login der eigenen GitHub-App (nicht UI-exponiert).</summary>
    public Task SetSmartOrchestrationAppBotLoginAsync(string? login, CancellationToken ct = default)
        => SetSettingAsync(SmartOrchestrationAppBotLoginKey, login, ct);

    /// <summary>Bildet den Einstellungsschlüssel der projektbezogenen Backmerge-Freigabe.</summary>
    /// <param name="projectId">Die Projekt-ID.</param>
    /// <returns>Den vollständigen Einstellungsschlüssel <c>plugins.backmerge.project.{projektId}</c>.</returns>
    public static string BackmergeProjectKey(Guid projectId) => $"{BackmergeProjectKeyPrefix}{projectId}";

    /// <summary>
    /// Liest den Backmerge-Aktivierungsmodus unter <see cref="ScmBackmergeModeKey"/>.
    /// Fehlende oder ungültige gespeicherte Werte fallen auf
    /// <see cref="ScmBackmergeMode.Disabled"/> zurück.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Der effektive Backmerge-Modus.</returns>
    public async Task<ScmBackmergeMode> GetScmBackmergeModeAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmBackmergeModeKey, ct);
        return int.TryParse(value, out var mode) && Enum.IsDefined((ScmBackmergeMode)mode)
            ? (ScmBackmergeMode)mode
            : ScmBackmergeMode.Disabled;
    }

    /// <summary>Speichert den Backmerge-Aktivierungsmodus unter <see cref="ScmBackmergeModeKey"/>.</summary>
    /// <param name="mode">Der zu speichernde Modus.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> ist kein definierter <see cref="ScmBackmergeMode"/>-Wert.</exception>
    public Task SetScmBackmergeModeAsync(ScmBackmergeMode mode, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unbekannter Backmerge-Modus.");

        return SetIntSettingAsync(ScmBackmergeModeKey, (int)mode, ct);
    }

    /// <summary>
    /// Liest den Kontomodus der SCM-Ereignisüberwachung unter <see cref="ScmAccountModeKey"/>.
    /// Fehlende oder ungültige gespeicherte Werte fallen auf
    /// <see cref="ScmAccountMode.UserAccount"/> zurück.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Der effektive Kontomodus.</returns>
    public async Task<ScmAccountMode> GetScmAccountModeAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmAccountModeKey, ct);
        return int.TryParse(value, out var mode) && Enum.IsDefined((ScmAccountMode)mode)
            ? (ScmAccountMode)mode
            : ScmAccountMode.UserAccount;
    }

    /// <summary>Speichert den Kontomodus der SCM-Ereignisüberwachung unter <see cref="ScmAccountModeKey"/>.</summary>
    /// <param name="mode">Der zu speichernde Modus.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> ist kein definierter <see cref="ScmAccountMode"/>-Wert.</exception>
    public Task SetScmAccountModeAsync(ScmAccountMode mode, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unbekannter SCM-Kontomodus.");

        return SetIntSettingAsync(ScmAccountModeKey, (int)mode, ct);
    }

    /// <summary>
    /// Liest den globalen Verarbeitungsmodus eingehender SCM-Ereignisse. Fehlende Werte bedeuten
    /// regulär die klassische Überwachung. Der nicht UI-exponierte Schritt-6-Entwicklungsschalter
    /// wird nur solange als kompatibler Altbestand interpretiert, wie noch kein expliziter
    /// produktiver Moduswert gespeichert wurde; ungültige produktive Werte fallen fail-closed
    /// auf klassisch zurück.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Der effektive globale Verarbeitungsmodus.</returns>
    public async Task<ScmProcessingMode> GetScmProcessingModeAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmProcessingModeKey, ct);
        if (value is not null)
        {
            return int.TryParse(value, out var mode) && Enum.IsDefined((ScmProcessingMode)mode)
                ? (ScmProcessingMode)mode
                : ScmProcessingMode.ClassicMonitoring;
        }

        return await GetSmartOrchestrationInternalEnabledAsync(ct)
            ? ScmProcessingMode.SmartOrchestration
            : ScmProcessingMode.ClassicMonitoring;
    }

    /// <summary>Speichert den globalen Verarbeitungsmodus unter <see cref="ScmProcessingModeKey"/>.</summary>
    /// <param name="mode">Der zu speichernde Modus.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> ist kein definierter <see cref="ScmProcessingMode"/>-Wert.</exception>
    public Task SetScmProcessingModeAsync(ScmProcessingMode mode, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unbekannter SCM-Verarbeitungsmodus.");

        return SetIntSettingAsync(ScmProcessingModeKey, (int)mode, ct);
    }

    /// <summary>Liest die ausgewählte Plugin-ID der smarten Orchestrierung. Fehlende oder leere
    /// Werte fallen auf die einzige in v1 zertifizierte Plugin-ID zurück; ihre tatsächliche
    /// Zulässigkeit prüft das Zertifizierungs-Gating.</summary>
    public async Task<string> GetScmOrchestrationPluginIdAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmOrchestrationPluginKey, ct);
        return string.IsNullOrWhiteSpace(value) ? DefaultOrchestrationPluginId : value.Trim();
    }

    /// <summary>Speichert die ausgewählte Plugin-ID der smarten Orchestrierung.</summary>
    public Task SetScmOrchestrationPluginIdAsync(string pluginId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        return SetSettingAsync(ScmOrchestrationPluginKey, pluginId.Trim(), ct);
    }

    /// <summary>Liest den globalen UTC-Watermark (Unix-Millisekunden) für den klassischen
    /// Wiederanlauf nach einem smarten Verarbeitungszeitraum; <see langword="null"/>, wenn noch
    /// kein solcher Übergang stattfand.</summary>
    public async Task<long?> GetScmClassicResumeWatermarkUtcAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmClassicResumeWatermarkUtcKey, ct);
        return long.TryParse(value, out var timestamp) && timestamp >= 0 ? timestamp : null;
    }

    /// <summary>Speichert den globalen UTC-Watermark (Unix-Millisekunden) für den klassischen
    /// Wiederanlauf nach einem smarten Verarbeitungszeitraum.</summary>
    public Task SetScmClassicResumeWatermarkUtcAsync(long timestampUtcMs, CancellationToken ct = default)
    {
        if (timestampUtcMs < 0)
            throw new ArgumentOutOfRangeException(nameof(timestampUtcMs), timestampUtcMs, "Der Watermark darf nicht negativ sein.");
        return SetSettingAsync(ScmClassicResumeWatermarkUtcKey, timestampUtcMs.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
    }

    /// <summary>
    /// Liest den Beobachtungsmodus der SCM-Ereignisse unter <see cref="ScmObservationModeKey"/>.
    /// Fehlende oder ungültige gespeicherte Werte fallen auf
    /// <see cref="ScmObservationMode.InboxPull"/> zurück — das bisherige, rückwärtskompatible Verhalten.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Der effektive Beobachtungsmodus.</returns>
    public async Task<ScmObservationMode> GetScmObservationModeAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmObservationModeKey, ct);
        return int.TryParse(value, out var mode) && Enum.IsDefined((ScmObservationMode)mode)
            ? (ScmObservationMode)mode
            : ScmObservationMode.InboxPull;
    }

    /// <summary>Speichert den Beobachtungsmodus der SCM-Ereignisse unter <see cref="ScmObservationModeKey"/>.</summary>
    /// <param name="mode">Der zu speichernde Modus.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> ist kein definierter <see cref="ScmObservationMode"/>-Wert.</exception>
    public Task SetScmObservationModeAsync(ScmObservationMode mode, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unbekannter SCM-Beobachtungsmodus.");

        return SetIntSettingAsync(ScmObservationModeKey, (int)mode, ct);
    }

    /// <summary>Ermittelt, ob die projektbezogene Backmerge-Freigabe für das Projekt gesetzt ist (Standard: <see langword="false"/>).</summary>
    /// <param name="projectId">Die Projekt-ID.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn Backmerge-PRs für dieses Projekt automatisch gemergt werden dürfen.</returns>
    public async Task<bool> GetBackmergeProjectEnabledAsync(Guid projectId, CancellationToken ct = default)
        => await GetBoolSettingAsync(BackmergeProjectKey(projectId), ct) ?? false;

    /// <summary>Setzt die projektbezogene Backmerge-Freigabe für das Projekt.</summary>
    /// <param name="projectId">Die Projekt-ID.</param>
    /// <param name="active">Der zu speichernde Schalter.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetBackmergeProjectEnabledAsync(Guid projectId, bool active, CancellationToken ct = default)
        => SetBoolSettingAsync(BackmergeProjectKey(projectId), active, ct);

    /// <summary>
    /// Ermittelt, ob Draft-Backmerge-Pull-Requests vor dem Merge automatisch aktiviert werden
    /// (<see cref="ScmBackmergeDraftActivationKey"/>). Standard: <see langword="false"/>.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn Draft-Backmerge-PRs automatisch aktiviert werden.</returns>
    public async Task<bool> GetScmBackmergeDraftActivationAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(ScmBackmergeDraftActivationKey, ct) ?? false;

    /// <summary>Setzt die automatische Aktivierung von Draft-Backmerge-Pull-Requests (<see cref="ScmBackmergeDraftActivationKey"/>).</summary>
    /// <param name="active">Der zu speichernde Schalter.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetScmBackmergeDraftActivationAsync(bool active, CancellationToken ct = default)
        => SetBoolSettingAsync(ScmBackmergeDraftActivationKey, active, ct);

    /// <summary>
    /// Ermittelt, ob der Backmerge-Dienst nach einem blockierten regulären Merge einen
    /// Admin-Merge-Fallback (Umgehung des Branch-Schutzes) ausführen darf
    /// (<see cref="ScmBackmergeAdminMergeKey"/>). Standard: <see langword="false"/>.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn der Admin-Merge-Fallback erlaubt ist.</returns>
    public async Task<bool> GetScmBackmergeAdminMergeAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(ScmBackmergeAdminMergeKey, ct) ?? false;

    /// <summary>Setzt die Admin-Merge-Fallback-Option des Backmerge-Dienstes (<see cref="ScmBackmergeAdminMergeKey"/>).</summary>
    /// <param name="active">Der zu speichernde Schalter.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetScmBackmergeAdminMergeAsync(bool active, CancellationToken ct = default)
        => SetBoolSettingAsync(ScmBackmergeAdminMergeKey, active, ct);

    /// <summary>
    /// Ermittelt, ob die SCM-Abschlussüberwachung ereignisgesteuerter Aufgaben aktiv ist. Der über
    /// <see cref="SetBoolSettingAsync"/> unter <see cref="ScmTaskCompletionEnabledKey"/> persistierte
    /// Laufzeit-Schalter (GUI-Einstellung) gilt ohne Neustart; ohne gespeicherten Eintrag ist die
    /// Überwachung aktiviert (<see langword="true"/>).
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Abschlussüberwachung aktiv ist.</returns>
    public async Task<bool> GetScmTaskCompletionEnabledAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(ScmTaskCompletionEnabledKey, ct) ?? true;

    /// <summary>
    /// Liest die Wartezeit in Minuten zwischen dem erkannten Schließen/Mergen der verknüpften
    /// SCM-Referenz und dem automatischen Beenden der Aufgabe (<see cref="ScmTaskCompletionWaitMinutesKey"/>).
    /// Fehlende oder ungültige Werte fallen auf <see cref="ScmTaskCompletionDefaultWaitMinutes"/> zurück;
    /// gespeicherte Werte werden auf 0 bis 43200 (30 Tage) begrenzt.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die wirksame Wartezeit in Minuten.</returns>
    public async Task<int> GetScmTaskCompletionWaitMinutesAsync(CancellationToken ct = default)
    {
        var value = await GetIntSettingAsync(ScmTaskCompletionWaitMinutesKey, ct);
        return value is null ? ScmTaskCompletionDefaultWaitMinutes : Math.Clamp(value.Value, 0, 43200);
    }

    /// <summary>
    /// Liest den Prüfmodus der SCM-Abschlussüberwachung unter <see cref="ScmTaskCompletionCheckModeKey"/>.
    /// Fehlende oder ungültige gespeicherte Werte fallen auf
    /// <see cref="ScmTaskCompletionCheckMode.EventDriven"/> zurück.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Der effektive Prüfmodus.</returns>
    public async Task<ScmTaskCompletionCheckMode> GetScmTaskCompletionCheckModeAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(ScmTaskCompletionCheckModeKey, ct);
        return int.TryParse(value, out var mode) && Enum.IsDefined((ScmTaskCompletionCheckMode)mode)
            ? (ScmTaskCompletionCheckMode)mode
            : ScmTaskCompletionCheckMode.EventDriven;
    }

    /// <summary>Speichert den Prüfmodus der SCM-Abschlussüberwachung unter <see cref="ScmTaskCompletionCheckModeKey"/>.</summary>
    /// <param name="mode">Der zu speichernde Modus.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> ist kein definierter <see cref="ScmTaskCompletionCheckMode"/>-Wert.</exception>
    public Task SetScmTaskCompletionCheckModeAsync(ScmTaskCompletionCheckMode mode, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unbekannter Prüfmodus der SCM-Abschlussüberwachung.");

        return SetIntSettingAsync(ScmTaskCompletionCheckModeKey, (int)mode, ct);
    }

    /// <summary>
    /// Liest das konfigurierte SCM-Trigger-Keyword unter <see cref="ScmTriggerKeywordKey"/>.
    /// Fehlende oder ungültige (leere bzw. nur aus Leerraum bestehende) Werte fallen auf
    /// <see cref="ScmEventValidationService.DefaultTriggerKeyword"/> zurück; gespeicherte Werte
    /// werden getrimmt zurückgegeben.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Das effektive Trigger-Keyword.</returns>
    public async Task<string> GetScmTriggerKeywordAsync(CancellationToken ct = default)
        => ScmEventValidationService.NormalizeTriggerKeyword(await GetSettingAsync(ScmTriggerKeywordKey, ct));

    /// <summary>
    /// Liest das konfigurierte SCM-Verzögerungs-Keyword unter <see cref="ScmDelayKeywordKey"/>.
    /// Fehlende oder ungültige (leere bzw. nur aus Leerraum bestehende) Werte fallen auf
    /// <see cref="ScmDelayDirective.DefaultDelayKeyword"/> zurück; gespeicherte Werte
    /// werden getrimmt zurückgegeben.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Das effektive Verzögerungs-Keyword.</returns>
    public async Task<string> GetScmDelayKeywordAsync(CancellationToken ct = default)
        => ScmDelayDirective.NormalizeDelayKeyword(await GetSettingAsync(ScmDelayKeywordKey, ct));

    /// <summary>
    /// Liest alle fünf SCM-Prompt-Anhänge (<see cref="ScmPromptAppendGeneralKey"/>,
    /// <see cref="ScmPromptAppendIssueKey"/>, <see cref="ScmPromptAppendIssueCommentKey"/>,
    /// <see cref="ScmPromptAppendPullRequestKey"/> und <see cref="ScmPromptAppendPullRequestCommentKey"/>)
    /// in einer einzigen Datenbankabfrage. Schlüssel ohne gespeicherten Eintrag fehlen im Ergebnis;
    /// die fachliche Auswertung (Ereignisart-Mapping, Kombination) übernimmt <see cref="ScmPromptAppendix"/>.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Eine Zuordnung von Schlüssel zu gespeichertem Wert.</returns>
    public async Task<IReadOnlyDictionary<string, string?>> GetScmPromptAppendicesAsync(CancellationToken ct = default)
        => await GetSettingsAsync(ScmPromptAppendix.SettingKeys, ct);

    /// <summary>Liest die Werte mehrerer Einstellungen anhand ihrer Schlüssel in einer einzigen Datenbankabfrage.</summary>
    /// <param name="key">Die zu lesenden Schlüssel.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Eine Zuordnung von Schlüssel zu Wert; Schlüssel ohne gespeicherten Eintrag fehlen im Ergebnis.</returns>
    public async Task<IReadOnlyDictionary<string, string?>> GetSettingsAsync(IReadOnlyCollection<string> key, CancellationToken ct = default)
    {
        if (key.Count == 0)
            return new Dictionary<string, string?>();

        return await _db.AppSettings
            .AsNoTracking()
            .Where(s => key.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
    }

    /// <summary>Liest alle Fenstergeometrie-Einstellungen in einer einzigen Datenbankabfrage.</summary>
    public async Task<WindowGeometrySettings> GetWindowGeometryAsync(CancellationToken ct = default)
    {
        var keys = new[]
        {
            WindowPositionXKey,
            WindowPositionYKey,
            WindowWidthKey,
            WindowHeightKey
        };

        var values = await _db.AppSettings
            .AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        static int? ParseInt(Dictionary<string, string?> d, string key)
            => d.TryGetValue(key, out var v) && int.TryParse(v, out var i) ? i : null;

        return new WindowGeometrySettings(
            ParseInt(values, WindowPositionXKey),
            ParseInt(values, WindowPositionYKey),
            ParseInt(values, WindowWidthKey),
            ParseInt(values, WindowHeightKey));
    }

    /// <summary>Speichert alle Fenstergeometrie-Einstellungen in einer einzigen Transaktion.</summary>
    public async Task SetWindowGeometryAsync(WindowGeometrySettings geometry, CancellationToken ct = default)
    {
        var updates = new[]
        {
            (WindowPositionXKey, (geometry.X ?? 0).ToString()),
            (WindowPositionYKey, (geometry.Y ?? 0).ToString()),
            (WindowWidthKey,     (geometry.Width ?? 1280).ToString()),
            (WindowHeightKey,    (geometry.Height ?? 800).ToString()),
        };

        var keys = updates.Select(u => u.Item1).ToArray();

        var existing = await _db.AppSettings
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, ct);

        foreach (var (key, value) in updates)
        {
            if (existing.TryGetValue(key, out var setting))
            {
                setting.Value = value;
                setting.UpdatedAt = DateTimeOffset.UtcNow;
            }
            else
            {
                _db.AppSettings.Add(new AppSetting
                {
                    Id = Guid.NewGuid(),
                    Key = key,
                    Value = value,
                    UpdatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        _logger.LogDebug("Fenstergeometrie gespeichert.");
    }

    /// <summary>
    /// Liest Update-Modus und Update-Pfad gemeinsam in einer einzigen Datenbankabfrage
    /// (Abfragetag <see cref="UpdateSettingsReadTag"/>). Fehlende oder ungültige gespeicherte Werte
    /// fallen auf die Defaults <see cref="UpdateMode.CheckOnly"/> bzw. den Pfad
    /// <see cref="UpdatePathChannelResolver.StableVersionsPath"/> zurück;
    /// Datenbank-Lesefehler werden nicht abgefangen und propagieren an den Aufrufer.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die gelesenen Update-Einstellungen.</returns>
    public async Task<UpdateSettings> GetUpdateSettingsAsync(CancellationToken ct = default)
    {
        var keys = new[] { UpdateModeKey, UpdatePathKey };

        var values = await _db.AppSettings
            .AsNoTracking()
            .TagWith(UpdateSettingsReadTag)
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        var mode = UpdateMode.CheckOnly;
        if (values.TryGetValue(UpdateModeKey, out var modeValue)
            && int.TryParse(modeValue, out var modeNumber)
            && Enum.IsDefined((UpdateMode)modeNumber))
        {
            mode = (UpdateMode)modeNumber;
        }

        values.TryGetValue(UpdatePathKey, out var pathValue);
        var updatePath = UpdatePathChannelResolver.NormalizePath(pathValue);

        return new UpdateSettings(mode, updatePath);
    }

    /// <summary>
    /// Validiert den Update-Modus und den Update-Pfad und schreibt beide gemeinsam
    /// in einem einzigen Speichervorgang.
    /// </summary>
    /// <param name="settings">Die zu speichernden Update-Einstellungen.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="settings"/> enthält einen nicht definierten <see cref="UpdateMode"/>-Wert oder einen unbekannten Update-Pfad.</exception>
    public async Task SetUpdateSettingsAsync(UpdateSettings settings, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(settings.Mode))
            throw new ArgumentOutOfRangeException(nameof(settings), settings.Mode, "Unbekannter Update-Modus.");

        if (!UpdatePathChannelResolver.IsValidPath(settings.UpdatePath))
            throw new ArgumentOutOfRangeException(nameof(settings), settings.UpdatePath, "Unbekannter Update-Pfad.");

        var updates = new[]
        {
            (UpdateModeKey, ((int)settings.Mode).ToString()),
            (UpdatePathKey, UpdatePathChannelResolver.NormalizePath(settings.UpdatePath)),
        };

        var keys = updates.Select(u => u.Item1).ToArray();

        var existing = await _db.AppSettings
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, ct);

        foreach (var (key, value) in updates)
        {
            if (existing.TryGetValue(key, out var setting))
            {
                setting.Value = value;
                setting.UpdatedAt = DateTimeOffset.UtcNow;
            }
            else
            {
                _db.AppSettings.Add(new AppSetting
                {
                    Id = Guid.NewGuid(),
                    Key = key,
                    Value = value,
                    UpdatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        _logger.LogDebug("Update-Einstellungen gespeichert.");
    }

    /// <summary>
    /// Ermittelt, ob das Herunterfahren beim Auto-Shutdown erzwungen werden soll
    /// (<see cref="AutoShutdownForceKey"/>). Standard: <see langword="false"/>.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn der Shutdown erzwungen werden soll.</returns>
    public async Task<bool> GetAutoShutdownForceAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(AutoShutdownForceKey, ct) ?? false;

    /// <summary>Setzt den Schalter "Herunterfahren erzwingen" des Auto-Shutdowns (<see cref="AutoShutdownForceKey"/>).</summary>
    /// <param name="force">Der zu speichernde Schalter.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetAutoShutdownForceAsync(bool force, CancellationToken ct = default)
        => SetBoolSettingAsync(AutoShutdownForceKey, force, ct);

    /// <summary>
    /// Liest die Toleranzzeit in Minuten des Auto-Shutdown-Countdowns
    /// (<see cref="AutoShutdownToleranceMinutesKey"/>). Fehlende oder ungültige Werte fallen auf
    /// <see cref="AutoShutdownDefaultToleranceMinutes"/> zurück; gespeicherte Werte werden auf
    /// 0 bis <see cref="AutoShutdownMaxToleranceMinutes"/> begrenzt.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die wirksame Toleranzzeit in Minuten.</returns>
    public async Task<int> GetAutoShutdownToleranceMinutesAsync(CancellationToken ct = default)
    {
        var value = await GetIntSettingAsync(AutoShutdownToleranceMinutesKey, ct);
        return value is null ? AutoShutdownDefaultToleranceMinutes : Math.Clamp(value.Value, 0, AutoShutdownMaxToleranceMinutes);
    }

    /// <summary>Speichert die Toleranzzeit (Minuten) des Auto-Shutdown-Countdowns (<see cref="AutoShutdownToleranceMinutesKey"/>).</summary>
    /// <param name="toleranceMinutes">Die zu speichernde Toleranzzeit in Minuten.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetAutoShutdownToleranceMinutesAsync(int toleranceMinutes, CancellationToken ct = default)
        => SetIntSettingAsync(AutoShutdownToleranceMinutesKey, toleranceMinutes, ct);

    /// <summary>
    /// Ermittelt, ob die Remote-Übersicht aktiviert ist (<see cref="RemoteStatusEnabledKey"/>).
    /// Laufzeit-wirksamer Opt-in-Schalter; Standard: <see langword="false"/>.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Remote-Übersicht aktiv ist.</returns>
    public async Task<bool> GetRemoteStatusEnabledAsync(CancellationToken ct = default)
        => await GetBoolSettingAsync(RemoteStatusEnabledKey, ct) ?? false;

    /// <summary>Setzt den Opt-in-Schalter der Remote-Übersicht (<see cref="RemoteStatusEnabledKey"/>).</summary>
    /// <param name="enabled">Der zu speichernde Schalter.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetRemoteStatusEnabledAsync(bool enabled, CancellationToken ct = default)
        => SetBoolSettingAsync(RemoteStatusEnabledKey, enabled, ct);

    /// <summary>Liest die konfigurierte Basis-URL des Status-Servers (<see cref="RemoteStatusUrlKey"/>).</summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die gespeicherte URL oder <see langword="null"/>.</returns>
    public Task<string?> GetRemoteStatusUrlAsync(CancellationToken ct = default)
        => GetSettingAsync(RemoteStatusUrlKey, ct);

    /// <summary>Speichert die Basis-URL des Status-Servers (<see cref="RemoteStatusUrlKey"/>).</summary>
    /// <param name="url">Die zu speichernde URL; <see langword="null"/> löscht den Wert.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetRemoteStatusUrlAsync(string? url, CancellationToken ct = default)
        => SetSettingAsync(RemoteStatusUrlKey, url, ct);

    /// <summary>Liest den optionalen Anzeigenamen der Instanz (<see cref="RemoteStatusInstanceNameKey"/>).</summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Der gespeicherte Anzeigename oder <see langword="null"/>.</returns>
    public Task<string?> GetRemoteStatusInstanceNameAsync(CancellationToken ct = default)
        => GetSettingAsync(RemoteStatusInstanceNameKey, ct);

    /// <summary>Speichert den optionalen Anzeigenamen der Instanz (<see cref="RemoteStatusInstanceNameKey"/>).</summary>
    /// <param name="instanceName">Der zu speichernde Anzeigename; <see langword="null"/> löscht den Wert.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetRemoteStatusInstanceNameAsync(string? instanceName, CancellationToken ct = default)
        => SetSettingAsync(RemoteStatusInstanceNameKey, instanceName, ct);

    /// <summary>
    /// Liest das Snapshot-Push-Intervall der Remote-Übersicht in Sekunden
    /// (<see cref="RemoteStatusSnapshotIntervalSecondsKey"/>). Fehlende oder ungültige Werte
    /// fallen auf <see cref="RemoteStatusDefaultSnapshotIntervalSeconds"/> zurück; gespeicherte
    /// Werte werden auf <see cref="RemoteStatusMinSnapshotIntervalSeconds"/> bis
    /// <see cref="RemoteStatusMaxSnapshotIntervalSeconds"/> begrenzt.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Das wirksame Intervall in Sekunden.</returns>
    public async Task<int> GetRemoteStatusSnapshotIntervalSecondsAsync(CancellationToken ct = default)
    {
        var value = await GetIntSettingAsync(RemoteStatusSnapshotIntervalSecondsKey, ct);
        return value is null
            ? RemoteStatusDefaultSnapshotIntervalSeconds
            : Math.Clamp(value.Value, RemoteStatusMinSnapshotIntervalSeconds, RemoteStatusMaxSnapshotIntervalSeconds);
    }

    /// <summary>Speichert das Snapshot-Push-Intervall in Sekunden (<see cref="RemoteStatusSnapshotIntervalSecondsKey"/>).</summary>
    /// <param name="seconds">Das zu speichernde Intervall in Sekunden.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SetRemoteStatusSnapshotIntervalSecondsAsync(int seconds, CancellationToken ct = default)
        => SetIntSettingAsync(RemoteStatusSnapshotIntervalSecondsKey, seconds, ct);

    /// <summary>
    /// Liefert die persistente Instanz-ID dieser Installation (<see cref="RemoteStatusInstanceIdKey"/>);
    /// bei fehlendem oder leerem gespeichertem Wert wird eine neue GUID (Format <c>N</c>) erzeugt,
    /// persistiert und zurückgegeben.
    /// </summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die persistente Instanz-ID.</returns>
    public async Task<string> GetOrCreateRemoteStatusInstanceIdAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync(RemoteStatusInstanceIdKey, ct);
        if (!string.IsNullOrWhiteSpace(value))
            return value;

        var instanceId = Guid.NewGuid().ToString("N");
        await SetSettingAsync(RemoteStatusInstanceIdKey, instanceId, ct);
        _logger.LogInformation("Remote-Übersicht: neue Instanz-ID {InstanceId} erzeugt.", instanceId);
        return instanceId;
    }
}

/// <summary>Fenstergeometrie-Einstellungen (Position und Größe des Hauptfensters).</summary>
public sealed record WindowGeometrySettings(int? X, int? Y, int? Width, int? Height);
