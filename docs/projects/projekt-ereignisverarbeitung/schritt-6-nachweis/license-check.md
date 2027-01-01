# Lizenzprüfung – Schritt 6 (Generischer Prompt-Vertrag)

## Änderungen an Abhängigkeiten in diesem Schritt

**Keine.** Der Schritt führt keine neuen NuGet-Pakete, keine Versionsänderungen und keine sonstigen externen Abhängigkeiten ein. Verifiziert über `git diff` der Projekt-/Abhängigkeitsdateien (`*.csproj`, `*.props`, `*.targets`): keine Einträge.

Die Umsetzung verwendet ausschließlich vorhandene Projektbestandteile und .NET-Bordmittel:

- Prompt-Zusammensetzung und Session-Host: vorhandene Anwendungsdienste,
- Skill-Spiegelung: `System.IO` und die vorhandene private Orchestrierungslayout-Ablage,
- Testsimulation: der bereits im Repository enthaltene `Softwareschmiede.AcpTestServer`,
- Tests: vorhandenes xUnit-/FluentAssertions-Fundament.

## Quellcode-Nutzung

Es wurde kein externer Quellcode eingefügt; alle neuen Dateien und Änderungen sind Eigenentwicklung unter der Projektlizenz. Der vom Anwender optional bereitgestellte Orchestrierungs-Skill ist ausdrücklich kein Anwendungsbestandteil und wird von der Anwendung weder erzeugt noch inhaltlich verwaltet.

## Fazit

**Keine Lizenzrisiken. Keine Handlung erforderlich.** Da keine Abhängigkeiten geändert wurden, entfallen Lizenztext-Sammlung, Auslieferungsprüfung neuer Pakete und Abhängigkeitsdokumentation.
