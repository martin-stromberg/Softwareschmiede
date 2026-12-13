# Bestandsaufnahme — Schritt 7: Verarbeitungsmodus-Schalter

## 1. Ausgangslage

Schritt 7 baut auf den gemergten Schritten 3 und 6 auf. Die technische smarte Orchestrierung ist bereits größtenteils vorhanden, aber intern und nicht als produktiver, anwendergeführter Modus. Es fehlt insbesondere:

- ein persistenter globaler Verarbeitungsmodus mit exakter UI-Benennung,
- modusabhängige Settings-Sichtbarkeit und Validierung,
- das vollständige smarte Aktivierungs-Gating,
- der harte Pull-/Inbox-Ausschluss ohne Verfügbarkeits-Fallback,
- der kontrollierte Übergang laufender Orchestrierung,
- Watermark-/Sequenzsicherung gegen klassische Neuverarbeitung,
- die Settings-Pflege des globalen Prompts über `OrchestrationPrompts`,
- FlaUI-Nachweise und Dokumentation.

## 2. Maßgebliche verbindliche Quellen

- Projektplan: `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/project-plan.md`, insbesondere Schritt 7, die groben Vorgehensentscheidungen und verbindliche Benennungen/Dimensionen.
- Vertragsentscheidungen: `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/inventory/app-contract-decisions.md`.
- Schritt-6-Inventar: `docs/features/...schritt-6.../inventory.md` (u. a. Abschnitt „Lücken“; keine UI war bewusst Schritt 7 vorbehalten).

Wichtige Vertragsfestlegungen:

- `AppSetting.Value` ist auf 2000 Zeichen begrenzt und für den Orchestrierungs-Prompt ungeeignet.
- Server-Transportaufträge tragen `ConsumerKind` und monotone `ServerSequence`; klassische und smarte Auftragsmengen sind transportseitig disjunkt.
- `NotApplicable` ist nur lokaler Nichtzuständigkeit vorbehalten; Repository-Konflikte sind `Failed` mit sichtbarer Diagnose.
- Die Dimension heißt **Verarbeitungsmodus**. Beobachtungsweg und Kontomodus sind untergeordnete Dimensionen des klassischen Modus.
- Im smarten Modus ist der Beobachtungsweg implizit GitHub-App; Pull ist deaktiviert.

## 3. Persistenz und Einstellungen

### 3.1 AppSettingService

Datei: `src/Softwareschmiede/Application/Services/AppSettingService.cs`

Relevante vorhandene Schlüssel/Methoden:

- `ScmObservationModeKey`/`GetScmObservationModeAsync`/`SetScmObservationModeAsync`
- `ScmAccountModeKey`/`GetScmAccountModeAsync`/`SetScmAccountModeAsync`
- `ScmMonitoringEnabledKey`/`GetScmMonitoringEnabledAsync`/`SetScmMonitoringEnabledAsync`
- `ScmTriggerKeywordKey`, `ScmDelayKeywordKey`, Prompt-Anhänge
- interner Entwicklungsschalter `SmartOrchestrationInternalEnabledKey` (`scm.orchestration.smart.internal.enabled`) plus Getter/Setter

Es existiert noch kein produktiver Verarbeitungsmodus-Schlüssel, keine smarte Plugin-Auswahl und keine Watermark-/Sequenzmarke eines Moduswechsels.

`AppSetting` ist in `SoftwareschmiedeDbContext` auf `Key` max. 200 und `Value` max. 2000 Zeichen konfiguriert. Daher darf der globale Orchestrierungs-Prompt nicht dort gespeichert werden.

### 3.2 Orchestrierungs-Prompt

Bereits vorhanden aus Schritt 4:

- `src/Softwareschmiede/Domain/Entities/OrchestrationPrompt.cs`
- `src/Softwareschmiede/Application/Services/OrchestrationPromptService.cs`

Die Entität besitzt `Scope` (Global/Project), `ProjectId`, `Content`, `ContentHash`, UTC-Zeitstempel. Der Service implementiert bereits genau ein globales und projektbezogenes Upsert, 64-KiB-UTF-8-Validierung und SHA-256. `GetEffectiveAsync` kombiniert global und projektbezogen, erlaubt Leer/gelöscht. Damit ist die Persistenzbaustelle vorhanden; es fehlt die Settings-Bindung samt verständlicher UI-Ablehnung.

### 3.3 Projekt-/Eventdaten

