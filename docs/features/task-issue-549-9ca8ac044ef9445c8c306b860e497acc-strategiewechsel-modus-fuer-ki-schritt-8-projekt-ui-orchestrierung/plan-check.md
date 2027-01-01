# Planprüfung – Schritt 8 Projekt-UI Orchestrierung

Status: **Plan vollständig**

## Prüfung gegen Anforderung

- Modusabhängige Projekt-UI: in S1 und Umsetzungspunkt 4 abgedeckt.
- Session-Verlauf und aktueller Status: durable Transkripttabelle, Update-Drain, Manager-Snapshot und UI in S1 abgedeckt; Fehler/abschließend/pausiert explizit berücksichtigt.
- Zwischendurch-Prompts: durable Annahme, asynchroner Versand, Host-Sequenzierung nach Turn-Ende, 64-KiB-Ablehnung und fortbestehender Nichtinteraktivitäts-Hinweis in S2 abgedeckt.
- Projektbezogener Prompt: Speichern, Wirksamkeit im Initialprompt, Zurücksetzen/leere Semantik und 64-KiB-Validierung in S3 abgedeckt.
- Pause: manuelle Steuerung, keine Zerstörung laufender Aufgaben, durable Vorhaltung und gebündelte Zustellung nach Ende in S3 abgedeckt.
- Audit: Aktionen/Ablehnungen/Bestätigungen/Lebenszyklus mit Repository- und Batch-Korrelation, filterbar und ohne Zugangsdaten in S4 abgedeckt.
- Klassischer Modus: kein Bereich, explizit in S1.
- FlaUI: ein konsolidierter Test mit minimaler Methodenzahl, geometrischen Assertions und benannten Screenshots; Sichtprüfung Pflicht.

## Testbedarf

Unit-, Host-, ViewModel-, Migrations- und reale FlaUI-E2E-Nachweise sind benannt. Die reale End-to-End-Abnahme erfolgt durch den konsolidierten FlaUI-Lauf gegen die echte WPF-App mit kontrolliertem Test-Agenten. Reine Unit-Tests werden nicht als Ersatz für UI-Nachweise gewertet.

## Risiken und mitigierte Lücken

- ACP-Replay-Duplikate: Replay-Updates werden nicht erneut persistiert; durable Tabelle ist führend.
- Geheimnislecks: nur kuratierte Transkripttexte und bereits redigierte Auditfelder; kein Roh-JSON in der UI.
- Lange Turns: Status bleibt sichtbar, Zwischenprompts werden nicht unterbrechend zugestellt.
- Fehlende Session: Benutzerprompt wird durable angenommen und startet/weckt genau einen Projekt-Host.

Keine offenen Punkte.
