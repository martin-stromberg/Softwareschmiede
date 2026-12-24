# Code-Review — Schritt 1: Copilot-ACP-Orchestrierungsfundament

## Geprüfte Änderungen

Neue Produktionsdateien unter `src/Softwareschmiede/Infrastructure/Orchestration/`:

- `OrchestrationModels.cs` — pluginneutrale Launch-/Report-/Replay-Modelle und `IOrchestrationAcpPlugin`.
- `CopilotNativeExecutableResolver.cs` — fail-closed Auflösung nativer Copilot-Executables.
- `CopilotOrchestrationPlugin.cs` — Copilot-spezifische Launch-Strategie für CLI 1.0.125.
- `CopilotOrchestrationLayoutFactory.cs` — privates Sessionlayout, minimale Login-Konfiguration, Agent-Profil und MCP-Konfiguration.
- `IsolatedAcpProcessFactory.cs` — Environment-Whitelist und stdio-Umleitung.
- `OrchestratedAcpSession.cs` / `OrchestratedAcpSessionFactory` — ACP-Handshake, Session-Lebenszyklus, Update-Beobachtung, Prozessbeendigung.
- `WindowsProcessTree.cs` — Nachverfolgung der gestarteten Prozesshierarchie.
- `OrchestrationMcpTestServer.cs` — kontrollierter Loopback-MCP-Server für positive und negative Zertifizierungsnachweise.
- `CopilotOrchestrationCertifier.cs` — realer, einzelprüfpunktbezogener Zertifizierungslauf.
- `AcpReplayIdempotencyProcessor.cs` — semantische Replay-/Duplikaterkennung.
- `OrchestrationPluginCertificationRegistry.cs` — fail-closed Freigaberegistry.

Tests:

- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/CopilotOrchestrationInfrastructureTests.cs`
- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/CopilotOrchestrationCertificationTests.cs`

Dokumentation/Nachweise:

- `docs/help/plugins/copilot-acp-orchestrierung.md`
- `docs/help/plugins/index.md`, `README.md`, `docs/RELEASE_NOTES.md`
- `copilot-orchestration-certification.json` im Feature-Verzeichnis

## Prüfpunkte und Befund