- `Project` enthält bereits `OrchestrationSessionId`, `OrchestrationPrompt`, `OrchestrationPaused`, `OrchestrationPausedUntilUtc`.
- `ProjectOrchestrationEvent`/`ProjectOrchestrationEventStore` existieren mit Status Pending/Delivered/Processing/Processed, idempotenter EventKey-Aufnahme und monotoner lokaler/serverseitiger Sequenzablage.
- `ProjectOrchestrationAuditService` protokolliert Audit-Ereignisse.
- Ein persistenter Übergangszustand „Abschluss findet statt“ fehlt noch.

## 4. Klassischer Beobachtungs-/Verarbeitungspfad

### 4.1 Pull-/Inbox-Monitoring

Datei: `src/Softwareschmiede/Application/Services/ScmEventMonitoringService.cs`

- `RunOnceAsync` bricht nur ab, wenn SCM-Monitoring deaktiviert ist.
- Danach werden Plugins, verknüpfte Referenzen und aktive Projekt-Repositories gelesen.
- `inboxMode` hängt vom Provider ab (`SupportsScmNotifications` und `AccountMode == Separate`).
- `ScmObservationModeService.IsInboxPullReplacedAsync` entscheidet nur für GitHub, ob der Pull ruht.
- Der Pull bleibt bei GitHub-App bewusst als Absicherung aktiv, solange die Einrichtung nicht bestätigt vollständig ist. Diese konservative Absicherung ist im smarten Modus explizit unzulässig.
- Es werden repository-weite Enumeration und/oder Notifications-Inbox gelesen; daraus entstehen `LinkedReference`/resolved references.
- Pro Referenz und ContentKind werden `ScmObservationCheckpoints` mit `WatermarkUtc`, Fehlercode und Backoff genutzt.
- `ScmEventStore.AcceptBatchAsync` führt klassische Trigger-/Verzögerungs-/Zuweisungslogik aus.
- Am Ende ruft der Dienst `ScmEventOrchestrator.DispatchDueEventsAsync` und verarbeitet damit fällige klassische Ereignisse.
- Ohne Modusgating würde dieser Dienst im smarten Modus weiterlaufen und genau die verbotene Pull-/Inbox-Neuverarbeitung erzeugen.

### 4.2 Klassischer Server-Work-Order-Pull

Datei: `src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs`

- reserviert klassische Transportaufträge (`ConsumerKind.Classic`),
- verarbeitet sie über `ScmWorkOrderEventIngestionService`,
- bestätigt/verwirft serverseitig,
- ruft anschließend `ScmEventOrchestrator.DispatchDueEventsAsync`.

Der Dienst muss im smarten Modus vollständig ruhen, unabhängig von Servererreichbarkeit oder GitHub-App-Status.

### 4.3 Beobachtungsweg-Service

Datei: `src/Softwareschmiede/Application/Services/ScmObservationModeService.cs`

Die Methode liefert `true` nur bei GitHub + Beobachtungsmodus GitHub-App + bestätigt vollständiger Einrichtung. Sonst bleibt Pull aktiv, inklusive Serverausfall/unbestätigter Einrichtung. Dieses Verhalten bleibt für den klassischen Beobachtungsweg korrekt. Der smarte Modus muss vor diesem Entscheidungspfad den gesamten klassischen Dienst ausschließen; eine Umkehr der konservativen Semantik im Service selbst wäre für den klassischen GitHub-App-Weg falsch.

## 5. Smarte Orchestrierung — vorhandene Bausteine

### 5.1 Smart Pull

Datei: `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs`

- läuft zyklisch, wenn Monitoring aktiv und `GetSmartOrchestrationInternalEnabledAsync` wahr ist,
- reserviert ausschließlich `ConsumerKind.SmartOrchestration`,
- überführt Aufträge über `SmartOrchestrationIngestionService`,
- Completed/Failed/NotApplicable werden transportseitig vertragstreu gemeldet,
- Server-/Transportschutz (Protokoll, Consumer-Kind, Lease) ist bereits implementiert.

Es fehlt: produktiver Modus statt internem Schalter sowie ein sichtbarer offener Fehlerzustand bei nicht funktionsfähigem smartem Pfad ohne Pull-Fallback.

### 5.2 Smart Ingestion

Datei: `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs`

