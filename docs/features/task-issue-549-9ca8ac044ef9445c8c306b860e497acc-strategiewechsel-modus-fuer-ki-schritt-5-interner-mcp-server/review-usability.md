# Usability-Review – Schritt 5 (Interner MCP-Server)

## Begründung: Keine UI-Änderung — FlaUI-Tests nicht anwendbar

Dieser Schritt implementiert eine rein interne, maschinelle Schnittstelle (loopback-only
MCP-Server). Es gibt keine neue oder geänderte Benutzeroberfläche, keinen neuen Dialog,
kein neues Ribbon-Element und keine geänderte bestehende Interaktion:

- Kein XAML wurde geändert (verifiziert über `git diff` — ausschließlich C#-/Migrations-/Dokumentationsdateien).
- Der Server wird ausschließlich von der internen Orchestrierungs-CLI (Schritt 6) genutzt,
  niemals direkt vom Anwender.
- Fehlerfälle des Servers sind maschinenlesbare Vertragscodes, keine Anwender-Meldungen.

Daher entfallen FlaUI-E2E-Tests und Screenshots für diesen Schritt; die korrekte
Verarbeitung der Vertragsinhalte ist stattdessen über die HTTP-Ende-zu-Ende-Tests
(`OrchestrationMcpServerTests`) auf Protokollebene abgesichert. Die klassische
Benutzeroberfläche bleibt unverändert und wird durch die vollständig grüne stabile
Testlane (3309 Tests inklusive aller bestehenden FlaUI-Läufe) abgesichert.