1. **Isolationsgrenze des Prozessstarts:** `ProcessStartInfo.Environment` ist in .NET vorbefüllt. Die Fabrik ruft ausdrücklich `Environment.Clear()` auf, bevor Whitelist- und deklarierte Schlüssel gesetzt werden. Dadurch kann kein Elterngeheimnis unbeabsichtigt vererbt werden. Korrekt und durch Unit-Test sowie realem Zertifizierungscheck abgesichert.
2. **Native-Executable-Auflösung:** Explizite Pfade und `SOFTWARESCHMIEDE_COPILOT_EXE` sind exklusiv; es wird nicht still auf PATH zurückgewichen. `.cmd`/npm-Shims werden am Dateinamen verworfen. Review-Härtung: Unter Windows muss ein `copilot.exe`-Kandidat zusätzlich mit dem PE-Magic `MZ` beginnen, damit eine Textdatei nicht allein wegen ihres Namens akzeptiert wird. Der reale Installationspfad bleibt davon unberührt und wurde erneut zertifiziert.
3. **Vertraulichkeit des Tokens:** Die MCP-Datei enthält ausschließlich `Bearer ${SWS_ORCHESTRATION_MCP_TOKEN}`. Der reale Token steht nur in der Kindumgebung. Der Report redigiert das Zertifizierungstoken zentral aus allen Prüfpunktdetails — auch für den Fall, dass eine technische Fehlermeldung oder ein stderr-Auszug es unbeabsichtigt enthalten würde; die Sessiondateien werden zusätzlich byteweise auf den ASCII-Token gescannt. Korrekt.
4. **Minimale Copilot-Konfiguration:** Die Layout-Factory übernimmt nur `lastLoggedInUser` und den passenden `loggedInUsers`-Eintrag und schreibt innerhalb dieser Objekte ausschließlich die benötigten `host`/`login`-Metadaten. Dadurch können selbst unbekannte geheimnisartige Zusatzfelder einer künftigen Benutzerkonfiguration nicht in das kontrollierte `COPILOT_HOME` gelangen. JSON-Kommentare und Trailing Commas der realen Copilot-Datei werden tolerant gelesen, aber nicht in das Ziel übernommen. `trustedFolders`, Benutzer-Agenten, MCPs, Custom Instructions und Caches werden nicht kopiert. Korrekt.
5. **Repo-Sicherheit:** Sowohl das Sessionroot als auch das Arbeitsverzeichnis werden auf `.git`-Vorfahren geprüft; die Zertifizierung enthält seit der Review-Härtung den expliziten Prüfpunkt `workspace-outside-git`. Korrekt.
6. **ACL-/Vertraulichkeitsmodell:** Windows-Verzeichnisse erhalten eine vererbungsgeschützte ACL mit genau einer expliziten FullControl-Regel für den aktuellen Benutzer; Unix-Modi entfernen Gruppen-/Sonstige-Rechte. Der reale Zertifizierungscheck verlangt unter Windows exakt dieses Modell. Korrekt für die lokale Single-User-Desktopanwendung.
7. **CLI-Flag-Semantik:** `--available-tools` begrenzt Modell-Sichtbarkeit; `--allow-tool` wird als variadisches Flag mit separaten exakten MCP-Regeln (`probe(probe_tool)`) übergeben. Diese Unterscheidung wurde anhand der realen Copilot-Hilfe und des realen Laufs korrigiert. Die Zertifizierung verlangt null eingehende Berechtigungsanfragen und belegt damit, dass kein interaktiver Eskalationspfad entsteht. Korrekt.
8. **ACP-JSON-RPC-Verarbeitung:** Requests besitzen eindeutige IDs; eingehende Responses werden über ein gemeinsames textuelles Schlüsselformat numerischer und stringbasierter IDs aufgelöst. Notifications werden in der Reihenfolge der Empfangsschleife verarbeitet; während `session/load` werden Updates kontrolliert als Replay markiert. Keine blockierende Kreuzabhängigkeit zwischen Empfangs- und Requestpfad erkennbar.
9. **Berechtigungsanfragen im Orchestrierungspfad:** Eingehende `session/request_permission` werden nicht stillschweigend genehmigt, sondern abgebrochen/selbst abgewählt und gezählt. Da der isolierte Orchestrierungsmodus keine zusätzlichen Wirkungen zulassen soll, ist fail-closed bzw. keine Eskalation die richtige Semantik.
10. **Replay-Idempotenz:** Semantische Fingerabdrücke sind gegenüber reinen JSON-Bytevergleichen notwendig, weil Copilot Replays mit abweichender Serialisierung liefern kann. Für Tool-Ereignisse werden Art, `toolCallId` und Status verwendet; bei fehlender ID fällt der Fingerabdruck auf kanonisches JSON zurück. Message-Updates enthalten zusätzlich `messageId`/`id`, Content-Type und Text im semantischen Fingerabdruck und werden wegen zulässiger Live-/Replay-Refragmentierung als geordnete Textströme konsumiert. Die vom Host selbst gesendete Benutzernachricht wird bereits beim Prompt als angewendete Wirkung registriert, weil Copilot sie live nicht als `session/update` zurückspiegelt, bei `session/load` aber als `user_message_chunk` replayt. Das verhindert erneute Verlaufs-/Auditwirkungen ohne die Nachrichtenreihenfolge aufzuweichen.
11. **Prozessende:** `Kill(entireProcessTree: true)` wird nur auf dem von der Session gestarteten Wurzelprozess ausgeführt. PID-Reuse wird durch das vorhandene Prozesshandle nicht verschlimmert, weil das Handle die ursprüngliche Prozessidentität bindet. Review-Härtung: Die Zertifizierung enumeriert nach dem Beenden den Prozessbaum erneut und prüft nicht nur den vorherigen Snapshot. Korrekt.
12. **MCP-Testserver:** Der Server ist loopback-only, bearer-geschützt, liefert die erforderlichen modernen und Legacy-Handshake-Antworten und implementiert nur kontrollierte Testwerkzeuge. Für die reale Fallback-Verhaltensprobe kann er `server/discover` zusätzlich als unpassende Version oder als JSON-RPC-Method-not-found ablehnen und spiegelt beim Legacy-`initialize` die angefragte Protokollversion. Er protokolliert bei `tools/call` auch die kontrollierten Zertifizierungsargumente, damit ein verbotener Versuch nicht durch einen Ersatzaufruf des erlaubten Werkzeugs kaschiert werden kann. Fehlerhafte HTTP-/JSON-Nutzung führt zu einer Fehler-HTTP-Antwort statt zu einem Serverabbruch. Für Zertifizierungszwecke angemessen; er ist bewusst kein produktiver generischer MCP-Server.
13. **Fail-closed Registry:** Ein nicht erfolgreicher Report, falsche Plugin-ID oder falsche Version entfernt eine etwaige frühere Freigabe. Das verhindert verbleibende Positiveigungen nach Versions-/Verhaltensabweichungen. Korrekt.
14. **Trennung vom klassischen Pfad:** Es wurden keine bestehenden Produktionsdateien im klassischen CLI-/ACP-/UI-Pfad geändert. Alle neuen Typen sind additive Infrastruktur; Copilot wird nicht automatisch produktiv als Orchestrierungsplugin ausgewählt. Die Regression der stabilen Lane belegt die Koexistenz.
15. **Formatierung und Konventionen:** `dotnet format Softwareschmiede.slnx --verify-no-changes` ist sauber. XML-Dokumentation ist an den öffentlich relevanten neuen Typen vorhanden; interne Implementierungsdetails folgen dem vorhandenen Stil.

