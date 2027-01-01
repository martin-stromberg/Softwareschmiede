# Plan — Schritt 7: Globaler Verarbeitungsmodus-Schalter

## 1. Scope-Klärung

**Verarbeitungseinheit:** global genau ein persistierter Verarbeitungsmodus der Anwendung. Es gibt keinen projekt- oder repositoryspezifischen Modus.

**Auslösendes Ereignis für einen Übergang:** erfolgreiches Speichern der Einstellungen mit geändertem Verarbeitungsmodus. Der Schlüssel allein ist nicht der gesamte Übergang; ein expliziter Übergangsdienst setzt Watermark/Sequenzstand und startet den kontrollierten Orchestrierungsabschluss.

**Sichtbarer Effekt:** In den Einstellungen sind nur moduspassende Optionen sichtbar. Klassisch bleiben Kontomodus, Beobachtungsweg, Keywords und klassische Prompt-Anhänge sichtbar. Smart sind Plugin-Auswahl, globaler Orchestrierungs-Prompt sowie GitHub-App-/Migrations-/Konflikt-/Zertifizierungs- und Laufzeitstatus sichtbar. Verweigerte Aktivierung zeigt eine konkrete handlungsorientierte Meldung.

**Umgang mit fehlenden Objekten:**

- fehlender Moduswert: klassische Überwachung (Migration bestehender Installationen);
- fehlende Plugin-Auswahl: Copilot (`github-copilot-cli`) als einziges v1-zertifiziertes Plugin, sofern die Zertifizierung aktuell nachweisbar ist;
- fehlender globaler Prompt: leer, zulässig;
- fehlende/nicht bestätigbare GitHub-App-Diagnose oder Konflikte: smarte Aktivierung wird verweigert; im bereits aktiven smarten Betrieb entsteht ein sichtbarer offener Fehlerzustand ohne Pull-Fallback.

**Bewusster Scope-Ausschluss:** Die projektbezogene Session-Einsicht, Zwischenprompts, Projekt-Prompt-Editor, Pause-UI und Audit-UI sind Schritt 8. Schritt 7 legt nur den benötigten persistenten Übergangszustand und die technische Statusabbildung „Abschluss findet statt“ an. Dieser Ausschluss steht bereits verbindlich so im Projektplan; es gibt keine zusätzliche Einschränkung gegenüber der Anforderung.

## 2. Fachliche und technische Entwurfsentscheidungen

### 2.1 Modusmodell und Persistenz

- Neues Enum `ScmProcessingMode` mit `ClassicMonitoring = 0` und `SmartOrchestration = 1`.
- Neuer AppSetting-Schlüssel `scm.processing.mode`, numerisch persistiert.
- Fehlender/unbekannter Wert ⇒ klassisch. Damit ist keine Datenmigration für reguläre Bestandsinstallationen nötig.
- Der interne Schritt-6-Schalter wird nicht als paralleler produktiver Modus fortgeführt. Für interne Alt-/Teststände darf er nur dann einmalig als smart interpretiert werden, solange noch kein expliziter produktiver Moduswert existiert; nach dem ersten Speichern ist der produktive Schlüssel allein führend. Reguläre Installationen ohne internen Schalter bleiben klassisch.
- Neuer AppSetting-Schlüssel `scm.processing.orchestration.plugin` für die smarte Plugin-ID.
- Neuer AppSetting-Schlüssel `scm.processing.classic.resume-watermark-utc` (Unix ms) als globaler unterer Watermark des pull-/timestamp-basierten klassischen Wegs.

### 2.2 Smarte Verarbeitungsmarke

Neue Entität `ProjectOrchestrationStreamWatermark`:

- `StreamKey` und `StreamKeySha256` (eindeutig),
- `ProjectId`,
- `LastServerSequence`,
- `LastEventKey`,
- `UpdatedUtc`.

`SmartOrchestrationIngestionService` aktualisiert nach erfolgreicher durabler Aufnahme (auch bei idempotentem Duplikat) monoton die höchste bekannte serverseitige Sequenz je logischem Ereignisstrom (`ProviderInstallationKey`, Host, RepositoryId). Diese Tabelle ist der durable Nachweis der smart verarbeiteten Sequenz-/Eventmarke. Der fachliche Schutz vor klassischer Neuverarbeitung ergänzt ihn durch die Consumer-Trennung und den Umschalt-Watermark.

### 2.3 Übergangszustand

