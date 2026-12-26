# Umsetzungsplan

Stand: 2026-12-26. Eingaben: `requirement.md`, `inventory.md` samt Detaildokumenten.

> Technische Abweichung vom Lifecycle: In dieser Umgebung können keine Subagenten gestartet werden. Die Schritte werden direkt, aber mit denselben Artefakten und Nachweispflichten ausgeführt; Plan- und Endprüfungen erfolgen jeweils erneut am tatsächlichen Endstand.

## Scope-Klärung

Die verbindliche Scope-Klärung steht in `requirement.md`. Es gibt keine offenen Nutzerfragen. Die Ausschlüsse Warteschlangen-Vollendung (Schritt 15), Audit-Verlagerung (Schritt 16), Mehr-Sessions-Funktionalität und auftragsfremde Befunde #602/#603 sind durch den Projektplan bestätigt.

## Architekturentscheidungen

1. **Gemeinsamer Renderingkern:** Die bisher in `AcpSessionViewModel` liegende Verlaufslogik wird in `AcpSessionTranscriptRenderer` ausgelagert. Dieser Kern bildet chronologische `AcpSessionEvent`s auf `AcpSessionEntry`s ab und enthält Chunk-Merging, Dedupe, Tool-Korrelation, Zeitmarken, Sprecher-/Statusaufbereitung und lokalisierte Überschriften.
2. **Neutrale Control-Schnittstelle:** `IAcpSessionControlViewModel` definiert den kleinen Präsentationsvertrag von `AcpSessionControl`. Das Control bindet `PendingInteractionDisplayTitle` statt live-spezifischer Hilfsproperties; Strg+Enter castet nur noch auf die Schnittstelle.
3. **Live-Adapter bleibt Aufgaben-Chat:** `AcpSessionViewModel` behält Session-/Interaktions-/Sendelogik und delegiert ausschließlich die Verlaufsaufbereitung an den gemeinsamen Renderer.
4. **Projekt-Adapter ohne Live-Session:** `ProjectOrchestrationChatViewModel` besitzt keine `IAcpSession`. Es mappt die bereits konsolidierten durable Zeilen auf normalisierte Ereignisse und ruft beim Absenden ausschließlich den injizierten durable FIFO-Pfad auf.
5. **Kein erneutes Verschmelzen durable konsolidierter Karten:** Synthetische Rendersequenzen erhalten Abstände. Zeilen ohne neue Sequenz erhalten einen Legacy-Offset nur für die Renderadaption; Datenbankwerte bleiben unverändert.
6. **Minimalinvasive Refresh-Synchronisation:** `DisplayListSync` wird positionsweise inkrementell (Append, Replace, einfache Insert/Remove-Erkennung) statt bei Fortschreibung plus Anhängen vollständig zurückzusetzen.
7. **Sessionbezug weitertragen:** `AcpSessionEvent` und `AcpSessionEntry` erhalten `SessionId`; die Live-Session stempelt ihre ID. Der Projektadapter übernimmt den durable vorhandenen Wert. Es wird keine Mehr-Sessions-Darstellung eingeführt.
8. **Turn-Stall-Sichtbarkeit aus Schritt 9:** Der Host-Laufzeitsnapshot und die Orchestrierungseinsicht tragen `IsTurnInProgress`; die Projektansicht zeigt daraus die vorhandene Arbeitsanzeige des Chat-Controls. Keine Stall-Behebung in diesem Schritt.
9. **Designregel:** Chat-Karten und Bedienmuster bleiben exakt die des Aufgaben-Chats. Die äußere Einbettung nutzt die vorhandene Projektansichts-/Stitch-Containerstruktur, ohne neue Chat-Templates.

## Arbeitspakete

### 1. Renderingkern und Control-Neutralisierung

- `AcpSessionTranscriptRenderer` aus `AcpSessionViewModel` extrahieren.
- `IAcpSessionControlViewModel` einführen; beide ViewModels implementieren sie.
- `AcpSessionControl.xaml(.cs)` auf den neutralen Vertrag umstellen.
- Hartkodierte sichtbare Texte des Controls in `UiStrings.resx`/`UiStrings.en.resx` verlagern.

### 2. Projektchat-ViewModel

- `ProjectOrchestrationChatViewModel` implementieren:
  - `UpdateTranscript` mappt durable Zeilen auf `AcpSessionEvent` und rendert über eine frische Rendererinstanz.
  - `DisplayListSync` synchronisiert in die sichtbare Sammlung.
  - `SendPromptAsync` ruft ausschließlich den injizierten FIFO-Aufnahmepfad.
  - Prompt wird erst nach erfolgreicher Aufnahme geleert; Fehler bleiben sichtbar und Eingabetext erhalten.
  - keine PendingInteraction und keine Direktzustellung.
- Tool-Titel/Status aus dem durable kuratierten deutschen Werkzeugtext für die gemeinsame kompakte Tool-Karte rekonstruieren; keine Rohparameter oder zusätzlichen Persistenzdaten erfinden.

### 3. Projektansicht umbauen