- erwartet normalisierte Ereignisse,
- ordnet Repository anhand Plugin/Owner/Name/kanonischem Alias zu,
- behandelt unbekannte/lokal nicht zuständige Repositories als `NotApplicable`,
- behandelt lokale Mehrfachzuordnung oder `UniquenessConflict` als `Failed` mit verständlicher redigierter Diagnose,
- prüft die Absender-Policy `OrchestrationSenderPolicy` fail-closed,
- nimmt erlaubte Ereignisse atomar durable in `ProjectOrchestrationEventStore` auf,
- nutzt bereits `ServerSequence` aus dem Transportauftrag/normalisierten Ereignis.

Auffälligkeit: Zur lokalen `GetEventRepositoryAsync`-Auflösung wird noch `GetScmAccountModeAsync` verwendet. Der Kontomodus ist im smarten Modus keine anwenderwirksame Dimension und sollte dort keine fachliche Auswahl mehr steuern; für die technische API-Auflösung ist ein deterministischer Standard (Benutzerkonto) zu verwenden. Die eigentliche Keyword-/Kontomodus-Auslöseprüfung existiert in diesem Pfad nicht.

### 5.3 Session/Host

Dateien:

- `ProjectOrchestrationSessionManager.cs`
- `ProjectOrchestrationSessionHost.cs`
- `ProjectOrchestrationMcpSessionService.cs`

Vorhanden:

- Session-Wiederherstellung nach Neustart,
- Start des internen MCP-Servers,
- Start der nativen Copilot-CLI mit `--additional-mcp-config` und Autonomous-Flags,
- durable Turn-Aufzeichnung, SQLite-basiertes Delivered→Processing bei Batch-Zustellung,
- Echte-Turn-Ende-Erkennung über `session_end` + MCP-Assistant-Usage,
- Recovery offener Processing-Ereignisse beim Sessionaufbau.

Fehlend für Schritt 7:

- expliziter kontrollierter Drain-Modus („Abschluss findet statt“),
- Abbruch neuer Zustellungen bei Moduswechsel,
- persistenter Übergangszustand und Übergangsdienst.

Wichtig: Laufende CLI/Aufgaben werden über andere Subsysteme gesteuert und dürfen beim Moduswechsel nicht berührt werden; die Orchestrierungs-CLI-Session selbst soll dagegen kontrolliert enden.

### 5.4 Interner MCP und Prompt-Composition

- `OrchestrationMcpServer` ist als Singleton registriert und nutzt STDIO/Loopback-Transport.
- `OrchestrationPromptComposer` kombiniert effektive Prompts, Repository-/Bot-/Eventkontext.
- `ProjectOrchestrationMcpSessionService` stellt projektgebundene MCP-Werkzeuge bereit.

Diese Bausteine benötigen für Schritt 7 nur geringe Anpassungen, sofern der Übergang sauber in Host/Manager integriert wird.

## 6. Plugin- und Zertifizierungsfundament

- Copilot-Zertifizierungsbericht: `docs/features/...schritt-1.../copilot-orchestration-certification.json`
- PluginId: `github-copilot-cli`, Agent `Copilot`, erfolgreiche Version `1.0.125`
- `src/Softwareschmiede.Infrastructure/Plugins/CopilotOrchestrationPlugin.cs` besitzt `CertifiedVersion = "1.0.125"` und `ProtocolVersion = 1`.
- `CopilotNativeExecutableResolver` löst nur native `copilot.exe` auf; npm/cmd-Shims sind nicht zulässig (fail-closed).
- `CopilotInteractiveOrchestrationPlugin.CanHandle` verweigert andere Agenten.
- Eine allgemeine runtimefähige Zertifizierungsregistry/Validierung, die „aktuelle erfolgreiche Zertifizierung“ für Settings-Gating prüft, existiert noch nicht als dedizierter Service.

Die lokale Prüfung in dieser Arbeitsumgebung zeigt: `copilot --version` meldet `GitHub Copilot CLI 1.0.125.` und der native Executable-Pfad existiert.

## 7. GitHub-App- und Migrationsdiagnose

### Status

Modelle in `src/Softwareschmiede/Application/Services/GitHubAppAdminModels.cs`:

- `GitHubAppAdminConnectionsStatus` mit Total/Complete/Incomplete/IsComplete
- `GitHubAppAdminResult<T>` mit Fehlerarten MissingRemoteConnection, Unauthorized, ServerUnavailable usw.

### Migration

`GitHubAppAdminMigrationDiagnostics` enthält je Verbindung:

- `IsConfigured`, `MetadataError`, `RequiresMigration`,
- je EventType `CanDeliver`, `HasRequiredPermission`, `IsWebhookSubscribed`, `Observed`, `MissingRequirements`.

`SettingsViewModel.RefreshGitHubAppMigrationDiagnosticsAsync` lädt diese Daten bereits und zeigt sie in einem Expander. Das smarte Gating kann daraus eine verständliche Verweigerung ableiten. „Migration erfüllt“ ist nur belegt, wenn die Anfrage erfolgreich ist, mindestens eine Verbindung vollständig konfiguriert ist und keine konfigurierte Verbindung Migration/Metadatafehler/fehlende Zustellfähigkeit zeigt.

### Repository-Konflikte

`RepositoryUniquenessService` bietet `GetConflictsAsync` und markiert historische Mehrfachzuordnungen über `GitRepository.UniquenessConflict`. Es existiert bereits ein sichtbarer Konfliktdialog in der Projektverwaltung. Für smartes Gating reicht eine globale Existenzprüfung unaufgelöster Konflikte mit handlungsorientierter Meldung.

## 8. Settings-UI und ViewModel

### 8.1 View

Datei: `src/Softwareschmiede.App/Views/SettingsView.xaml`

Vorhanden im Automatisierung-Tab (ab ca. Zeile 390):

- Überschrift `SCM-Überwachung`
- Checkbox „Repository-Ereignisse überwachen“ (`AutomationMonitoringToggle`)
- Expander „Aufgaben ausführen“ mit klassischem Kontomodus (`ScmAccountModeCombo`), Trigger-/Verzögerungskeyword, Prompt-Anhängen
- Beobachtungsweg-Combo (`ScmObservationModeCombo`) mit Hint
- GitHub-App-Setup und Migrationsstatus-Expander
- PullRequest-/Issue-/Remote-Status-Optionen

Es gibt noch keinen sichtbaren Verarbeitungsmodus-Schalter, keine smarte Plugin-Auswahl, keinen globalen Orchestrierungs-Prompt-Editor und keine smarten Blockade-/Runtimehinweise.

### 8.2 ViewModel

Datei: `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`

Vorhanden:

- Kontomodus-/Beobachtungsweg-Optionen und Selected-Properties
- Sichtbarkeitsproperties für Keyword-/Prompt-/Separate-Account-Felder
- `RefreshGitHubAppSetupStatusAsync` und `RefreshGitHubAppMigrationDiagnosticsAsync`
- Validierung `ValidateScmAccountMode`, `ValidateScmTriggerKeyword`, `ValidateScmDelayKeyword`
- `SaveAsync` speichert klassische SCM-Einstellungen, ObservationMode/AccountMode und Prompt-Anhänge.

Fehlend:

- Modusoptionen mit exakt „Klassische Überwachung“ und „Smarte Orchestrierung“,
- Sichtbarkeitsumschaltung klassisch/smart,
- Aktivierungsprüfung vor Persistenz,
- Speicherung des globalen Prompts über `OrchestrationPromptService`,
- smarte Plugin-Auswahl,
- Übergangsaufruf beim Moduswechsel,
- UI-Hinweis bei Verweigerung statt stiller Dokumentation,
- sichtbarer smarter Runtime-Fehlerzustand.

## 9. Wasserzeichen/Neuverarbeitung

Klassische Watermarks sind streuende `ScmObservationCheckpoints`:

- repository enumeration keys,
- content keys je Referenz/Kind,
- notifications inbox keys.

Beim Rückwechsel von smart nach klassisch müssen Ereignisse nicht erneut verarbeitet werden, die während smarten Betriebs entstanden/verarbeitet wurden. Zwei Schutzmechanismen sind nötig:

1. Persistente smarte Sequenz-/Eventmarke unter Nutzung der serverseitigen `ServerSequence`/EventKey-Daten aus Schritt 3 als Nachweis des Verarbeitungsstands.
2. Ein globaler Umschaltzeitpunkt als unterer Watermark für alle pull-/timestamp-basierten klassischen Lesevorgänge. Weil einzelne Checkpoints fehlen können, genügt das nachträgliche Hochsetzen vorhandener Watermarks nicht; die Berechnung von `sinceUtc` muss bei fehlendem/älterem Checkpoint den Umschaltzeitpunkt berücksichtigen.

