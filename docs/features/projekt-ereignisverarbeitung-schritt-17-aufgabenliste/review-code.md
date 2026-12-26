# Code-Review (Schritt 17)

Geprüfter Änderungsumfang (`git diff` gegen Basis):

| Datei | Art | Umfang |
|-------|-----|--------|
| `src/Softwareschmiede.App/App.xaml.cs` | geändert | +1 Parameter (MCP-Server-Injektion in die Aufzeichnungs-Factory) |
| `src/Softwareschmiede/Infrastructure/Orchestration/RecordingOrchestrationAgentBackend.cs` | geändert | +37 (test-only MCP-Zugangspublikation) |
| `src/Softwareschmiede/Infrastructure/Orchestration/RecordingOrchestrationAgentBackendFactory.cs` | geändert | +2 Parameter-Durchreiche |
| `src/Softwareschmiede.Tests/E2E/McpOrchestratorClient.cs` | neu | 121 Zeilen, reiner Testcode |
| `src/Softwareschmiede.Tests/E2E/E2E_OrchestratedTaskList.cs` | neu | ~450 Zeilen, zwei konsolidierte FlaUI-E2E-Szenarien |

## Produktivcode

1. **Test-only-Aktivierung ist garantiert**: Die Aufzeichnungs-Factory wird in `App.xaml.cs`
   ausschließlich im Zweig `SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG != null` erzeugt. Die
   Zugangsdatei landet neben dem Aufzeichnungslog im temporären Fixture-Verzeichnis des
   Testlaufs — kein Pfad in Produktivkonfigurationen, kein Secret-Leak (der Bearer-Token verlässt
   den Loopback-Testrechner nicht und die Datei wird mit dem Fixture verworfen).
2. **Atomare Publikation**: Der Zugang wird über eine temporäre Datei + `File.Move(.., overwrite)`
   veröffentlicht — der wartende Test kann keine halb geschriebene Datei lesen. Serialisierung und
   Log-Anhang unter demselben `_sync`-Lock wie die übrige Aufzeichnung. Einmaliger
   `mcp-access-published`-Eintrag macht die Publikation im Aufzeichnungslog nachvollziehbar.
3. **Parameter-Kompatibilität**: Die neuen Parameter sind optional mit `null`-Standard —
   bestehende Testaufrufer der Factory/des Backends (Schritte 13–16) bleiben unverändert lauffähig
   (bestätigt durch die grünen Bestandstests der Orchestrierungs-E2E-Suite in der OS-Interface-Lane).
4. **Async-Korrektheit**: `StartSessionAsync` wird mit `ConfigureAwait(false)` erwartet; die
   Methode war zuvor synchron-`Task.FromResult`, ist jetzt echtes async ohne Kontextbedarf —
   kein Deadlock-Risiko im WPF-Prozess, da kein UI-Kontextbezug besteht.
5. **Semantik-Parität**: Die produktiven Backends registrieren denselben sessionbezogenen
   MCP-Zugang beim Agentenprozessstart; die Aufzeichnungsnaht bildet genau diesen Vertrag ab,
   statt einen abweichenden Testweg zu erfinden. Bei wiederholten Sessionstarts wird die
   Zugangsdatei überschrieben — entspricht dem produktiven Neu-Start.

## Testcode

1. **Echter Vertragsweg**: `McpOrchestratorClient` spricht unverändertes JSON-RPC über HTTP mit
   Bearer-Authentifizierung — initialize, tools/call, Fehlerformat. Keine Interna-Umgehung:
   Die einzige Naht ist das Lesen der Zugangsdaten, nicht der Aufruf selbst.
2. **Bestätigungsvertrag korrekt abgebildet**: Neue requestId + `confirm:true` + `confirmationId`
   nach `CONFIRMATION_REQUIRED` (verifiziert gegen `OrchestrationMcpToolServiceTests`); die
   IDEMPOTENCY_CONFLICT-Falle derselben requestId ist im Kommentar begründet.
3. **Vertragsgetreue Dedupe-Erwartung**: ALREADY_ACTIVE bei laufender Wiederverwendung ist der
   dokumentierte stabile Vertrag (unit-abgesichert); der E2E prüft zusätzlich die DB-Eindeutigkeit
   und die Listen-Eindeutigkeit (`Assert.Single`).
4. **FlaUI-Konsolidierung**: Zwei Methoden decken alle Aspekte ab; Laufzeit gesamt ~37 s.
   Klickwiederholende Navigation (`NavigateToProjectsWithSidebar`) ist gegen Vordergrund-
   Interferenz gehärtet und begründet, warum `EnsureNavigationExpanded` hier nicht verwendet wird.
5. **Credential-Hygiene (Szenario B)**: Maschinen-Credentials werden vorher gelesen und im
   `finally` exakt restauriert (inkl. Löschen, wenn sie vorher nicht existierten).
6. **Ressourcen**: `JsonDocument`-Antworten werden in `using` verwendet; Fixture/DB-Kontexte
   mit `await using`; der MCP-Client ist `IDisposable` und wird disposed.

## Befunde

Keine offenen Befunde. Geringfügige, bewusst in Kauf genommene Eigenschaft: Das Überschreiben der
Zugangsdatei bei Session-Neustarts bedeutet, dass ein Test den Zugang der zuletzt gestarteten
Session erhält — für die konsolidierten Szenarien (genau eine Orchestrierungssession) ist das
deterministisch, was die Kommentare an den Seed-Stellen dokumentieren.

## Ergebnis

Freigabe ohne Nachbesserung.
