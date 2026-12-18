# Planprüfung – Schritt 4

Status: **Plan vollständig**

## Prüfung gegen die Akzeptanzkriterien des Projektplans

| Akzeptanzkriterium | Abgedeckt durch |
|---|---|
| Doppelte Zuordnung technisch verhindert + verständliche UI-Ablehnung + Importpfade + FlaUI-E2E konsolidiert | Plan §2 (Service-Prüfung + gefilterter DB-Unique-Index), §4, §5 E2E |
| Migrationstests mit/ohne Mehrfachzuordnungen, Konflikte sichtbar/auflösbar, nicht in Orchestrierung | Plan §2 Backfill + §5 Migrationstests; Ingestion-Failed-Diagnose |
| Projekt-Felder SessionId/Prompt/Pause persistiert + Service les-/schreibbar; globale Entität nach PromptTemplate-Muster; 64-KiB-Validierung; nichts in AppSetting | Plan §1 Schema, §3 Services, §5 Tests |
| Durabler Ereignisspeicher, Neustart-Test, Batch-Stand, monotone lückenlose Sequenz, Serversequenz als Korrelationsfeld | Plan §1 `ProjectOrchestrationEvents`, §3 EventStore, §5 Tests |
| Audit-Schema, Repository-Korrelation Pflichtfeld indiziert, Migrationstest | Plan §1 `ProjectOrchestrationAuditEntries`, §3, §5 |
| Bestandstests grün, klassischer Modus unverändert | Plan §5; klassische Auftragsarten/Pfade unverändert, einzige Verhaltensänderung ist die geforderte Konfliktauflösung statt `candidates[0]` |

## Hinweise (keine Lücken)

- Der gefilterte Unique-Index ist der einzige migrationsverträgliche Weg, DB-Eindeutigkeit mit konflikttragenden Altbeständen zu vereinen; die Service-Prüfung über **alle** Zeilen (inkl. konfliktmarkierter) verhindert neue Duplikate lückenlos.
- Prompt-Größenmessung in UTF-8-Bytes (nicht Zeichen), weil die Grenze „64 KiB UTF-8-Text" lautet.
