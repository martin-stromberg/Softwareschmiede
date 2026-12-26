# Ausstehende externe Verifikationen — Schritt 19

**Stand:** 2026-12-26

## Offene Einträge

### 1. AK-4 — Produktive Bereinigung und kontrollierter Neustart (Anwenderaktion)

- **Fehlende Voraussetzung:** Die Bereinigung des produktiven Benutzer-PATH und der kontrollierte
  Neustart der produktiven Orchestrierung können nur der Anwender durchführen — das Produkt
  verändert die Benutzer-Registry bewusst niemals selbst, und die produktive Installation ist
  keine Testumgebung.
- **Verantwortlicher Verifikationsschritt:** Anwender führt `repair-orchestration-path.ps1`
  (Desktop) aus bzw. bestätigt die bereits erfolgte Bereinigung, startet die Anwendung vollständig
  neu und prüft den kontrollierten Wiederanlauf der Orchestrierung im Sample-Calculator (oder
  bestätigt dessen bereits beobachtetes Funktionieren).
- **Zwischenstand 26.12.:** Der HKCU-Benutzer-PATH enthielt bei der Abschlussprüfung **keine**
  `orchestration-sessions`-Einträge mehr (selbst ausgelesen:
  `powershell Get-ItemProperty HKCU:\Environment Path` — bereinigt); die echte Devin-Installation
  (`%LOCALAPPDATA%\devin\cli\bin`) ist weiterhin korrekt eingetragen. Ob die Bereinigung bereits
  über das Reparaturskript erfolgte und ob der produktive Wiederanlauf seither beobachtet wurde,
  ist anwenderseitig zu bestätigen.
- **Status:** offen.
- **Konsequenz:** Issue #604 bleibt geöffnet; kein Commit dieses Schritts trägt ein
  Closing-Keyword (`Refs #604` nur als Referenz).