- `ProjectDetailViewModel` erzeugt `OrchestrationChat`; `EnqueueIntermediatePromptAsync` ruft `ProjectOrchestrationUserPromptService.EnqueueAsync`, meldet die FIFO-Aufnahme und lädt die Orchestrierungsdaten neu.
- `UpdateAvailability` aus Zustellfähigkeit und `insight.IsTurnInProgress` speisen.
- In `ProjectDetailView.xaml` Timeline/ListBox/Templates sowie separate Zwischenprompt-Eingabe entfernen und an gleicher Stelle einen Stitch-konsistenten Container mit `AcpSessionControl` einsetzen.
- Automation-Geometrie: `OrchestrationChat` als automationssichtbarer `ContentControl`; Eingabe unterhalb des Verlaufs per Bounds prüfbar.
- Timeline-spezifische `Transcript*`-Theme-Ressourcen und `TranscriptKind*`-resx-Einträge entfernen; überlebende Audit-/UserPrompt-Anzeigemodelle behalten.

### 4. Sessionbezug und Turn-Fakt

- `AcpSessionEvent.SessionId` ergänzen und in `AcpSession.AppendEvent` mit der Live-Session-ID stempeln.
- `AcpSessionEntry.SessionId` im gemeinsamen Renderer weitertragen.
- `ProjectOrchestrationHostRuntimeSnapshot` und `ProjectOrchestrationInsight` um `IsTurnInProgress` erweitern; Registry liefert den vorhandenen Host-Fakt.

### 5. Tests und Akzeptanzabbildung

| AK | Geplante Tests/Nachweise |
|---|---|
| 1 aggregierter Gesprächsstrom, keine Fragmente | `ProjectOrchestrationChatViewModelTests.UpdateTranscript_RendersConsolidatedEntriesWithoutRemergingIndependentRows`; bestehende Schritt-13-Konsolidierungstests bleiben grün |
| 2 gemeinsame Rendering-/Interaktionsgrundlage | Bestehende `AcpSessionViewModelTests`/`AcpSessionControlTests` bleiben grün; struktureller Nachweis durch gemeinsame Nutzung von `AcpSessionTranscriptRenderer` und `AcpSessionControl`; Strg+Enter-Test plus Projekt-E2E über dasselbe Control |
| 3 Timeline entfernt, Überlebendes funktionsfähig | Suche nach `TranscriptKind*`, `Transcript*Brush`, `OrchestrationTranscript`, `IntermediatePromptInput`; E2E deckt Status, Pause, Prompt-Editor, Audit, Smart-Schalter und Pluginstatus weiter ab |
| 4 FIFO-only und Eingabetext bei Fehlern | `SendPrompt_EnqueuesIntoFifoAndClearsOnlyAfterSuccess`; `SendPrompt_EnqueueFailurePreservesInputAndShowsError`; Projekt-E2E sendet real per Strg+Enter und wartet auf durable Zustellung |
| 5 Lokalisierung/Theme | `UiStrings_GermanAndEnglishResources_HaveIdenticalKeys`, `UiStrings_ProjectChatKeys_AreActuallyTranslated`; Theme-Suche ohne Timeline-Ressourcen; vollständige Unit-/E2E-Lanes |
| 6 Sessionbezug, keine Mehr-Sessions-Funktion | Session-ID-Assertions in Projekt- und Aufgaben-Chat-Tests; Architektur-/Codesuche ohne neue Mehr-Sessions-Steuerung |
| 7 Designreferenz + Stitch-Einbettung | Kontrollierte Wiederverwendung desselben Controls/Templates; geometrische E2E-Assertions und Screenshot-Sichtprüfung; dokumentierter Abgleich in `review-usability.md` |

### 6. Negative/Edge-Case-Tests

- Zwei eigenständige durable Agentenzeilen direkt hintereinander dürfen nicht zu einer Karte verschmelzen.
- Refresh mit fortgeschriebener Karte und neuem Ende darf unveränderte Einträge nicht resetten und den Eingabetext nicht verlieren.
- Fehlgeschlagene FIFO-Aufnahme darf weder leeren noch eine Direktzustellung auslösen.
- Ohne zustellfähige Session bleibt `CanSendPrompt=false`; keine Berechtigungskarte wird am Projektchat vorgetäuscht.
- `event`/Systemzeilen werden nur als Hinweis gerendert; technische Batchprompts/Rohpayloads entstehen nicht durch Schritt 14.
- Automation-Name des Fehlerfelds bleibt stabil (`AcpErrorMessage`), damit bestehende Aufgaben-Chat-E2E nicht bricht.

### 7. Verpflichtende Ausführung

1. Vollbuild ohne `--no-build`.
2. `dotnet format Softwareschmiede.slnx --verify-no-changes`.
3. Reguläre Lane synchron:
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`
4. OS-Interface-Lane synchron und separat:
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"`
5. Reale E2E-Abnahme des Projektchats mit Screenshots; jede Bilddatei einzeln visuell prüfen und in `test-results.md` dokumentieren. Bei technischer Unmöglichkeit Nutzereskalation statt stillschweigendem Verzicht.

### 8. Dokumentation

- `docs/help/projekte/orchestrierung-ui.md` auf Projektchat statt Timeline aktualisieren.
- README-Orchestrierungsabschnitt aktualisieren.
- `docs/RELEASE_NOTES.md` ergänzen.
- Lizenzprüfung: keine neue Abhängigkeit erwartet.
