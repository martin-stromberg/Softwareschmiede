# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Aggregierter Gesprächsstrom ohne tokenweise Rohfragmente | Rendererarchitektur über bereits konsolidierte Schritt-13-Zeilen; synthetische Rendersequenzen mit Abstand; `event`/Systemzeilen nur als Hinweise | `UpdateTranscript_RendersConsolidatedEntriesWithoutRemergingIndependentRows`; Negativtest gegen erneutes Verschmelzen; bestehende Schritt-13-Konsolidierungstests | Abgedeckt |
| Nachweislich dieselbe Rendering- und Interaktionsgrundlage wie Aufgaben-Chat | Extraktion `AcpSessionTranscriptRenderer`, neutrale `IAcpSessionControlViewModel`-Schnittstelle, Wiederverwendung von `AcpSessionControl` | Bestehende `AcpSessionViewModelTests`/`AcpSessionControlTests`; Strg+Enter-Test; Projekt-E2E über dasselbe Control | Abgedeckt |
| Timeline-Artefakte entfernt, überlebende Schritt-10-Bestandteile funktionsfähig | Dreiteilung aus `inventory/schritt10-artefakte.md` ist im Projektansicht-Arbeitspaket vollständig abgebildet | Suche nach entfernten Artefakten; bestehender konsolidierter Projekt-Orchestrierungs-E2E für Smart-Schalter, Sessionstatus, Pluginstatus, Pause, Prompt-Editor und Audit | Abgedeckt |
| Eingabe unterhalb des Gesprächsstroms; FIFO-only; Fehlertext/Eingabetextverhalten | Projektchat-ViewModel ohne `IAcpSession`; Senden ruft ausschließlich injizierten durable FIFO-Pfad; Eingabe wird erst nach Erfolg geleert | `SendPrompt_EnqueuesIntoFifoAndClearsOnlyAfterSuccess`; `SendPrompt_EnqueueFailurePreservesInputAndShowsError`; Projekt-E2E mit realer Strg+Enter-Eingabe und Zustellnachweis; Geometrie-Assertion Eingabe unterhalb Verlauf | Abgedeckt |
| Deutsche/englische resx und Theme-Prüfung | Hartkodierte Control-Texte werden in de/en-resx verlagert; timeline-spezifische Brushes entfernt; keine neuen Theme-Sonderfarben | `UiStrings_GermanAndEnglishResources_HaveIdenticalKeys`; `UiStrings_ProjectChatKeys_AreActuallyTranslated`; Theme-Suche; vollständige Lanes | Abgedeckt |
| Sessionbezug weitertragen, aber keine Mehr-Sessions-Funktion | `SessionId` wird in Ereignis, Eintrag und Projektadapter weitergegeben; explizit keine Mehr-Sessions-Steuerung | Session-ID-Assertions in Projekt- und Aufgaben-Chat-Tests; Architektur-/Codesuche ohne neue Mehr-Sessions-Steuerung | Abgedeckt |
| Aufgaben-Chat als Designreferenz; Stitch-konsistente Einbettung | Keine neuen Chat-Templates; vorhandene Chat-Karten/Bedienmuster; äußere Containerstruktur der Projektansicht | Geometrische E2E-Assertions; Screenshot-Sichtprüfung; dokumentierter Abgleich im Usability-Review | Abgedeckt |
| Schritt-9-Erkenntnisse einarbeiten/zurückstellen | Fragmentierung und technische Prompts durch Schritt-13-Datenquelle; `IsTurnInProgress` als strukturierter Host-Fakt für Arbeitsanzeige; #603 ausdrücklich zurückgestellt | Renderer-/Adaptertests gegen Remerging; Host-/Insight-/ViewModel-Tests zu `IsTurnInProgress`; Dokumentationspflicht in Requirement und Plan | Abgedeckt |

## Fehlende oder unvollständige Testanforderungen

Keine.

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Projektchat lesen, Zwischenprompt per Strg+Enter einreihen und durable Zustellung abwarten | Konsolidierter `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` in `E2E_ProjectOrchestration.cs` | Abgedeckt |
| Eingabe liegt unterhalb des Gesprächsstroms und Chat bleibt innerhalb der sichtbaren Grenzen | Geometrische Assertions desselben E2E (`OrchestrationChat`/Chat-Control, `AcpEntriesViewport`, `AcpPromptInput`) | Abgedeckt |
| Aktualisierung ohne Duplikate und ohne Eingabetextverlust | UI-nahe ViewModel-/Sync-Tests zu positioneller `DisplayListSync`-Synchronisation und Prompt-Erhalt; realer Refresh im selben E2E | Abgedeckt |
| Fehlerfall FIFO-Aufnahme/64-KiB-Ablehnung ohne durable Scheinaufnahme | Projekt-E2E setzt übergroßen Text in `AcpPromptInput`, prüft `AcpErrorMessage` und zählt durable FIFO-Einträge | Abgedeckt |
| Überlebende Schritt-10-Bedienflächen (Smart-Schalter, Status, Pluginstatus, Zwischenprompt-Verlauf, Prompt-Editor, Pause, Audit) | Bereits konsolidierter `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`; bleibt verbindlich und wird nicht auf den Chat reduziert | Abgedeckt |
| Dark-/Light-Theme | Kein separater Theme-Wechsel-E2E erforderlich, weil keine neuen spezialisierten Theme-Ressourcen entstehen und die bestehenden Control-Ressourcen dynamisch aus beiden Themes stammen; zusätzliche statische Theme-Suche und Sichtprüfung geplant | Abgedeckt |

## Fehlende oder unvollständige Planbestandteile

Keine.

## Hinweise

- Die Prüfung wurde nachträglich am bereits implementierten Arbeitsstand durchgeführt, weil diese Umgebung keine Lifecycle-Subagenten starten kann; bewertet wurde dennoch ausschließlich die inhaltliche Vollständigkeit von `plan.md` gegen `requirement.md` und den Inventory-Artefakten, nicht die Codequalität.
- Die Scope-Ausschlüsse sind in `requirement.md` mit Status und Begründung bestätigt. Es gibt keine offene Nutzerfrage.
- Die Planung enthält einen vollständigen Happy Path vom Öffnen der Projektansicht über Chat-Anzeige und Strg+Enter bis zur durable FIFO-Aufnahme und späteren hostseitigen Zustellung; Wartezustände sind über Zustellfähigkeit, kontrollierten Abschluss/Quarantäne und `IsTurnInProgress` beschrieben.
