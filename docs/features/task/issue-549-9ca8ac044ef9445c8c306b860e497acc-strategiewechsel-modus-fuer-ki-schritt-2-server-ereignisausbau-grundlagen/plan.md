# Umsetzungsplan – Schritt 2

## 1. Geteiltes Ereignismodell

- `ScmReferenceKind` um `SecurityAlert`/`WorkflowRun` erweitern (nur anhängen).
- Additive `ScmNormalizedEvent`-Modelle in `ScmEvents.cs` ergänzen: Version, eventKey, deliveryId, eventType/kind/Diskriminatoren, repository inkl. default_branch, owner, installation, sender, reference, occurredAt, Akteure, body/rawPayload/rawPayloadTruncated/rawPayloadSha256 sowie PR-, Security- und Workflow-Kontext. `ScmEventObservation` erhält optional `NormalizedEvent` als letzten Konstruktorparameter.
- `ScmWorkOrderDto` bleibt äußerlich kompatibel; Altclient-JSON ignoriert neue Felder, Neuclient liest fehlende Felder mit Defaults.

## 2. Payloadgrenzen und Serverpersistenz

- Rohpayload in `GitHubWebhookIngestionService` vor Transformation auf 256 KiB trunkieren; SHA-256 immer über Originalpayload bilden; `RawPayloadTruncated` persistent ergänzen.
- EF-Migration im StatusServer erzeugen.

## 3. Transformer und Mapping

- Transformer auf alle 13 Typen erweitern; unbekannte Aktionen und leere Review-Bodies bleiben Unsupported, aber durable.
- Legacy-Kombinationen erzeugen exakt dieselben `ContentKey`/`EventKey` wie bisher; zusätzlich wird ein normalisiertes Modell eingebettet.
- Zustandsereignisse erhalten inhaltslose Beobachtungen mit neuen Referenzarten und eigenem, in `NormalizedEvent.EventKey` abgelegtem Schlüssel. `ScmEventObservation.EventKey` berücksichtigt diesen Schlüssel, sodass Dedup/Pull konsistent bleibt. Für Workflow enthält der Schlüssel `workflow_run.id` + `run_attempt`.
- Vollständiger Mindestdatenvertrag inklusive Rohpayload (max. 256 KiB), Hash und deliveryId wird bei jedem unterstützten Event gefüllt.

## 4. Kompatibilität/Pullvertrag

- Neuclient deklariert `eventContractVersion=2` beim Pending-Abruf; Server liefert neue Typen nur an Clients mit dieser Fähigkeit. Alte Clients ohne Parameter erhalten nur die drei bisherigen Kombinationen. Das HTTP-Protokoll bleibt v1; das eingebettete Ereignismodell trägt `eventContractVersion=2`.
- App-Ingestion gibt nicht klassisch verarbeitbare/keine Issue-/PR-Textbeobachtungen deterministisch als `NotApplicable` frei, ohne Fehler oder Remote-Zugriff. Damit ist der Transport nachweisbar, aber klassischer Kern bleibt unverändert.
- Mischstandtests: neues DTO gegen altem JSON, altes JSON gegen neue DTO-Struktur, gefilterte Altclient-Sicht und Neuclient-Sicht.

## 5. Migrationsdiagnose

- GitHub-App-Metadaten (`GET /app` mit JWT) um Berechtigungen/Events auswerten; zusätzlich empfangene Webhook-Typen je Connection aus `GitHubWebhookDeliveries` lesen.
- Neuer Admin-Endpunkt liefert je Anbindung Fähigkeiten: Berechtigung konfiguriert, Subscription konfiguriert, Webhook beobachtet, zustellbar, fehlende Anforderungen und manuelle Schritte.
- App-Adminclient/Service erweitern; Einstellungen zeigen im GitHub-App-Abschnitt eine verständliche Diagnose mit benannten fehlenden Rechten/Webhooks und Migrationsweg.
- Einrichtungs-/GitHub-Ereignisdokumentation auf Zielkonfiguration aktualisieren.

## 6. Tests und UI-Nachweis

- Transformer-Tests für alle Typen/Varianten/Pflichtfelder kompakt tabellengetrieben ergänzen.
- Endpointtests: Rohpayload durable, Trunkierung/Hash, check_run/check_suite ohne WorkOrder, Pullfilter alt/neu und App-Pullclient-Deserialisierung.
- App-Unit-Tests für Vertrags-Mischstand und Ingestion unbekannter/neuer Typen.
- Einen konsolidierten FlaUI-E2E in `E2E_RemoteStatusSettings` erweitern bzw. eine einzige neue Methode mit lokalem Loopback-Testserver hinzufügen: nicht migriert -> konkrete Fehlinformation + Screenshot; migriert -> vollständig + Screenshot. Screenshots mit `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR` erzeugen und sichtprüfen.

## 7. Abschluss

Build, stabile Testlane, StatusServer- und Integrationstests, Formatierung, Lizenzcheck, Hilfe/Release Notes/README, Review-Artefakte, finaler Commit ohne Push/Merge und ohne `Closes #549`.
