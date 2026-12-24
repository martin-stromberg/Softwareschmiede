# Umsetzungsplan — Schritt 3: Persistente Aktivitätserfassung

## Zielbild
`WorkItem.LastActivityUtc` wird als nullable, persistenter UTC-Zeitpunkt der letzten bestätigten Übergabe eines fachlichen Prompts eingeführt. Die Aktualisierung erfolgt zentral über einen Aktivitätsrecorder, der eine atomare Maximum-Aktualisierung in `WorkItemService` ausführt. Nur die fachlichen Aufrufschichten rufen den Recorder nach erfolgreichem `Handover` auf.

## Umsetzungsreihenfolge
1. **Domänenmodell und EF-Mapping**
   - `WorkItem.LastActivityUtc` als `DateTimeOffset?` ergänzen und im DbContext mit `NullableUnixMillisConverter` mappen.
   - Migration per `dotnet ef migrations add AddWorkItemLastActivityUtc -p src/Softwareschmiede` erzeugen.
   - Migration prüfen und nicht destruktiv mit Backfill-SQL `LastActivityUtc = COALESCE(LetzterCliStartUtc, ErstellungsDatum)` ergänzen; `Down` entfernt nur die neue Spalte.
   - Näherung und Grenze in der Migration und Hilfedoku dokumentieren.
2. **Zentrale monotone Aktivitätsmechanik**
   - `WorkItemService.TryAdvanceLastActivityUtcAsync` als atomare conditional SQL-Aktualisierung implementieren: nur `NULL` oder kleinerer persistierter Wert wird auf den neuen Unix-ms-Wert gesetzt; keine Read-Modify-Write-Schleife.
   - `IWorkItemActivityRecorder` + produktive Implementierung einführen. Der Recorder nimmt unmittelbar nach bestätigter Übergabe die aktuelle UTC-Zeit, löst einen Scope/WorkItemService auf und ruft die atomare Maximum-Aktualisierung. Singleton-tauglich, damit UI, Hintergrunddienste und Orchestrierung denselben Mechanismus nutzen.
   - DI-Registrierung in `App.xaml.cs` und den SCM-Testservices.
3. **Aufrufschichten verdrahten**
   - Manueller ACP-UI-Pfad: `AcpSessionViewModel` optional mit Recorder und Aufgaben-ID ausstatten; `TaskDetailView.xaml.cs` übergibt beides aus dem eingebetteten Detail-ViewModel. Nach erfolgreichem `Handover` aufzeichnen.
   - Promptvorlagen: `TaskDetailViewModel.SelectPromptTemplateAsync` nach erfolgreichem `Handover` aufzeichnen.
   - Zeitsteuerung: `PromptScheduleDispatchService` nach erfolgreichem `Handover` aufzeichnen; bestehender Planabschluss bleibt an bestätigte Übergabe gebunden.
   - SCM generischer Pfad und Issue-Aufbereitung: `ScmEventOrchestrator` nach erfolgreichem `adapter.WritePromptAsync` aufzeichnen. Kanalproben bleiben in den Adaptern und erhalten keinen Recorder-Zugriff.
   - Orchestrierung: `OrchestrationExecutionGateway` nach erfolgreichem `Handover` aufzeichnen; `false`/Busy/ausbleibende Übergabe bleibt ohne Aktivität und ohne `delivered`.
   - `WriteInputAsync` und Session-Inneres bleiben bewusst unverändert.
4. **Tests**
   - SQLite-/Integrationstest der atomaren Monotonie und 1-ms-Persistenz.
   - Migrationstest nach `MigrationTestSql`-Muster: vorherige Migration anfahren, repräsentative Aufgaben einfügen, Zielmigration ausführen, Backfill für `LastCliStartUtc`- und `CreatedAt`-Fälle prüfen; Upgrade ohne Datenverlust.
   - Unit-/Integrationstests je Schicht: manueller ACP-Pfad, Promptvorlage, Zeitsteuerung, generischer SCM-Pfad und Issue-Aufbereitung stichprobenartig, Orchestrierungs-Gateway/MCP.
   - Negativtests: fehlgeschlagene Übergabe, Busy-Ablehnung, Zugriffsprobe, `WriteInputAsync`, Ausgaben/Heartbeats/Statuswechsel und Laufende verändern den Wert nicht.
   - Bestehende Zeitsteuerungs-/SCM-Semantiktests prüfen bzw. gezielt für Busy und spätere Turn-Fehler ergänzen.
5. **Dokumentation**
   - Hilfedokumentation der Aktivitätssemantik inklusive ausdrücklichem Ausschluss direkter Konsolen-Tastatur-/Paste-Eingaben und der Backfill-Näherung.
   - README/Release Notes nur im tatsächlich relevanten Umfang aktualisieren.

## Teststrategie
Vor jedem Testlauf vollständige Solution bauen. Stabile Lane synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`; Integrationstests des betroffenen Projekts ergänzend. Formatprüfung mit `dotnet format Softwareschmiede.slnx --verify-no-changes`.

## E2E-Tests
Keine UI-Änderung; laut verbindlichem Projektplan ist kein E2E-Nachweis erforderlich.

## Offene Punkte
Keine.

## Scope-Klärung
### Scope-Ausschlüsse
- Keine UI-Änderung — Status: bestätigt durch Projektplan.
- Direkte Konsolen-Tastatur-/Paste-Eingaben zählen nicht als Aktivität — Status: bestätigt durch Vorgehensentscheidung 2.
- Sortierumstellung erfolgt erst in Schritt 4 — Status: bestätigt durch Projektplan.