- Neues Enum `ProjectOrchestrationTransitionState` (`None`, `Completing`).
- Neues persistiertes Feld `Project.OrchestrationTransitionState` plus EF-Migration.
- Fachlicher Anzeigetext für `Completing`: exakt **„Abschluss findet statt“**.
- EF-Migration erzeugt die neue Spalte und die Watermark-Tabelle; AppSettings brauchen keine Migration.

### 2.4 Zentrale Modus-/Übergangslogik

Neuer scoped Service `ScmProcessingModeService`:

- `GetModeAsync`
- `ValidateSmartActivationAsync(pluginId)`
- `ChangeModeAsync(targetMode, pluginId)`

`ValidateSmartActivationAsync` sammelt alle zutreffenden Verweigerungsgründe statt nur den ersten:

1. GitHub-App-Status nicht erfolgreich abrufbar oder `IsComplete == false`.
2. Migrationsdiagnose nicht erfolgreich abrufbar, keine konfigurierte Verbindung, `MetadataError`, `RequiresMigration` oder benannte `MissingRequirements` an relevanten EventTypes. Ein lediglich noch nicht beobachtetes `CanDeliver` ist für sich allein kein Verweigerungsgrund, solange die Rechte-/Webhook-Diagnose keine fehlenden Voraussetzungen meldet.
3. mindestens ein `GitRepository.UniquenessConflict`.
4. Plugin unbekannt/nicht zertifiziert oder installierte Copilot-Version ungleich `1.0.125`/native Auflösung fail-closed.

`ChangeModeAsync`:

- smart ⇒ zuerst vollständiges Gating; bei Verweigerung keine Persistenzänderung;
- klassisch ⇒ zulässig;
- smart→klassisch: setzt Modus, Pluginstand und Umschalt-Watermark und ruft anschließend `ProjectOrchestrationSessionManager.BeginControlledCompletionAsync`;
- klassisch→smart: setzt Modus/Plugin erst nach erfolgreichem Gating;
- Ergebnisobjekt enthält Erfolg, alten/neuen Modus und Verweigerungsgründe.

### 2.5 Plugin-Zertifizierung

Neuer Service `OrchestrationPluginCertificationService` hinter einer Schnittstelle:

- v1-Katalog enthält ausschließlich `github-copilot-cli` („GitHub Copilot CLI“) mit zertifizierter Version `1.0.125`; Grundlage ist der erfolgreiche Zertifizierungsbericht aus Schritt 1.
- fail-closed native Auflösung über `CopilotNativeExecutableResolver`;
- Versionsprobe direkt über native `copilot.exe --version` ohne Shell/Shim und mit Timeout;
- Erfolg nur bei exakter Version `1.0.125`.
- Die UI zeigt nur den zertifizierten Katalogeintrag; nicht zertifizierte Plugins werden nicht erst wählbar.

### 2.6 Harter Pull-/Inbox-Ausschluss

- `ScmEventMonitoringService.RunOnceAsync`: nach Prüfung des globalen Monitoringschalters sofort Rückkehr bei `ScmProcessingMode.SmartOrchestration` — vor Pluginauflösung, Inbox, Enumeration, Issue-Erkennung und `DispatchDueEventsAsync`.
- `ScmWorkOrderPullService.RunOnceAsync`: sofort Rückkehr bei smartem Modus; keine klassische Consumer-Deklaration.
- `ScmSmartWorkOrderPullService`: produktiver Modus statt internem Schalter; weiterhin nur `ConsumerKind.SmartOrchestration`.
- `ProjectOrchestrationSessionManager.IsEnabledAsync`: produktiver Modus statt internem Schalter.
- `ScmObservationModeService` bleibt fachlich klassisch/konservativ unverändert; der smarte Modus verhindert den klassischen Pfad bereits vorher.

### 2.7 Sichtbarer smarter Laufzeitfehler

Neuer singleton `SmartOrchestrationRuntimeStatus`:

- thread-sicherer aktueller offener Fehlertext samt `SinceUtc`;
- `ReportError` bei fehlender Remote-Verbindung, ungültiger Server-URL, Server-Kommunikationsfehler oder nicht unterstützter Protokollversion im smarten Pfad;
- `Clear` erst nach erfolgreichem smarten Pull-Abruf;
- Settings zeigen den Zustand im smarten Bereich sichtbar an. Zusätzlich bleibt das bestehende Logging bestehen.
- Kein Fehlerzustand verändert den Modus oder aktiviert Pull.

### 2.8 Kontrollierter Moduswechsel

`ProjectOrchestrationSessionManager` erhält `BeginControlledCompletionAsync`:

- findet Projekte mit persistierter SessionId oder nicht abgeschlossenen/vorgehaltenen Orchestrierungsereignissen,
- markiert sie `Completing`,
- stellt sicher, dass ihr Host existiert,
- ruft `host.BeginControlledCompletion()` und weckt ihn,
- blockiert nicht auf das Turn-Ende.

`ProjectOrchestrationSessionHost`:

- neue idempotente `BeginControlledCompletion`-Markierung;
- ein bereits laufender Prompt/Turn wird nicht abgebrochen;
- vor jeder neuen Batchbildung prüft der Host Pause, persistenten Transition-State und die in-memory Drain-Markierung;
- bei `Completing` wird keine neue Batch aus bisher niemals zugestellten Pending-Ereignissen mehr gebildet; ausgenommen sind ausschließlich Pending-Ereignisse mit durable `RedeliveryUncertaintyMarker`, weil diese bereits zugestellt/in Verarbeitung waren und nach Kommunikationsfehler oder App-Neustart verbindlich abgeschlossen werden müssen. `CreateDeliveryBatchAsync` erhält dafür einen Recovery-Filter;
- nach Rückkehr des aktuellen Turns bzw. nach Abschluss dieser Recovery-Zustellungen endet die Host-Schleife;
- im kontrollierten Ende werden Agentensession und MCP-Zugang entsorgt, der Projektstatus wieder auf `None` gesetzt und ein Audit-Lifecycle-Eintrag geschrieben;
- laufende Aufgaben/CLI-Ausführungen anderer Subsysteme werden nicht berührt.

`RestoreSessionsAsync`:

- im smarten Modus wie bisher;
- zusätzlich/im klassischen Modus werden Projekte mit `Completing` als Drain-Hosts wiederhergestellt, damit ein App-Neustart den Übergangszustand nicht unsichtbar liegen lässt. Bereits laufende externe Turn-Verarbeitung nach einem harten Prozessabbruch kann nicht sicher fortgesetzt werden; der durable Speicher bleibt führend und der Fehler bleibt auditierbar. Diese technische Grenze wird dokumentiert, ändert aber nichts am normalen kontrollierten Übergang ohne Prozessabbruch.

### 2.9 Watermark gegen klassische Neuverarbeitung

- Beim smart→klassisch-Wechsel wird der aktuelle UTC-Zeitpunkt in `scm.processing.classic.resume-watermark-utc` gespeichert.
- Alle klassischen `sinceUtc`-Berechnungen erhalten diesen Floor:
  - Content-Checkpoints in `ScmEventMonitoringService`,
  - Notifications-Inbox in `ScmEventMonitoringService`,
  - repository-weite Enumeration in `ScmCheckpointSupport.EnumerateRepositoryAsync` durch optionalen Floor-Parameter.
- Fehlende oder ältere Einzel-Watermarks dürfen niemals vor den Umschaltzeitpunkt zurückfallen. Die bisherige Lookback-Logik bleibt zusätzlich bestehen, aber der effektive Startpunkt ist `max(einzelner Checkpoint-Lookback, Umschaltzeitpunkt)`.
- Unit-Tests weisen nach, dass vor dem Umschaltzeitpunkt/smart verarbeitete Ereignisse nicht erneut gelesen/verarbeitet werden und dass die Stream-Watermark-Tabelle die monotone ServerSequence enthält.

### 2.10 Einstellungen-UI

Neue Datei `ScmProcessingModeOptions.cs` mit exakt:

- „Klassische Überwachung“
- „Smarte Orchestrierung“

In `SettingsView.xaml` im Automatisierung-Tab oberhalb der bisherigen SCM-Details:

1. ComboBox `ScmProcessingModeCombo` mit AutomationProperties.Name „Verarbeitungsmodus“.
2. Klassischer Container `ClassicScmOptionsPanel` um Kontomodus/Trigger/Verzögerung/Prompt-Anhänge/Beobachtungsweg.
3. Smarter Container `SmartOrchestrationOptionsPanel` mit:
   - ComboBox `OrchestrationPluginCombo` (nur zertifizierte Plugins),
   - mehrzeiliger `OrchestrationPromptBox` mit AutomationProperties.Name „Globaler Orchestrierungs-Prompt“,
   - sichtbarem UTF-8-Limit-Hinweis/64-KiB-Validierung,
   - `SmartOrchestrationGateText` für Voraussetzungen/Verweigerung,
   - `SmartOrchestrationRuntimeErrorText` für offenen Laufzeitfehler,
   - weiterhin sichtbarem GitHub-App-Setup/Migrationsbereich.
4. `IsClassicProcessingMode` / `IsSmartProcessingMode` steuern Sichtbarkeit sofort bei Auswahl; ungültige Kombinationen können gar nicht gleichzeitig sichtbar sein.

