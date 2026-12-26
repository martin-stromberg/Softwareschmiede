# Tests und reale E2E-Abnahme

## Bestehender konsolidierter FlaUI-Test

Datei: `src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs`

`ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` prüft in einer einzigen realen App-Instanz bereits:

1. klassischer Modus verbirgt die Orchestrierungskachel,
2. sicherer deaktivierter Default des Projekt-Schalters,
3. Neustart/Wiederherstellung,
4. Aktivierung der smarten Orchestrierung,
5. Projektchat und Zwischenprompts,
6. 64-KiB-Ablehnung,
7. projektbezogener Prompt,
8. Pause und Batchzustellung,
9. Audit-Liste und Freitextfilter,
10. Deaktivierung.

Der Auditabschnitt nutzt aktuell direkt `OrchestrationAuditList` und `OrchestrationAuditFilter` im Hauptfenster (Zeilen 205–220). Diese Elemente werden mit Schritt 16 aus der Hauptansicht entfernt; der Test muss denselben Aspektumfang über den Ribbon-Button und den Dialog prüfen.

Die Fixture `SeedOrchestrationFixtureAsync` erzeugt zwei repräsentative Auditzeilen (`audit-tool-alpha`, `audit-tool-beta`) mit Batch, Repository, Erfolg und Fehlercode. Sie kann um einen bereits produktiv vorgesehenen Ablehnungs-Typ (`ingestion_sender_policy`, `rejected`) erweitert werden, ohne die Audit-Datenerfassung zu verändern.

## Weitere relevante Tests

- `src/Softwareschmiede.Tests/Application/Services/ProjectOrchestrationInsightFilterTests.cs` deckt den bestehenden Filter- und Übersetzungsmechanismus der Datenquelle ab.
- `src/Softwareschmiede.Tests/App/ViewModels/ProjectDetailOrchestrationPluginStatusTests.cs` deckt das `OrchestrationAuditDisplayItem`-Mapping ab.
- Lokalisierungstests prüfen de/en-Ressourcen; neue Schlüssel müssen den Gleichstand erhalten.

## Hilfsfunktionen der E2E-Infrastruktur

Vorhanden und wiederverwendbar:

- `ClickButton`
- `WaitForElement`
- `WaitForListTextAsync` / `ReadListText`
- `CaptureEvidence`
- `AssertWithinWindow`
- `ScrollElementIntoWindow`

Für den Dialog muss geprüft werden, ob die Hilfsfunktionen windowsübergreifend arbeiten oder ob ein separates Dialogfenster über FlaUI ermittelt werden muss.

## Verbindliche Lanes für diesen Schritt

- reguläre Lane: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` mit inline `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`
- OS-Interface-Lane: `--filter "Category=OsInterface"` mit inline `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`
- vorher vollständiger Build, niemals `--no-build`, niemals bewusst im Hintergrund starten