Die betroffenen Berechnungen liegen in `ScmEventMonitoringService` (content SinceUtc, notifications SinceUtc) und `ScmCheckpointSupport.EnumerateRepositoryAsync` (repository enumeration SinceUtc). Der Helper ist intern statisch und braucht daher einen optionalen Watermark-Floor-Parameter oder vergleichbare Erweiterung.

## 10. Migrationen

Aktuellste Migrationen enden bei `20261213072145_AddOrchestrationMcpServer`. Für Schritt 7 ist voraussichtlich mindestens ein persistenter Projekt-Übergangszustand nötig. Der eigentliche Modus kann als kleiner Skalar in `AppSettings` liegen und braucht keine Tabellenmigration. Ein Fehlen des Schlüssels bedeutet klassische Überwachung; das ist die geforderte Migration bestehender Installationen. Der interne Schritt-6-Entwicklungsschalter sollte nicht als paralleler produktiver Modus fortbestehen; sinnvoll ist eine einmalige kompatible Interpretation/Migration nur für interne Teststände, während reguläre Altinstallationen klassisch bleiben.

## 11. Testlandschaft und relevante bestehende Tests

Relevante Testdateien:

- `ScmWorkOrderPullServiceTests.cs`
- `ScmSmartWorkOrderPullServiceTests.cs`
- `SmartOrchestrationIngestionServiceTests.cs`
- `ProjectOrchestrationSessionManagerTests.cs`
- `ProjectOrchestrationSessionHostTests.cs`
- `OrchestrationPromptServiceTests.cs`
- `SettingsViewModelTests.cs`
- diverse FlaUI-Settings-E2E-Tests in `src/Softwareschmiede.Tests/E2E/`

E2E-Regeln: FlaUI-Tests müssen konsolidiert werden; Screenshots sind Pflicht; danach muss jede produzierte Bilddatei einzeln visuell geprüft und in `test-results.md` dokumentiert werden. Dialog-/Panel-Tests sollen geometrische Bounds-Assertions enthalten.

Test-Ausführung in dieser Sandbox zwingend:

- vorher vollständiger Build,
- synchroner Vordergrundlauf von `dotnet test`,
- inline `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`,
- stabile Lane: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`,
- bei DB/Migration zusätzlich IntegrationTests,
- niemals `Softwareschmiede.App.exe` beenden.

## 12. Architekturrisiken und offene Entwurfsfragen

1. **Drain-Korrektheit:** Der Host darf laufende Turns nicht abbrechen, aber nach Turn-Ende keine neue Batch zustellen. Der Moduswechsel muss nicht-blockierend und trotzdem nachvollziehbar sein.
2. **Crash während Drain:** Persistenter Zustand ist nötig; ein perfekter Resume-Pfad bei Prozessabbruch mitten im Turn ist schwierig, weil der externe Turnzustand nicht sicher rekonstruierbar ist. Der Mindestvertrag ist: laufende Verarbeitung wird nicht aktiv abgebrochen und keine neuen Ereignisse werden zugestellt.
3. **Sichtbarer Fehlerzustand:** Es existiert noch keine Fehlerstatus-Infrastruktur speziell für smarte Laufzeit. Ein leichter Singleton-Status plus Settings-Anzeige ist naheliegend; optional Log/Diagnose. Er muss bei Server-/App-Störung offen bleiben und darf nie Pull-Fallback auslösen.
4. **Zertifizierung:** Es gibt noch keine allgemeine Registry. Für v1 ist ein fokussierter Copilot-Zertifizierungsprüfer ausreichend: bekannte Plugin-ID, zertifizierte Version, native Auflösung, Versionsprobe. Die Auswahl muss nicht-zertifizierte Plugins gar nicht anbieten.
5. **UI-Async-Verhalten:** Die Gating-Diagnosen benötigen Remote-Status und können Serverlatenz haben. Sie müssen vor dem Speichern geprüft oder nach dem Laden aktualisiert werden; Verweigerung muss eindeutig sein.
6. **Promptspeicherung:** Der Editor muss UTF-8-Bytegrenze statt Zeichenlänge verwenden; `OrchestrationPromptService` lehnt bereits verständlich ab, UI muss dies vorab/final anzeigen.
7. **Kein parallel Produkt-/Dev-Schalter:** Der interne Schalter darf die verbindliche Zweimodusemantik nicht unterlaufen. Bestehende Schritt-6-Tests müssen auf den produktiven Modus umgestellt oder die interne Bedeutung sauber migriert werden.