In `SettingsViewModel`:

- Laden: Modus, Plugin, globalen Prompt über `OrchestrationPromptService`, Runtime-Status.
- Auswahländerung aktualisiert nur Sichtbarkeit; Persistenz erfolgt ausschließlich über Speichern.
- Speichern:
  - UTF-8-Bytegrenze vorab prüfen; bei Überschreitung verständlich abbrechen, nicht trunkieren;
  - smarte Auswahl über `ScmProcessingModeService.ChangeModeAsync` validieren/persistieren;
  - bei Verweigerung `ErrorMessage` und `SmartOrchestrationGateText` setzen, bisherige wirksame Persistenz nicht ändern, andere Einstellungen nicht teilweise als erfolgreich melden;
  - bei Erfolg Prompt in `OrchestrationPromptService.SetAsync` speichern;
  - klassische untergeordnete Einstellungen bleiben erhalten, auch wenn sie im smarten Modus ausgeblendet sind.
- Nach dem Speichern werden Status-/Sichtbarkeitsanzeigen aktualisiert.

## 3. Testplan

### 3.1 Unit-/Integrationstests Modus und Gating

Neue/erweiterte Tests:

1. `AppSettingService` fehlender Modus ⇒ klassisch; explizit persistierter smart/klassisch wird gelesen; interner Legacy-Schalter ohne expliziten Modus ist kompatibel, aber nach explizitem Speichern nicht mehr führend.
2. `ScmProcessingModeService` smarte Aktivierung erfolgreich bei vollständiger App, erfüllter Migration, keinen Konflikten und gefakter erfolgreicher Zertifizierung.
3. Negative Gating-Tests je Grund:
   - Status nicht vollständig,
   - Statusabfrage ServerUnavailable,
   - Migration erforderlich/MetadataError/fehlende Zustellfähigkeit,
   - `UniquenessConflict = true`,
   - falsches Plugin/unzertifizierte Version.
   Erwartet: Verweigerung, alle relevanten Gründe verständlich, persistenter Modus unverändert.
4. Prompt-Service bleibt führend: UI/ViewModel-Test speichert >64 KiB nicht und zeigt Ablehnung; gültiger Prompt landet in `OrchestrationPrompts` und nicht in `AppSettings`.
5. Migrationstest/Schema-Test: neue Spalte/Tabelle im ModelSnapshot und SQLite-Einsatz migrieren; bestehende DB ohne Modus bleibt klassisch.

### 3.2 Unit-/Integrationstests harter Ausschluss und Watermark

6. `ScmEventMonitoringService` erzeugt im smarten Modus keine Pull-/Inbox-/Enumerationsaufrufe und ruft `DispatchDueEventsAsync` nicht auf — auch wenn ObservationMode InboxPull ist oder die GitHub-App nicht bestätigt ist.
7. `ScmWorkOrderPullService` führt im smarten Modus keinen HTTP-Pending-Abruf aus.
8. `ScmSmartWorkOrderPullService` läuft im smarten Modus und deklariert ausschließlich SmartConsumer; im klassischen Modus kein Abruf.
9. Watermark-Test: gesetzter `resume-watermark` wird bei Content-, Inbox- und Repository-Enumeration als unterer `sinceUtc`-Floor verwendet; fehlende Einzelwatermarks fallen nicht auf `null`/Vollhistorie zurück.
10. Smart-Ingestion aktualisiert `ProjectOrchestrationStreamWatermark` monoton: niedrigere/ältere Sequenz reduziert den Stand nicht, höhere Sequenz inklusive EventKey wird gespeichert; Duplikat ist idempotent.

### 3.3 Unit-/Integrationstests Moduswechsel

11. Smart→klassisch ruft `BeginControlledCompletionAsync`, setzt Watermark und persistiert klassisch.
12. Host-Happy-Path: Während `SendPromptAndWaitTurnEndAsync` blockiert, wird Drain gestartet; Projektstatus ist `Completing`/Anzeigetext „Abschluss findet statt“; nach Turn-Ende wird der aktuelle Batch abgeschlossen, kein weiterer Pending-Event zugestellt, Host endet, Agent/MCP-Session wird entsorgt, Status wird `None`.
13. Negativtest: ein weiteres Pending-Event desselben Projekts wird nach Drain nicht zugestellt (Promptaufrufanzahl bleibt unverändert); laufende Aufgaben-/CLI-Dienste werden nicht aufgerufen oder abgebrochen.
14. Neustarttest: Projekt mit `Completing` wird im klassischen Modus als Drain-Host wiederhergestellt; keine neue Batchbildung.

