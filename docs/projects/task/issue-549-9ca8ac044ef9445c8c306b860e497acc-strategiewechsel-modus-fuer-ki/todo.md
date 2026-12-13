# Projekt-Todo – Strategiewechsel KI-Orchestrierung

Basisbranch: `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki`
Issue: #549

## Phasen

- [x] Branchprüfung
- [x] Verzeichnis/Tracking angelegt
- [x] Einstiegspunkt bestimmt
- [x] Anforderung aufbereitet (`requirement.md`)
- [x] Bestandsaufnahme erstellt (`inventory.md`)
- [x] Projektplan erstellt (`project-plan.md`)
- [x] Offene Punkte geklärt oder als behandelte Annahmen dokumentiert
- [x] Planprüfung vollständig (`project-plan-check.md`)
- [x] Planungscommit erstellt
- [x] Entwicklungsschritte-Tracking angelegt (`steps.md`, `status.html`)
- [x] Entwicklungsschleife abgeschlossen
- [x] Abschluss geprüft und aufgeräumt
- [ ] Abschlusscommit erstellt

## Entwicklungsschleife

- [x] Schritt 1: Copilot-ACP-Orchestrierungsfundament — abgenommen (Runde 2, `acceptance-schritt-1.md`), Merge-Commit `15a21a1f`; Abnahme rückgekoppelt: 4 Runde-1-Abweichungen (archiviert in `acceptance-schritt-1.1.md`) korrekturbehoben und unabhängig bestätigt; reale Zertifizierung 39/39 gegen Copilot CLI 1.0.125, stabile Lane 3235/0/3.
- [x] Schritt 2: Serverseitiger Ereignisausbau I — abgenommen in Runde 1 (`acceptance-schritt-2.md`), Merge-Commit `d80c887e`; 13 Ereignistypen testbelegt durch produktiven HTTP-Webhook-Weg, Vertrag v2 mit Mischstand-Nachweisen, Migrationsdiagnose mit FlaUI-Screenshots, stabile Lane 3243/0/3, StatusServer 281/281, IntegrationTests 464/464.
- [x] Schritt 3: Serverseitiger Ereignisausbau II — abgenommen in Runde 1 (`acceptance-schritt-3.md`), Merge-Commit `5255a32a`; Reconciliation mit Timeline-Normierung, monotone serverseitige Sequenz persistent, Consumer-Trennung fail-closed inkl. Mischstand; StatusServer 291/291, stabile Lane 3243/0/3, IntegrationTests 464/464.
- [x] Schritt 4: Datenhaltungs- und Integritätsgrundlagen der App — abgenommen in Runde 1 (`acceptance-schritt-4.md`), Merge-Commit `7d60ef4f`; Repository-Eindeutigkeit DB-erzwungen mit Kanonisierung, Prompt-Entität statt AppSetting, durabler Ereignisspeicher mit lückenloser monotoner Sequenz, Audit-Schema; stabile Lane 3289/0/3, IntegrationTests 472/472, FlaUI-E2E mit 4 Screenshots.
- [x] Schritt 5: Interner MCP-Server — abgenommen in Runde 2 (`acceptance-schritt-5.md`, Runde 1 mit 8 Abweichungen archiviert in `acceptance-schritt-5.1.md`), Merge-Commit `afaa364c`; Loopback-only-Server, Hash-only-Token, alle 11 Werkzeuge × beide Handshake-Pfade über echten HTTP-Stack testbelegt, Sicherheitsschranke inkl. send_prompt, reale Copilot-Zertifizierung 18/18 gegen realen Server; stabile Lane 3354/0/3, IntegrationTests 474/474.
- [x] Schritt 6: Produktive Orchestrierungs-Session — abgenommen in Runde 2 (`acceptance-schritt-6.md`, Runde 1 mit 1 Abweichung archiviert in `acceptance-schritt-6.1.md`), Merge-Commit `010a7fa1`; reale Copilot-E2E-Kette 11/11 inkl. negativer Werkzeugprüfung, Batch-Zustellung, NodeId-Absenderprüfung, Recovery ohne Ereignisverlust; stabile Lane 3402/0/3 (ein dokumentierter pre-existing Flaky-Bestandtest tritt lastinduziert gelegentlich auf, isoliert grün), IntegrationTests 474/474.
- [x] Schritt 7: Verarbeitungsmodus-Schalter — abgenommen in Runde 2 (`acceptance-schritt-7.md`, Runde 1 mit 2 Abweichungen archiviert in `acceptance-schritt-7.1.md`), Merge-Commit `80f2a95f`; fail-closed Gating, Drain „Abschluss findet statt", Neuverarbeitungsschutz über exakte Event-/Delivery-Marken, FlaUI-E2E mit 3 Screenshots; stabile Lane 3429/0/3, IntegrationTests 474/474.
- [x] Schritt 8: Projekt-UI — abgenommen in Runde 2 (`acceptance-schritt-8.md`, Runde 1 mit 1 Abweichung archiviert in `acceptance-schritt-8.1.md`), Merge-Commit `f066961a`; Session-Einsicht, Zwischenprompts mit FIFO, Projektprompt, Pause, Audit-Einsicht, FlaUI-E2E mit 7 Screenshots; stabile Lane 3436/0/3. Prüfvermerk für Schritt 9: erweiterter FlaUI-E2E (64-KiB-Ablehnung Zwischenprompt) muss dort einmal real grün laufen (Umgebungsblocker gesperrte Desktopsitzung).
- [x] Schritt 9: End-to-End-Härtung — abgenommen in Runde 1 (`acceptance-schritt-9.md`), Merge-Commit `3fddf18f`; Retention (90/30/30/7 Tage) app- und serverseitig retentionfest inkl. Marker-Backfill, COPILOT_HOME-Löschung nur nach durablem Abschluss, Nicht-Ziel-Architekturtests, FlaUI-E2E final real grün (1/1) mit 7 Screenshots; stabile Lane 3446/0/3, StatusServer 292/292, IntegrationTests 474/474.

## Nachbereitung Merge origin/staging

- Merge `9ce5e9bb`: Snapshot-Unions (App/StatusServer), Doku-Unions; semantische Nacharbeiten: ScmConsumerSequences-Backfill per COALESCE gehärtet (Upgrade-Sicherheit), Statistik-Migrationstest-Seeds modellunabhaengig als rohe SQL-Inserts mit realistischem EventJson, eindeutige EventStreamKeys in Catalog-Testseeds. Post-Merge-Verifikation: Build 0 Fehler, stabile Lane 3484/0/3, StatusServer 576/0/4, IntegrationTests 477/477. Tracking-Nachzug: Schritt-5-Status in steps.md.

## Hinweise

- Der Anwender hat klargestellt, dass die vom `project`-Skill vorgesehenen Unteragenten zu verwenden sind.
- Dieses Projekt wird aufgrund der SCM-Event-Anweisung zusätzlich in einem Pull Request gegen `staging` abgeschlossen; Push und PR sind hier ausdrücklich Teil des Auftrags.
