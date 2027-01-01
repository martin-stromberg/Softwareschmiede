# Code-Review – Schritt 4 (App-Datenhaltung/Integrität)

Durchgeführt im selben Agentenkontext (dokumentierte Abweichung: verschachtelte Subagenten stehen in dieser Ausführungsumgebung nicht zur Verfügung); die Prüfung erfolgte gegen die verbindlichen Vorgaben aus `project-plan.md` und `inventory/app-contract-decisions.md` sowie den Repo-Regeln (CLAUDE.md).

## Geprüfte Kernpunkte und Befunde

1. **Repository-Eindeutigkeit**
   - `RepositoryCanonicalizer`: Endform pluginunabhängig stabil — der gefundene Inkonsistenzfall (Kurzalias `owner/repo` erhielt ohne geladenes Plugin keinen Hostanteil) wurde im Lauf behoben (`EnsureDefaultHost`, genau-zwei-Segmente-Regel mit Doppelpunkt-/Punkt-Ausschluss) und ist durch Tests belegt.
   - `RepositoryUniquenessService.EnsureAssignableAsync` prüft über **alle** Zeilen inkl. konfliktmarkierter und archivierter Projekte — lückenlos, weil der gefilterte Index allein nicht ausreichen würde.
   - `ScmWorkOrderEventIngestionService`: keine `candidates[0]`-Willkür mehr; Mehrfachkandidaten oder konfliktmarkierte Zeilen erzeugen eine verständliche Failed-Konfliktdiagnose — Verhaltensänderung ist genau die geforderte.
   - Importpfad (`ProjectListViewModel`) nutzt denselben zentralen Anlagepfad `AddRepositoryAsync`.

2. **EF-/Migrationsregeln**
   - Migration ausschließlich per `dotnet ef migrations add` erzeugt; Unix-Millis-Konverter, Enums als Text und Legacy-deutsche Spaltennamen-Pinning eingehalten; neue Tabellen/Spalten in englischer Benennung (kein Legacy-Bestand).
   - Gefilterter Unique-Index `[CanonicalAddress] IS NOT NULL AND [UniquenessConflict] = 0` ist migrationsverträglich mit Mehrfachzuordnungs-Altbeständen; Backfill ist bewusst idempotenter C#-Startbackfill statt SQL, weil die Kanonisierung Plugin-Normalisierer und Fallback-Logik erfordert — in der Projekthilfe dokumentiert.
   - Enum-Konverter für den Batch-Status prüft unbekannte Werte fail-closed (Wurf statt stiller Annahme).

3. **Prompt-Speicherarchitektur**
   - 64 KiB als UTF-8-Bytegrenze, Ablehnung statt Trunkierung, leer = „kein Prompt"; globaler Prompt als eigene Entität mit SHA-256 und `UpdatedUtc`; Test bewegt sich nachweislich oberhalb des 2000-Zeichen-`AppSetting`-Limits ohne dessen Tabelle zu berühren.
   - Kennungsgrenzen (128 Zeichen) werden beim Audit und der SessionId service-seitig durchgesetzt.

4. **Ereignisspeicher**
   - Sequenzvergabe unter Transaktion mit `MAX+1` und datenbankseitigem zusammengesetztem Eindeutigkeitsindex — auch bei Rennbedingungen kann keine doppelte Sequenz entstehen (Unique-Verletzung statt Lücke/Duplikat).
   - Trunkierung zerreißt keine UTF-8-Multibyte-Sequenzen (Fortsetzungsbyte-Rücklauf); Hash vor der Trunkierung — durch Test mit absichtlich grenzüberschreitendem Multibyte-Aufbau belegt.
   - `CompleteBatch`/`MarkBatchProcessing` wirken ausschließlich auf den jeweiligen Batch; Batch-Obergrenze 32 service-seitig erzwungen.

5. **UI/Usability-relevante Codepfade**
   - Fehlerbanner in der Projektdetailansicht war zuvor schlicht nicht vorhanden — ohne diesen Eingriff wären alle verständlichen Ablehnungen unsichtbar gewesen; als echte Usability-Lücke im Lauf geschlossen (AutomationId statt Name-Override, damit der Text lesbar bleibt).
   - `RemoveRepositoryAssignment` bestätigt rückfragepflichtig und benennt, dass das Repository selbst bestehen bleibt.

## Verbleibende bewusste Abweichungen/Risiken

- **SQLite-Referenzverhalten des gefilterten Index:** SQLite unterstützt gefilterte Indizes nativ (partial indexes) — die Migration ist SQLite-spezifisch formuliert, was dem einzigen produktiven Provider der App entspricht.
- Der Start-Backfill kanonisiert ohne Plugins geladene Fallback-Fälle best-effort; dank `EnsureDefaultHost` ist die Endform dennoch pluginunabhängig stabil. GHES-Instanzen mit punkt-losem Hostnamen und Zwei-Segment-Aliasen sind ein dokumentierter theoretischer Grenzfall (in der Praxis haben GHES-Hosts FQDN-Form).
- Keine offenen Critical/High-Befunde.
