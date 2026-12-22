# Detail-Bestandsaufnahme: NotApplicable-Loop, Server-State-Machine und Anwendersichtbarkeit

Stand: 2026-12-22.

## 1. Lokale Zuordnung in der smarten Ingestion

`src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs`:

- Provider unbekannt → `NotApplicable` (`:77-84`).
- Repositories werden aktiv geladen und über `ScmPluginMatcher` plus kanonischem Aliasvergleich gefiltert (`:86-97`).
- Kein Kandidat → `NotApplicable` (`:98-103`).
- Mehrere Kandidaten oder `UniquenessConflict` → `Failed` mit bereits handlungsleitender Konfliktdiagnose (`:105-117`).
- Provider-Gegenprobe über `GetEventRepositoryAsync`; widersprüchliche Auflösung → `NotApplicable` (`:119-137`).
- Projektbezogen deaktivierte smarte Orchestrierung → keine Aufnahme, aber Audit + transportseitig `Completed` (`:170-199`).
- Absender-Policy-Verwerfung → keine Aufnahme, aber Audit + transportseitig `Completed` (`:201-219`).

Die technische Zuordnung selbst ist damit bereits fail-closed und kanonisch; Schritt 5 betrifft nicht die Zuordnungslogik, sondern Endbehandlung und Sichtbarkeit.

## 2. Der endlose Transportkreislauf

`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs:333-359` behandelt `SmartIngestionOutcome.NotApplicable` als einzigen Release-Fall. Der Kommentar beschreibt die Absicht: lokale Nichtzuständigkeit freigeben, damit eine andere Instanz zuständig sein kann.

Serverseitig:

- `ScmWorkOrderStore.ReleaseAsync` (`server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:422-446`) setzt `Status = Pending`, löscht Lease-Felder und verändert weder `AttemptCount` noch `NextAttemptUtc` noch `LastError`.
- `ListAvailableCoreAsync` (`ScmWorkOrderStore.cs:324-357`) liefert sofort fällige `Pending`-Aufträge erneut.
- Der Client pollt standardmäßig minütlich (`ScmEventOptions.PollInterval` im Client). Ein nicht zuständiger Auftrag wird damit ohne natürliche obere Schranke erneut geclaimt und released.

Dieselbe Release-Semantik nutzt auch der klassische Pull (`src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs:234-250`), doch Schritt 5 zielt auf die smarte Orchestrierung; eine serverseitige Korrektur der Release-Zählung wirkt querschnittlich für beide Consumer-Arten.

## 3. Vorhandene endliche Server-State-Machine

`server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs`:

- `MaxAttempts = 8` (`:17`).
- `RetryDelay` staffelt 30 s, 2 min, 10 min, danach 30 min plus Jitter (`:110-120`).
- `RecordFailureAsync` (`:455-505`) erhöht `AttemptCount` atomar, setzt `LastError`, plant bei unter 8 Versuchen `NextAttemptUtc` und schaltet ab 8 terminal auf `Failed` mit `FailedUtc`.
- `CleanupRetainedAsync` entfernt nur `Completed`; terminal `Failed` bleibt dauerhaft erhalten (`:507-528`).
- `ListTerminalFailedAsync`/`CountTerminalFailedAsync` versorgen die Server-Administration (`:581-609`); `RequeueFailedAsync` erlaubt die bewusste Wiederanstellung nach Ursachenbehebung (`:530-558`).

Damit existiert bereits eine endliche, administratorisch sichtbare Endstrecke. Der Loop entsteht nur, weil NotApplicable bewusst nicht in diese Zählung eintritt.

## 4. Vertragslage

`src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs`:

- Protokollversion aktuell `1` (`:10`).
- `claims/release` ist als Freigabe „ohne Endstatus“ modelliert (`:84-92`).
- Completion kennt nur `Completed` und `Failed` (`:94-114`).

Eine neue Completion-Art oder ein neuer Endpunkt wäre eine Vertragsänderung und müsste Mischstand/Enum-Serialisierung berücksichtigen. Die schlankere serverseitige Alternative ist, die bereits vorhandene Release-Ack-Natur endlich zu machen: Jede explizite NotApplicable-Freigabe ist ein gescheiterter Zustellversuch ohne fachliche Verarbeitung und zählt in derselben Attempt-/Retry-Maschine. Das verändert kein DTO und keine Persistenz, aber die dokumentierte Semantik von Release.

## 5. Bestehende Anwendersichtbarkeit

`SmartOrchestrationRuntimeStatus` ist ein Singleton für offene Laufzeitdiagnosen. Er besitzt bereits getrennte Kategorien für Pull-/Verbindungsfehler, Quarantäne und Host-Kontinuität, jeweils mit erstem Sichtbarkeitszeitpunkt, Änderungsereignis und Secret-Redaction (`src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs`).

`SettingsViewModel.UpdateSmartOrchestrationRuntimeLines` (`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs:601-638`) rendert diese Kategorien als Textzeilen in den Einstellungen; `OnSmartOrchestrationRuntimeStatusChanged` aktualisiert live (`:640-649`). Damit ist keine neue Benachrichtigungsinfrastruktur erforderlich.

Für Repository-Konflikte existiert bereits eine handlungsleitende Diagnose in der `Failed`-Transportmeldung (`SmartOrchestrationIngestionService.cs:105-117`). Sie ist aber nur server-/protokollseitig sichtbar und wird nicht in den RuntimeStatus überführt. Für „kein lokales Projekt“ existiert bislang gar keine anwenderseitige Spur außer Debug-Logs.

## 6. Konsistenz zur Schalterbehandlung aus Schritt 1

Schritt 1 behandelt ein lokal zugeordnetes, aber deaktiviertes Projekt als deterministische Filterentscheidung: keine durable Aufnahme, Audit-Vermerk, Transport `Completed`, kein Endlos-Retry. Das ist möglich, weil die Zuständigkeit eindeutig ist und die Ablehnung projektbezogen protokollierbar ist.

Bei „kein lokales Projekt“ ist die Zuständigkeit dagegen nicht beweisbar: In einer Mehrinstanzeninstallation kann eine andere Instanz zuständig sein. Ein sofortiges clientseitiges `Completed` wäre deshalb semantisch falsch. Die mit der Server-State-Machine konsistente endliche Behandlung ist eine begrenzte Anzahl erneuter Zustellchancen mit anschließendem terminalen `Failed` inklusive Diagnose; die lokale App zeigt zusätzlich den Zuordnungsbefund im RuntimeStatus. Diese Ableitung ist im Plan zu prüfen; die endgültige Produktentscheidung ist im Abschlussbericht transparent zu machen.