### 3.4 ViewModel-Tests

15. Default/Altbestand: `SelectedProcessingMode` ist „Klassische Überwachung“, klassische Sichtbarkeit wahr, smarte falsch.
16. Auswahl smart zeigt smarte Optionen sofort und blendet Kontomodus/Beobachtungsweg/Keyword/Prompt-Anhänge aus, ohne bereits zu persistieren.
17. Speichern smart bei Gating-Verweigerung: Fehlermeldung sichtbar, wirksamer Modus weiter klassisch.
18. Speichern gültiger Prompt: `OrchestrationPromptService` wird verwendet; `AppSettings` enthält keinen Prompttext.
19. Pluginliste enthält nur Copilot; ein nicht zertifizierter Eintrag kann nicht ausgewählt werden.

### 3.5 Konsolidierte FlaUI-E2E-Tests und Abnahme

Ein konsolidierter Testlauf/eine minimale Anzahl von Testmethoden, z. B. `E2E_SettingsProcessingModeTests`:

20. **Klassische Ansicht:** App starten, Einstellungen/Automatisierung öffnen, Modus „Klassische Überwachung“ prüfen; Kontomodus/Beobachtungsweg/Keyword sichtbar, smarte Plugin-/Prompt-Felder unsichtbar; Screenshot `settings-mode-classic.png`; Bounds-Assertions innerhalb des ScrollViewer/Tab-Panels.
21. **Smart-Verweigerung:** In kontrolliert unvollständiger Testumgebung smart wählen und speichern; Verweigerungshinweis sichtbar, wirksamer Modus bleibt klassisch; Screenshot `settings-mode-smart-denied.png`.
22. **Smarte Ansicht:** Mit kontrolliert vollständigen Fake-/Testvoraussetzungen (oder auf diesem System mit echter vollständiger App-Anbindung) smart aktivieren; Plugin/Prompt sichtbar, klassische untergeordnete Dimensionen unsichtbar; Prompt speichern; Screenshot `settings-mode-smart.png`.
23. Optional im selben Applauf Rückwechsel klassisch und Nachweis, dass klassische Felder wieder sichtbar sind.

Jede produzierte PNG-Datei wird einzeln mit dem Dateilese-/Bildwerkzeug geöffnet und auf Overflow, abgeschnittenen Text, falsche Breiten und unlesbare Kontraste geprüft. Ergebnis in `test-results.md` unter „Sichtprüfung der Abnahme-Screenshots“. Fehlt ein Screenshot oder die dokumentierte Sichtprüfung, gilt die UI-Abnahme nicht als bestanden.

### 3.6 Ausführungsvorgaben

- Vollständiger Build vor Tests, niemals `--no-build`.
- `dotnet test` synchron im Vordergrund.
- Inline `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`.
- Stabile Lane: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`.
- Zusätzlich relevante Integrationstests und die fokussierten neuen Tests.
- `dotnet format Softwareschmiede.slnx --verify-no-changes` am Ende.
- Bei MSB3027 durch laufende App niemals `Softwareschmiede.App.exe` beenden; Teil-Build dokumentieren und Nutzerinformation eskalieren.

## 4. Dokumentation und Nachweise

- `Docs/help/` um Verarbeitungsmodus, Voraussetzungen, Fehlerzustand ohne Fallback und Moduswechselverhalten ergänzen.
- README nur bei für Anwender relevanter Bedienung knapp ergänzen.
- Release Notes und `changes.log` gemäß Repository-Konvention.
- `test-results.md` mit Build, Testlanes, E2E, Screenshots/Sichtprüfung und etwaigen bekannten Nichtfeature-Fehlern.
- Reviews: `plan-check.md`, später `code-review.md`; Lizenz-/Dokuprüfung dokumentieren.
- Kein Push, kein PR, kein `Closes #549` in Commit-Messages.

## 5. Implementierungsreihenfolge

1. Domain/Enums, AppSettings, Watermark-Entity, Project-Feld, DbContext/Migration.
2. Zertifizierungs-, Modus-/Runtime-Statusdienste und DI-Registrierung.
3. Harte Laufzeit-Gates in klassischen/smarten Diensten; AccountMode-Entkopplung in smart ingestion.
4. Watermark-Floor im klassischen Monitoring.
5. Drain-Zustand in Manager/Host.
6. Settings-ViewModel/XAML.
7. Unit-/Integrationstests, Build, stabile Lane.
8. Konsolidierte FlaUI-E2E, Screenshots, Sichtprüfung.
9. Dokumentation, Reviews, Formatierung, Commit.