## Im Review behobene Befunde

- **Native-Erkennung zu namensbasiert:** Eine leere oder textuelle Datei namens `copilot.exe` wurde zunächst als nativer Kandidat akzeptiert. Behoben durch PE-Magic-Prüfung und neuen Negativtest `NativeResolver_RejectsNonPortableExecutableMasqueradingAsCopilotExe`.
- **Prozessbaum-Nachweis snapshot-basiert:** Sehr spät erzeugte Kindprozesse konnten im ursprünglichen Vorher-Snapshot fehlen. Behoben durch erneute Baumenumerierung nach dem kontrollierten Beenden.
- **Repo-Ferne nur implizit:** Die Layout-Factory erzwang sie bereits, der Zertifizierungsreport wies sie aber nicht als eigenen Akzeptanzpunkt aus. Behoben durch den neuen Prüfpunkt `workspace-outside-git` (im ursprünglichen Review-Stand dadurch 31 statt 30 Einzelprüfpunkte; nach den späteren Abnahme-Korrekturen sind es 39).
- **Fail-closed-Report-Registry nur versionsbezogen getestet:** Ergänzt um einen Test, dass ein versionsgleicher, aber fehlgeschlagener Report keine Freigabe erzeugt.
- **Potenzieller Tokenabdruck in technischen Fehlermeldungen:** Zwar enthielten die erfolgreichen Prüfpunkte keine Tokenwerte, ein später stderr-/Ausnahme-basierter Fehlertext hätte das Zertifizierungstoken theoretisch in den Report tragen können. Behoben durch zentrale Token-Redaktion aller Reportdetails vor der Rückgabe samt direktem Unit-Test.
- **Login-Objekte wurden zunächst strukturell vollständig kopiert:** Die aktuelle Copilot-Datei enthält zwar nur `host`/`login`, künftige geheimnisartige Zusatzfelder wären aber mitkopiert worden. Behoben durch eine explizite Whitelist auf `host`/`login`; der Layout-Test enthält jetzt nicht kopierbare Token-Dummyfelder.
- **MCP-Ziel und Tool-Aktivierung nicht tiefenverteidigt genug:** Die Layout-Factory akzeptierte zunächst beliebige HTTP(S)-URLs und aktivierte serverseitig pauschal `tools: ["*"]`. Behoben durch Loopback-Zwang und exakte Werkzeugliste in der MCP-Konfiguration; die reale Zertifizierung wurde danach erneut erfolgreich ausgeführt.
- **Kollisions- und Missbrauchsfälle in Starteingaben:** Tokenvariablen konnten theoretisch System-/Copilot-Steuerungsschlüssel überschreiben, manuell zusammengesetzte Specs konnten `PATH` ersetzen, ein belegtes Sessionroot konnte nachträglich vertraulich erklärt werden, und eine leere Werkzeugliste erzeugte kein sicheres restriktives Profil. Alle Fälle werden jetzt fail-closed abgelehnt und sind durch Unit-Tests belegt.

