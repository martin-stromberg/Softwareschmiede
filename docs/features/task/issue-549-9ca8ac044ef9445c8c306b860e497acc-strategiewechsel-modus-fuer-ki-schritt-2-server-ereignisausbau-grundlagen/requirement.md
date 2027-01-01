# Anforderung – Schritt 2: Serverseitiger Ereignisausbau I

Quelle: `docs/projects/task/issue-549-.../project-plan.md`, Abschnitt „Schritt 2“ (verbindlich), ergänzt durch `inventory/github-event-mapping.md` und `inventory/app-contract-decisions.md`.

## Ziel

Der StatusServer kann alle 13 logischen GitHub-Ereignistypen entgegennehmen und verbindlich in das generische SCM-Ereignismodell überführen; die App erhält sie über den bestehenden Pull-Transport in einem additiv versionierten Vertrag. Bestehende klassische Pull-/Inbox-Verarbeitung der drei bisherigen Kombinationen bleibt unverändert.

## Teilergebnisse

1. **Rechte-/Webhook-Migrationspfad:** dokumentierte Zielkonfiguration (`Pull request review`, `Pull request review comment`, `Dependabot alert`+Read, `Workflow run`+Actions read; `Checks` nicht in v1), server-/einstellungsseitige Diagnose anhand App-/Installationsmetadaten und eingegangener Webhooks, inklusive benannter fehlender Berechtigungen/Subscriptions und manuellem Migrationsweg.
2. **Verbindliches Mapping:** exakte Abbildung der 13 Typen gemäß Inventar, einschließlich der drei PR-Kommentarformen, PR-close merged true/false, Security-Wiedereröffnungs- und Schließklassen sowie Workflow-Conclusions.
3. **Erweitertes Ereignismodell:** Referenzarten SecurityAlert/WorkflowRun, zustandsbezogene Ereignisse ohne Text, vollständiger Mindestdatenvertrag (repository/default_branch, installation, sender, reference, typspezifische Akteure/Kontextfelder, Rohpayload, Hash, deliveryId, eventKey).
4. **Payloadgrenzen und Kompatibilität:** 256 KiB Trunkierung von Rohpayloads, SHA-256 vor Trunkierung, Trunkierungsflag; additive versionierte Erweiterung, Mischstand in beide Richtungen fehlerfrei; alte Apps erhalten unbekannte neue Typen nicht bzw. geben sie sauber frei.

## Abgrenzung

Keine Reconciliation-Erweiterung, keine monotone Serversequenz/Consumer-Trennung (Schritt 3), kein projektbezogener Ereignisspeicher oder smarte Orchestrierung (Schritte 4+), keine Absenderberechtigungsprüfung (Schritt 6), kein Checks-Scope.

## Verbindliche Akzeptanzpunkte

- Testnachweis aller 13 Typen bis in den App-seitigen Pull-Vertrag, inklusive aller verbindlichen Varianten und Pflichtfelder.
- Migrationsdiagnose migriert/nicht migriert verständlich in Einstellungen; konsolidierter FlaUI-E2E mit Screenshots und dokumentierter Sichtprüfung.
- Durable Rohpayload aller neuen Typen; Trunkierung/Hash testbelegt.
- `check_run`/`check_suite` erzeugen keine normalisierten Ereignisse.
- Mischstand/Vertragstests in beide Richtungen.
- Alle bestehenden Tests bleiben grün.
