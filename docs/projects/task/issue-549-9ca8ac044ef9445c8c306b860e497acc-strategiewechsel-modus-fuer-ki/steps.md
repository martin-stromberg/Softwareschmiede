# Entwicklungsschritte – Projekt Verarbeitungsmodus „Smarte Orchestrierung“ für SCM-Ereignisse

Branch: `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki`

| # | Titel | Abhängigkeiten | Branch | Status |
|---|-------|----------------|--------|--------|
| 1 | Copilot-ACP-Orchestrierungsfundament mit verifizierter Isolation und fail-closed Plugin-Zertifizierung | Keine | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-1-copilot-acp-orchestrierungsfundament` | Fertig |
| 2 | Serverseitiger Ereignisausbau I: GitHub-App-Rechte-/Webhook-Migration, verbindliches Ereignismapping und Mindestdatenvertrag | Keine | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-2-server-ereignisausbau-grundlagen` | Fertig |
| 3 | Serverseitiger Ereignisausbau II: Reconciliation, monotone Sequenz, Consumer-Trennung | 2 | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-3-server-ereignisausbau-reconciliation` | Fertig |
| 4 | Datenhaltungs- und Integritätsgrundlagen der App (Repository-Eindeutigkeit, Prompt-Speicherung, Ereignisspeicher, Audit-Schema) | Keine | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-4-app-datenhaltung-integritaet` | Fertig |
| 5 | Interner MCP-Server mit verbindlichem Werkzeugvertrag, Token-Lebenszyklus, Sicherheitsschranke und Audit-Korrelation | 1, 2, 4 | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-5-interner-mcp-server` | In Arbeit |
| 6 | Produktive projektverankerte Orchestrierungs-Session mit Batch-Zustellung, Absenderprüfung und session/load-Robustheit | 1, 2, 4, 5 | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-6-projekt-orchestrierungs-session` | Fertig |
| 7 | Globaler Verarbeitungsmodus-Schalter mit hartem Pull-/Inbox-Ausschluss und Moduswechsel | 3, 6 | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-7-verarbeitungsmodus-schalter` | Fertig |
| 8 | Projekt-UI: Session-Einsicht, Zwischenprompts, Orchestrierungs-Prompt, Pause, Audit | 6, 7 | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-8-projekt-ui-orchestrierung` | Fertig |
| 9 | End-to-End-Härtung, Upgrade-/Mischstände, Retention, Recovery, Nicht-Ziel-Abnahme, Dokumentation, Gesamtabnahme | 1–8 | `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-9-end-to-end-haertung` | In Arbeit |
