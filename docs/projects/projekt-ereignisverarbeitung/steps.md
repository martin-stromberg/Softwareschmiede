# Entwicklungsschritte – Projekt Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Branch: `projekt-ereignisverarbeitung`

| # | Titel | Abhängigkeiten | Branch | Status | Verifikation |
|---|-------|----------------|--------|--------|--------------|
| 1 | Per-Projekt-Schalter für die smarte Orchestrierung (Vorlauf) | Keine | `projekt-ereignisverarbeitung-schritt-1-projekt-schalter` | Abgeschlossen | Abgenommen (`schritt-1-abnahme.md`) |
| 2 | Serverseitige Ereignisbereitstellung ohne lautlosen Verlust — Backfill-Horizont und abgesichertes Deployment | 1 | `projekt-ereignisverarbeitung-schritt-2-server-ereignisbereitstellung` | Implementiert — lokale AKs 1–9 nachgewiesen (`schritt-2-nachweis/`), externe Verifikation AK10 ausstehend | AK10 offen (`pending-verification.md`) |
| 3 | Zuverlässiger Abruf und ehrliche Aktivierung der smarten Orchestrierung | 2 | `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf` | Abgeschlossen | Abgenommen lokal (`schritt-3-abnahme.md`); AK6 extern ausstehend |
| 4 | Verarbeitungskontinuität des Orchestrierungs-Hosts — inklusive Turn-Überwachung | 3 | `projekt-ereignisverarbeitung-schritt-4-host-kontinuitaet` | Abgeschlossen | abgenommen |
| 5 | Korrekte Projektzuordnung, deterministische Worker-Ausführung, Ende des NotApplicable-Loops | 3 | `projekt-ereignisverarbeitung-schritt-5-projektzuordnung` | Abgeschlossen | Abgenommen (`schritt-5-abnahme.md`) |
| 6 | Generischer Prompt-Vertrag — verankerter Ergänzungsprompt, Orchestrierer-Skill-Brücke, Kennzeichnung | 3, 4, 5 | `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag` | Abgeschlossen | Abgenommen (`schritt-6-abnahme.md`); externe Skill-/CLI-Verifikation offen (`pending-verification.md`) |
| 7 | Orchestrierer-Batching — gesammelte Zustellung anstehender Ereignisse | 6 | `projekt-ereignisverarbeitung-schritt-7-batching` | Abgeschlossen | Abgenommen (`schritt-7-abnahme.md`) |
| 8 | Erstellung des Event-Behandlungs-Skills im Nutzerinterview | 6 | `projekt-ereignisverarbeitung-schritt-8-event-skill` | Abgeschlossen | Abgenommen 2026-12-22 (`schritt-8-abnahme.md`) |
| 9 | End-to-End-Nachweis im Sample-Calculator-Repository | 6, 7, 8 | `projekt-ereignisverarbeitung-schritt-9-end-to-end` | Offen | ungeprüft |
| 9b | GitHub-Schreibwerkzeuge und Delegations-Vertragsaufklaerung im Orchestrierungs-MCP-Vertrag | 9 | `projekt-ereignisverarbeitung-schritt-9b-mcp-github-write` | Abgeschlossen | Abgenommen mit Residuen, alle behoben (`residuen-nacharbeit.md`); externe GitHub-Fernwirkung offen |
| 10 | Modernisierter Redesign der Orchestrierungs-Oberflaechen (Google Stitch) | 9 | `projekt-ereignisverarbeitung-schritt-10-ui-redesign` | In Nacharbeit | Abgenommen mit Residuen; resx-Nacharbeit (M1-M4) in Umsetzung; Sichtpruefung durch Anwender offen |
| 11 | Zustandskonsistenz der Ereignisbehandlung — Zustandsmaschine im Skill, Rekonstruktionspflicht beim Wiederanlauf | 9 | `projekt-ereignisverarbeitung-schritt-11-zustandskonsistenz` | Abgeschlossen | Abgenommen durch Haupt-Session 2026-12-22; Residuum niedrig: rebuilt-Zweig traegt Verpflichtung nur ueber Skill-Verweis; Endwirkung erst beim naechsten realen Wiederanlauf beobachtbar |
| 12 | Unbeaufsichtigte ACP-Sessions: Auto-Response-Pfad für Permission-Requests statt Verhungern (Issue #598) | 6 | `projekt-ereignisverarbeitung-schritt-12-permission-autoresponse` | Gemergt — staging-PR ausstehend | unabhängige Abnahme + Residuen-Nacharbeit abgeschlossen |