## Nachgezogene Korrektur der unabhängigen Abnahmebefunde

- **Realer Legacy-Fallback statt Server-Selbsttest:** Die Zertifizierung startet jetzt in zwei zusätzlichen kontrollierten Probeläufen die reale Copilot CLI gegen einen Server, der `server/discover` einmal mit unpassender Version und einmal mit JSON-RPC-Method-not-found ablehnt. Erst wenn danach autorisiert `initialize` und `tools/list` eintreffen und `session/new` akzeptiert wird, gelten `mcp-legacy-fallback-unsupported-version` bzw. `mcp-legacy-fallback-discover-missing` als bestanden.
- **Message-Replay tatsächlich ausgewertet:** `session/load`-Replays von `agent_message_chunk` und `user_message_chunk` werden nicht mehr nur an den Prozessor übergeben, sondern müssen nachweislich als Duplikat ohne erneute Wirkung erkannt werden (`replay-message-idempotency`). Unit-Tests decken Nachrichten-Duplikate, Transportrauschen, Refragmentierung und Warnungstoleranz ab.
- **Warn-`agent_message_chunk`-Toleranz explizit zertifiziert:** Der maschinelle Report enthält `leading-warning-agent-chunk-tolerance`. Der Prüfpunkt nutzt eine transparent als synthetisch gekennzeichnete Warnung vor der eigentlichen Markerantwort durch dieselbe Antwortassemblierung und denselben Replay-Prozessor; der Report nennt zusätzlich die Anzahl real in diesem Lauf vorangestellter Chunks.
- **Werkzeug-Sichtbarkeit und Blockade empirisch präzisiert:** Die Zertifizierung liest die von der realen CLI in `session.tool_baseline` protokollierte, an den Modell-Endpunkt ausgelieferte Werkzeugschema-Menge aus der isolierten `events.jsonl`. Sie muss exakt `probe-probe_tool` sein. Der Probe-Prompt erzwingt außerdem eine direkte Auseinandersetzung mit `forbidden_tool` und einen Pflichtmarker; die am Server beobachteten `tools/call`-Argumente belegen zusätzlich, dass das erlaubte Werkzeug nicht als Ersatz mit dem verbotenen Argument aufgerufen wurde. Freitext-Selbstauskünfte des Modells werden nur als Korroboration, nicht als alleinige Wahrheitsquelle gewertet.
- **Reale Zertifizierung nach Korrektur erneuert:** Der finale Report umfasst 39/39 bestandene Prüfpunkte gegen Copilot CLI 1.0.125; dabei wurde im finalen Lauf genau ein autorisierter `probe_tool`-Aufruf beobachtet und kein verbotener bzw. kaschierter Ersatzaufruf.

## Ergebnis

Bestanden ohne verbleibende Mängel. Die gefundenen sicherheitsrelevanten Präzisierungen wurden vor Abschluss behoben und erneut durch die reale Copilot-Zertifizierung abgedeckt.
