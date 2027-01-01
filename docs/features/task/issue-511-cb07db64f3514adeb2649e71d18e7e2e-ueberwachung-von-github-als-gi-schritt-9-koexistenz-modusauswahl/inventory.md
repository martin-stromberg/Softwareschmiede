# Bestandsaufnahme – Schritt 9 (Koexistenz, Deduplizierung, Modusauswahl)

Erweitert die Projekt-Bestandsaufnahme (`docs/projects/task/issue-511-…/inventory.md` inkl. Detaildateien) um die schriftspezifischen Ist-Fakten. Abweichung zum Lifecycle: Da in dieser Ausführungsumgebung technisch keine Subagenten gestartet werden können, werden alle Schritte vom Hauptagenten selbst ausgeführt.

## Ist-Stand der schriftrelevanten Bausteine (nach Merge der Schritte 1–8)

### Ereigniskern / Dedup

- `src/Softwareschmiede/Application/Services/ScmEventStore.cs` — `AcceptBatchCoreAsync` ist die einzige Aufnahme in den Kern; sie dedupliziert je Beobachtung über `db.ScmIncomingEvents.AnyAsync(x => x.EventKey == observation.EventKey)` (ca. Z. 151), unabhängig vom Eingangsweg. `AcceptBatchAsync` (Pull-Weg, mit Quellen-Checkpoint/Watermark) und `AcceptPushedObservationAsync` (Push-Weg aus Arbeitsaufträgen, ohne Checkpoint, `sourceKey = "scm-work-order"`) laufen beide durch dieselbe Methode — „zuerst gewinnt" ist damit strukturell bereits umgesetzt.
- `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs:114` — eindeutiger Index auf `ScmIncomingEvent.EventKey` (authoritative Grenze auch bei Rennläufen).
- `ScmContentSnapshot` (BodyHash/Revision je ContentKey) wird in beiden Wegen geschrieben; der Pull-Weg überspringt bereits bekannte Textstände vor der EventKey-Prüfung.
- Schlüsselbildung: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs` — `EventKey = ContentKey/Revision("O")/BodyHash`; `BodyHash` = SHA-256 über den exakten UTF-8-Text; beide Eingangswege erzeugen `ScmEventObservation` und damit dieselbe Hash-Funktion.

### Schlüsselkonsistenz der beiden Erzeuger (bewertet)

- Serverseitig: `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs` — ProviderPrefix `Softwareschmiede.GitHub` (identisch zum Plugin, `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.cs:54`), Host fest `github.com`, RepositoryId = `repository.node_id`, RemoteNodeId = `node_id` des Inhaltsobjekts, `LastEditedAt = null` → `Revision == CreatedAt` (nur Erstellungsereignisse im Umfang: `issues.opened`, `pull_request.opened`, `issue_comment.created`).
- Pull-seitig: `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.Events.cs` — GraphQL `repository.id` bzw. REST-`node_id` (beides dieselbe GitHub-Node-ID), Inhalts-`id` ebenfalls Node-ID; bei nie editiertem Text ist `lastEditedAt` null → identische Revision.
- Zeilenenden-Restrisiko: Beide Wege lesen denselben bei GitHub gespeicherten Text; GitHub liefert denselben gespeicherten Inhalt auf beiden Kanälen (Webhook-Payload und API serialisieren jeweils den gespeicherten Datensatz). Da beide Wege denselben Text durch dieselbe Hash-Funktion (`ScmEventObservation.BodyHash`) laufen lassen, ist keine Normalisierung erforderlich — Entscheidung wird in der Dokumentation festgehalten.

### Pull-Eingangsweg (alt)

- `src/Softwareschmiede/Application/Services/ScmEventMonitoringService.cs` — `RunOnceAsync` iteriert alle SCM-Plugins (`foreach (var plugin in plugins)`, Z. 79) mit drei Beobachtungswegen (verknüpfte Referenzen, repository-weite Enumeration, Notifications-Inbox im Separates-Konto-Modus). Globaler Schalter `GetScmMonitoringEnabledAsync` existiert; kein provider-/modusbezogener Schalter.

### Push-Eingangsweg (neu)

- `ScmWorkOrderPullService` (Hintergrunddienst) + `ScmWorkOrderEventIngestionService` — Aufnahme in denselben Kern; Dedup auf bereits bekannte EventKeys ist in der Ingestion explizit vorgeprüft (`db.ScmIncomingEvents … EventKey`).

### Einstellungen / Status-Endpunkt

- `AppSettingService` (`src/Softwareschmiede/Application/Services/AppSettingService.cs`) — Key-Value-Muster mit `Get…/Set…Async`-Paaren (Vorbild `ScmAccountModeKey`/`GetScmAccountModeAsync`/`SetScmAccountModeAsync`, numerisch persistierte Enums).
- `IGitHubAppAdminService.GetStatusAsync` (`src/Softwareschmiede/Application/Services/GitHubAppAdminService.cs`) — liefert `GitHubAppAdminConnectionsStatus` mit `IsComplete` (mindestens eine Anbindung und alle vollständig); als Scoped-Service registriert, benutzerfreundliche Fehlerkinds. Genau die in Schritt 1/2 etablierte Einrichtungsbestätigung.
- `SettingsViewModel`/`SettingsView.xaml` — Abschnitt „GitHub-App-Einrichtung" im Remote-Übersicht-Expander des Automatisierung-Tabs (XAML ca. Z. 888–912) mit Statuszeile (`GitHubAppSetupStatusText`), Warnsymbol (`IsGitHubAppSetupIncomplete`) und Wizard-Button; `RefreshGitHubAppSetupStatusAsync` existiert bereits und wird nach dem Wizard erneut aufgerufen. Auswahloptionen-Muster: `ScmAccountModeOption`/`ScmAccountModeText` (einzige Quelle der Labels, UI+Tests).
- Speichern-Pfad: `SaveAsync` persistiert alle Einstellungen über `_settingService` (u. a. `SetScmAccountModeAsync`).

### Test-Infrastruktur

- `src/Softwareschmiede.Tests/Application/Services/ScmEventStoreTests.cs` — Kernaufnahme-Tests mit echter SQLite-In-Memory/temporärer DB.
- `src/Softwareschmiede.Tests/Application/Services/ScmWorkOrderEventIngestionServiceTests.cs` — Ingestion-Tests.
- `src/Softwareschmiede.Tests/Application/Services/AppSettingServiceTests_ScmMonitoring.cs` — Settings-Roundtrips.
- `src/Softwareschmiede.Tests/E2E/E2E_RemoteStatusSettings.cs` + `src/Softwareschmiede.Tests/E2E/Views/SettingsView(…)` — FlaUI-Muster für Einstellungs-E2E inkl. GitHub-App-Wizard-Interaktion, Speichern-Neuladen-Persistenz.
- Serverseitig: `GitHubWebhookEventTransformerTests`, `GitHubWorkOrderReconciliationServiceTests` (Dedup-Aspekte der Serverseite bereits bewiesen).

### Dokumentation

- `docs/help/status-webseite/ablauf-technisch.md` — beschreibt Reconciliation; Modusauswahl/Übergangsregel noch nicht dokumentiert.
- `docs/RELEASE_NOTES.md`, `README.md` vorhanden.
