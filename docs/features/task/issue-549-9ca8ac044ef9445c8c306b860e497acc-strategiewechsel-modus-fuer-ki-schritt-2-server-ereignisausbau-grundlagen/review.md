# Plan-Review — Schritt 2: Serverseitiger Ereignisausbau I

## Prüfung des Plans gegen requirement.md

| Anforderung | Umsetzung / Nachweis | Bewertung |
|---|---|---|
| Alle 13 logischen GitHub-Ereignistypen entgegennehmen und verbindlich in das generische SCM-Ereignismodell überführen | `GitHubWebhookEventTransformer` bildet `issues`, `issue_comment`, `pull_request`, `pull_request_review`, `pull_request_review_comment`, `dependabot_alert` und `workflow_run` mit den im Inventar verbindlichen Aktionen auf die 13 logischen Arten ab. `GitHubWebhookEventTransformerExpandedTests` und `GitHubWebhookExtendedEndpointTests` prüfen Typen, Varianten und Pflichtfelder. | Erfüllt |
| Drei bisherige klassische Pull-/Inbox-Kombinationen unverändert | Textbeobachtungen für `issues.opened`, `issue_comment.created` und `pull_request.opened` erzeugen weiterhin denselben `ContentKey`/legacy-`EventKey`; das normalisierte Modell ist lediglich eingebettet. Die App-Ingestion verarbeitet genau diese drei Kombinationen auf dem bisherigen Pfad. | Erfüllt |
| Rechte-/Webhook-Migrationspfad mit Zielkonfiguration und manuellem Weg | `GitHubAppMigrationDiagnosticsService` prüft die sieben relevanten Webhook-Ereignisarten gegen Berechtigungen/Subscriptions aus `GET /app` und bereits beobachtete Zustellungen. `GET /api/admin/github-apps/migration` liefert fehlende Anforderungen und manuelle Schritte. Hilfe und Serverdokumentation beschreiben die Zielkonfiguration; `Checks` bleibt ausdrücklich außerhalb von v1. | Erfüllt |
| Server-/einstellungsseitige Diagnose migriert/nicht migriert mit benannten fehlenden Berechtigungen/Subscriptions | Die App ruft die Diagnose über `GitHubAppAdminClient/Service` ab und zeigt Zusammenfassung, je Ereignis konkrete fehlende Anforderungen sowie die nummerierte manuelle Anleitung im Remote-Übersichtsabschnitt. Konsolidierter FlaUI-E2E mit Screenshots ist grün. | Erfüllt |
| Exakte Abbildung der drei PR-Kommentarformen | Issue-Kommentar am Pull Request, inline review comment und Review-Body werden als `pullRequestCommentAdded` mit den Diskriminatoren `issueComment`, `inlineReviewComment` bzw. `reviewSummary` normalisiert. Leere Review-Bodies bleiben unsupported, aber der Rohbeleg bleibt durable. | Erfüllt |
| PR-close merged true/false, Security-Wiedereröffnungs-/Schließklassen, Workflow-Conclusions | `pullRequestClosed` trägt `merged`; Dependabot `created`, `reintroduced`, `auto_reopened` → opened sowie `fixed`, `dismissed`, `auto_dismissed`, `withdrawn` → closed mit jeweils eigenem `closeReason`; Workflow-Conclusions `failure`, `timed_out`, `startup_failure`, `action_required` → `workflowRunFailed`. | Erfüllt |
| Referenzarten SecurityAlert/WorkflowRun und zustandsbezogene Ereignisse ohne Text | `ScmReferenceKind` und `ScmContentKind` wurden nur am Ende erweitert. Zustandsereignisse haben leeren Text, eigene fachliche EventKeys und vollständige NormalizedEvent-Daten. | Erfüllt |
| Vollständiger Mindestdatenvertrag | Das eingebettete `ScmNormalizedEvent` trägt Vertragsversion, EventKey, deliveryId, eventType/kind/Diskriminatoren, Repository inklusive default_branch und Owner, Installation, Sender, Referenz, occurredAt, typspezifische Akteure und Kontexte sowie transportierte Rohpayload, Hash und Trunkierungsflag. | Erfüllt |
| 256-KiB-Payloadgrenze, SHA-256 vor Trunkierung, Trunkierungsflag | `GitHubWebhookPayloadLimits` begrenzt durable und transportierte Payload auf 256 KiB an einer UTF-8-Zeichengrenze; der SHA-256 wird stets über die vollständige Originalpayload gebildet. EF-Migration und Endpointtests belegen Persistenz und Übertragung. | Erfüllt |
| Additive versionierte Erweiterung und Mischstand in beide Richtungen | `eventContractVersion=2` ist additiv; neuere Felder sind Strings/nullable/optional. Altclients ohne Fähigkeitsparameter erhalten serverseitig nur die drei bisherigen Kombinationen; neue Clients deklarieren Version 2. Wire-Kompatibilitätstests lesen altes/neues JSON in beiden Richtungen. | Erfüllt |
| Alte Apps erhalten unbekannte neue Typen nicht bzw. geben sie sauber frei | Serverseitiger Legacy-Filter verhindert versehentliche Zustellung an Altclients. Neuclients geben nicht klassisch verarbeitbare erweiterte Typen im bisherigen Ingestion-Pfad als `NotApplicable` frei, ohne Fehler oder Remote-Nachladen. | Erfüllt im vereinbarten Schritt-2-Transportrahmen |
| `check_run`/`check_suite` erzeugen keine normalisierten Ereignisse | Beide Typen sind nicht Teil der Supported-Menge; Endpointtests belegen durable Rohablage ohne WorkOrder. | Erfüllt |
| Keine Reconciliation-Erweiterung, Serversequenz, projektbezogener Speicher, smarte Orchestrierung, Absenderprüfung oder Checks | Nicht implementiert; die vorhandenen Reconciliation-/Lease-Mechanismen wurden nicht fachlich erweitert. | Abgrenzung eingehalten |

## Präzisierende Implementierungsentscheidungen

- Der eingebettete Vertragsversionierungsparameter heißt `eventContractVersion`; das HTTP-Protokoll bleibt `/api/scm/work-orders/v1`. Damit ist die Erweiterung additiv und erfordert keine neue Route.
- Für textuelle Legacy-Ereignisse wird der normalisierte `EventKey` bewusst aus der bisherigen Beobachtungsidentität berechnet. Dadurch bleibt Deduplizierung mit bestehenden Aufträgen und Pull-Verhalten kompatibel.
- Für neue zustandsbezogene Ereignisse ist der EventKey fachlich (`github/<art>/<repository>/<nummer>/<aktion>/<zeit>` bzw. Workflow-Run/Attempt/Conclusion), weil es keinen Textkörper als stabilen Inhalt gibt.
- `dependabot_alert` nutzt serverseitig den GitHub-API-Berechtigungsschlüssel `vulnerability_alerts`; die Benutzer-/Dokumentationsbezeichnung bleibt „Dependabot alerts“.
- Ein bereits beobachteter Webhook gilt in der Diagnose als zustellfähig, auch wenn die Live-Metadaten gerade nicht lesbar oder unvollständig sind; die Beobachtung ist der stärkere empirische Nachweis.
- Die App gibt erweiterte Typen im klassischen Kern als `NotApplicable` frei. Das ist für Schritt 2 die vereinbarte ehrliche Transportsemantik; die durable projektbezogene Aufnahme und Endmeldung ist bewusst Schritt 4+ vorbehalten.

## Ergebnis

Bestanden ohne verbleibende fachliche Planlücke.
