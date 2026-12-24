# Planprüfung

Status: **Plan vollständig**

- Alle Akzeptanzkriterien sind Implementierungs- oder Testelementen zugeordnet: 60-Sekunden-Pull, atomare Claims, Multi-Instanz-Verliererfall, Aufnahme in denselben Ereigniskern, Ausschluss GitHub-spezifischer Payloads, grobe Endstatusmeldung und Lease-Ablauf ohne persistenten Shadow-Zustand.
- Der Plan verwendet `ScmEventStore`, `ScmEventTaskResolver`, Validierung und Orchestrator wieder statt eine Parallelpipeline zu schaffen.
- Der pullspezifische Watermark wird ausdrücklich geschützt; damit bleibt der bestehende Keyword-/Erwähnungsweg unverändert.
- Der kritische Multi-Instanz-Fall „Auftrag gehört zu einem lokal unbekannten Repository“ ist als Release statt Fehler geplant.
- Keine UI-Anforderung vorhanden; FlaUI-E2E ist nicht erforderlich. Der Funktionsnachweis erfolgt über Unit-/Integrationstests der App-Dienste auf echter SQLite-Infrastruktur sowie HTTP-Vertragstests.
