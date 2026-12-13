# Anforderung – Schritt 4: Datenhaltungs- und Integritätsgrundlagen der App

Quelle: `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/project-plan.md`, Abschnitt „Schritt 4" (wörtlich verbindlich), sowie `inventory/app-contract-decisions.md`.

## Ausgangslage / Problem

- Ein Repository kann heute mehreren Projekten zugewiesen werden; die Auflösung bei der Ereignisaufnahme benutzt stille `candidates[0]`-Willkür.
- `AppSetting.Value` ist auf 2000 Zeichen begrenzt und damit für Orchestrierungs-Prompts ungeeignet.
- Es gibt keinen projektbezogenen durable Ereignisspeicher und kein projektbezogenes Audit-Schema.

## Ziel

1. **Repository-Eindeutigkeit** auf Datenbankebene über die kanonisierte Repository-Adresse (eigene normalisierte Spalte, bestehender Kanonisierungsbaustein `IScmRepositoryAliasNormalizer`). Verständliche UI-Ablehnung bei Anlage/Zuweisung/Import. Altinstallationen mit Mehrfachzuordnungen dürfen nicht scheitern: Konflikte sichtbar und auflösbar, betroffene Repositories bis dahin nicht eindeutig zugeordnet. Archivierung gibt eine Adresse nicht frei.
2. **Projekt-Orchestrierungsdaten**: persistierte SessionId, projektbezogener Orchestrierungs-Prompt, projektbezogene Pause.
3. **Prompt-Speicherarchitektur**: globaler Prompt als eigene Entität nach `PromptTemplate`-Muster (unbegrenztes Textfeld, `UpdatedUtc`, Versions-/Hash-Info), niemals in `AppSetting.Value`; projektbezogener Prompt als eigene Spalte/1:1-Tabelle mit unbegrenztem Textfeld. 64-KiB-UTF-8-Validierung mit verständlicher Ablehnung statt Trunkierung; leer ist zulässig.
4. **Projektbezogener durabler Ereignisspeicher**: normalisierte Ereignisse inkl. (ggf. trunkierter) Rohpayload (256 KiB, SHA-256 vor Trunkierung), Batch-/Verarbeitungsstand (vorgehalten, zugestellt, in Verarbeitung, abgeschlossen), lokale monotone lückenlose Zustellsequenz je Projekt (neustartfest), serverseitige Sequenz als Herkunfts-/Korrelationsfeld.
5. **Projektbezogenes Audit-Schema** gemäß Vertrag: `ProjectId` + normalisierte Repository-Korrelation als Pflichtfeld (indiziert), Session-Kennung/`CliRunId`, Batch-/Ereignis-ID, Werkzeugname, `requestId`, redigierte Parameter, Bestätigungs-/Konfliktkennung, Ergebnis/Fehlercode, Zeitpunkt, Korrelations-ID — ohne Geheimnisse.

## Akzeptanzkriterien

- Doppelte Repository-Zuordnung (projektübergreifend, abweichende URL-Schreibweise) technisch verhindert und in UI verständlich abgelehnt; Importpfade eingeschlossen; FlaUI-E2E mit Screenshot-Nachweis (konsolidiert).
- Migrationstests: Bestandsdatenbanken mit/ohne Mehrfachzuordnungen migrieren fehlerfrei; Konflikte sichtbar und auflösbar; betroffene Repositories bis dahin nicht in der Orchestrierung.
- Projekt-Felder persistiert und über Service les-/schreibbar; globale Prompt-Entität nach PromptTemplate-Muster; 64-KiB-Validierung testbelegt (Ablehnung, keine Trunkierung); keine Prompttexte in `AppSetting.Value`.
- Ereignisspeicher durable (Neustart-Test), Batch-/Verarbeitungsstand nachvollziehbar, lokale Sequenz strikt monoton/lückenlos/neustartfest, serverseitige Sequenz nachweisbar.
- Audit-Schema angelegt und nutzbar; Repository-Korrelation Pflichtfeld und indiziert (Migrationstest).
- Bestehende Tests grün; klassischer Modus unverändert.

## Scope-Ausschlüsse (aus Projektplan, bestätigt)

- Interner MCP-Server (Schritt 5), produktive Session (Schritt 6), Modus-Schalter (Schritt 7) und Projekt-UI für Orchestrierung (Schritt 8) sind nicht Teil dieses Schritts.
- Der Verarbeitungsmodus bleibt klassisch; keine produktive Nutzung des Ereignisspeichers durch eine Orchestrierungs-Session.
