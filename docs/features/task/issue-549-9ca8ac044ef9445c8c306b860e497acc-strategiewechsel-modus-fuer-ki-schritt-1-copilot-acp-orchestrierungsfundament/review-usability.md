# Usability-Review — Schritt 1: Copilot-ACP-Orchestrierungsfundament

## Anwendbarkeitsentscheidung

Ein klassisches Usability-Review mit Oberflächenabnahme ist für diesen Schritt **nicht anwendbar**, weil bewusst kein UI-Benutzerfluss entstanden ist:

- Es wurden keine XAML-Dateien, ViewModels, Dialoge, Ribbon-Aktionen, Einstellungen oder sichtbaren Statusmeldungen geändert.
- Die neue Orchestrierungsinfrastruktur ist technische Grundlage und noch nicht in den fachlichen Projektverarbeitungsweg eingehängt.
- Der klassische Copilot-/Devin-/ACP-Verarbeitungsweg bleibt unverändert.
- Es gibt keine neue anwenderseitige Konfiguration; `SOFTWARESCHMIEDE_COPILOT_EXE` ist ein rein technischer Auflösungsmechanismus und keine Produkt-Einstellung.

## Indirekte Anwenderwirkung

Die einzige anwenderwahrnehmbare Auswirkung ist dokumentarisch: README, Release Notes und die Hilfeseite erklären den neuen technischen Grundstein ausdrücklich als noch nicht aktivierte Projekt-Orchestrierung. Dadurch wird keine falsche Erwartung an einen neuen Bedienfluss erzeugt.

Die technische Dokumentation benennt die Sicherheitsgrenzen verständlich: native CLI, privates minimales `COPILOT_HOME`, leeres Repo-fernes Arbeitsverzeichnis, Umgebungs-Whitelist, interner MCP-Server, harte Werkzeug-Allowlist und fail-closed Zertifizierung.

## Ergebnis

Nicht anwendbar im Sinne einer UI-/Interaktionsabnahme; keine Usability-Mängel. Für spätere Schritte, in denen die Orchestrierung anwenderseitig ausgelöst oder konfiguriert wird, ist ein vollständiges Usability-Review erneut verbindlich.
