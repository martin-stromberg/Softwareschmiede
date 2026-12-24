← [Zurück zur Übersicht](index.md)

# Terminal-Integration — Business Rules

## Automatischer Rohbyte-Mitschnitt (immer-an)

**Beschreibung:** Die CLI-Aufzeichnung läuft automatisch bei jedem Terminal-Session-Start mit — ein späteres opt-in wäre für die Diagnose von Rendering-Fehlern zu spät, weil der Fehler dann bereits aufgetreten ist, bevor die Aufzeichnung begonnen hätte.

**Bedingungen:**
- `TerminalSessionOptions.RecordingByteBudget > 0` (Default 8 MB) → Mitschnitt aktiv.
- `RecordingByteBudget <= 0` → bewusster Opt-out: es wird weder ein `CliOutputRecorder` noch eine `CompositeTerminalOutputSink` erzeugt; der `CliOutputLogWriter` wird direkt als `outputSink` übergeben.

**Verhalten:**
- Mitschnitt läuft ab Session-Erzeugung mit (die Composite-Senke existiert vor dem ersten Chunk) → keine Race-Bedingung für frühe Chunks, die eine nachträgliche `OutputChunk`-Event-Registrierung hätte.
- Der Mitschnitt bleibt auch nach dem Session-Ende abrufbar (`AiExecutionService.GetCliRecording`).
- Ein Neustart derselben Aufgabe ersetzt den bisherigen Mitschnitt.

**Umsetzung:** `AiExecutionService.StartTerminalSessionAsync` (Recorder-Erzeugung + Composite), `CliOutputRecorder`, `CompositeTerminalOutputSink`.

## Budget-Überschreitung: intaktes Präfix statt Ringpuffer-Verwerfen

**Beschreibung:** Wird das Aufzeichnungs-Budget überschritten, stoppt die Aufnahme und das bisherige intakte Präfix bleibt erhalten — es werden **keine** ältesten Chunks verworfen (anders als der `TerminalReplayBuffer`, der für den UI-Neuaufbau ein Ringpuffer-Modell nutzt).

**Bedingungen:**
- `bufferedBytes + chunk.Length > byteBudget` beim `OnOutputChunk`-Aufruf.

**Verhalten:**
- Erste Überschreitung: `IsComplete = false`, Log-Information, Chunk wird nicht mehr gespeichert.
- Alle folgenden Chunks werden verworfen; der Session-Betrieb (Protokoll, Rendering) läuft unverändert weiter.
- Ein Replay braucht den Session-Anfang für den Parser-Zustand — ein verworfener Anfang würde den Neuaufbau korrumpieren. Ein abgeschnittenes Ende ist für die Diagnose brauchbarer als ein fehlender Anfang.

**Umsetzung:** `CliOutputRecorder.OnOutputChunk` — das `IsComplete`-Flag wandert in die exportierte `.clireplay`-Datei und wird im Konsolentestfenster als Hinweisband angezeigt.

## Retention: nur die letzten 8 Aufzeichnungen

**Beschreibung:** Die Aufzeichnungs-Registry im `AiExecutionService` ist auf die zuletzt gestarteten Aufgaben begrenzt, damit der Speicherverbrauch nicht unbegrenzt mit der Zahl der Sessions wächst (ein Eintrag kann bis zu `RecordingByteBudget` Bytes halten).

**Bedingungen:**
- `AiExecutionService.MaxRecordingCount = 8`.

**Verhalten:**
- Beim 9. Eintrag wird der älteste Mitschnitt verworfen (LRU über die Registrierungsreihenfolge).
- Ein Neustart derselben Aufgabe zählt als jüngster Eintrag — der alte Mitschnitt der Aufgabe wird ersetzt.
- `GetCliRecording` für eine verdrängte Aufgabe liefert `null` → der Export meldet „keine Aufzeichnung vorhanden".

**Umsetzung:** `AiExecutionService.RegisterRecording` (`ConcurrentDictionary` + `LinkedList` unter `_recordingsLock`).

## `[Terminal-Diagnose]`-Marker gehören nicht in den Mitschnitt

**Beschreibung:** Die Markerzeilen des Pipe-Fallback-Preflights sind keine echte CLI-Ausgabe — ein byte-exakter Mitschnitt, der sie enthielte, würde beim Replay gefälschte Ausgabe anzeigen.

**Bedingungen:**
- `TerminalSessionService.WriteDiagnosis` schreibt eine `[Terminal-Diagnose]`-Markerzeile an die Session-Output-Senke.

**Verhalten:**
- Senke implementiert `ITerminalDiagnoseSink` → Marker geht über `OnDiagnoseChunk` nur an die inneren Diagnose-Senken (`CliOutputLogWriter` → Aufgabenprotokoll).
- Senke ohne das Interface → Marker geht weiter über `OnOutputChunk` (Rückwärtskompatibilität für einfache Senken/Mocks).
- `CliOutputRecorder` implementiert `ITerminalDiagnoseSink` bewusst nicht → keine Artefakt-Zeilen im Mitschnitt.

**Umsetzung:** `ITerminalDiagnoseSink`, `CompositeTerminalOutputSink.OnDiagnoseChunk`, `CliOutputLogWriter.OnDiagnoseChunk` (leitet auf denselben Accumulator-Pfad), `TerminalSessionService.WriteDiagnosis` (Routing-Entscheid).

## Zeitraffer-Semantik der Wiedergabe

**Beschreibung:** Das Konsolentestfenster spielt Aufzeichnungen zeitreal ab, verkürzt aber lange Leerzeiten über eine einstellbare Schwelle.

**Bedingungen:**
- `TerminalReplaySession.TimeLapseThreshold` (über `TimelapseThresholdText` im UI, Sekunden als Dezimalzahl ≥ 0).

**Verhalten:**
- Wartezeit vor jedem Chunk: `min(realePause seit letztem Chunk, TimeLapseThreshold)` — kürzere Pausen bleiben zeitreal, längere werden auf die Schwelle gedeckelt.
- `TimeLapseThreshold = 0` → maximale Geschwindigkeit (alle Pausen entfallen).
- Änderung wirkt sofort auf alle folgenden Pausen; ungültige Eingabe → `ErrorMessage`, die zuletzt gültige Schwelle bleibt aktiv.
- Die Pause beginnt vor dem Chunk — Pause-Gate und Chunk-Anwendung sind gegen `Pausieren()` abgesichert, sodass nach dem Pausieren kein weiterer Chunk mehr angewendet wird.

**Umsetzung:** `TerminalReplaySession.PlaybackLoopAsync` (`Task.Delay(delay, _timeProvider, ct)`), `ConsoleTestViewModel.TryParseTimelapseThreshold`.

## Wiedergabe nutzt immer den echten Renderpfad

**Beschreibung:** Das Konsolentestfenster besitzt keinen eigenen Renderer — die `TerminalReplaySession` füttert die aufgezeichneten Chunks durch denselben `AnsiSequenceParser` → `TerminalBuffer` → `TerminalControl`-Pfad wie `PseudoConsoleSession.ReadLoopAsync`, in derselben Reihenfolge (`OutputChunk` → Parse → `Buffer.Apply` unter Render-Lock → `BufferChanged`).

**Bedingungen:**
- Aufzeichnung geladen und `StartReplay` aufgerufen.

**Verhalten:**
- Gleiche Event-Sequenz wie der Live-Pfad → ein Replay reproduziert den tatsächlichen Anzeigezustand, inkl. aller (damaligen) Parser-Verhaltensweisen.
- `RebuildBufferFromReplay` baut den Buffer aus den **bis dahin abgespielten** Chunks neu auf — die Control-Bindung beim Laden/Neustart zeigt den korrekten Zwischenstand, keinen vermischten Zustand.
- Nach dem letzten Chunk: `RuntimeStatus = Inactive`, `Exited` mit `ExitCode = null`; erneutes Abspielen erzeugt über das ViewModel eine frische Session ab Position 0 — solange der Beendet-Zustand gilt (`_replayExited`). `StartReplay` der Session selbst ist re-armierbar (Lauf-Flag `_playbackLoopActive`, Rücksetzen im Schleifen-`finally`): Wurde das Ende per `StepBack` verlassen, startet dieselbe Session einen neuen Durchlauf ab der aktuellen Position und feuert `Exited` erneut.
- Terminal-Geometrie: die Header-Werte `Cols`/`Rows` sind die dauerhafte Buffer-Geometrie der Wiedergabe (`TerminalReplaySession.SupportsResize == false` — das `TerminalControl` resized den Replay-Buffer nicht); Resize-Ereignisse werden nicht aufgezeichnet und nicht reproduziert. Übersteigt die aufgezeichnete Breite den sichtbaren Bereich, wird der Inhalt horizontal scrollbar (statt umzubrechen).

**Umsetzung:** `TerminalReplaySession`, `ConsoleTestViewModel.ErsetzeReplaySessionThroughFresh` (Neustart durch frische Session statt Zustands-Reset der laufenden).

## Einzelschritt-Wiedergabe und deterministischer Rückwärts-Rebuild

**Beschreibung:** Das Konsolentestfenster erlaubt Einzelschritte durch die Aufzeichnung — vorwärts ohne Zeitbezug, rückwärts über einen vollständigen Neuaufbau aus dem verbleibenden Chunk-Präfix. Damit lässt sich exakt lokalisieren, welcher aufgezeichnete Block einen Darstellungsfehler erzeugt.

**Bedingungen:**
- `StepForward`/`StepBack` stehen nur bei geladener Aufzeichnung und nicht unpausiert laufender Wiedergabe zur Verfügung (UI-CanExecute plus interne Guards — `RelayCommand.Execute` wertet `CanExecute` nicht aus); die Session-Methoden selbst sind zusätzlich race-sicher unter `_renderLock`.
- An den Positionsgrenzen (0 bzw. `Chunks.Count`) und nach `Dispose` liefern beide `false` (No-Op).

**Verhalten:**
- `StepForward` wendet exakt einen Chunk an — ohne Inter-Chunk-Pause und ohne `TimeLapseThreshold`-Wirkung — und feuert `OutputChunk` + `BufferChanged` in derselben Reihenfolge wie die Wiedergabe-Schleife (`ApplyChunkUnderLock`).
- `StepBack` kürzt die abgespielten Chunks um einen und baut Buffer **und** Parser-Zustand aus dem Präfix neu auf (`RebuildBufferAndParserFromPrefix`: `Buffer.Reset()` + `_parser.Reset()` + Re-Parse). Der Neuaufbau ist deterministisch, weil das Rendering eine reine Funktion der Chunk-Sequenz ist — O(n) pro Schritt ist für budgetbegrenzte Mitschnitte akzeptabel (Diagnosewerkzeug).
- Position ist `_abgespielteChunks.Count` unter `_renderLock` — die Wiedergabe-Schleife liest dieselbe Quelle, daher setzen „Fortsetzen"/„Abspielen" exakt an der Schrittposition fort und warten die aufgezeichnete Pause eines zurückgenommenen Chunks regulär erneut ab.
- `StepForward` auf dem letzten Chunk feuert `Exited` (gleiche Ende-Semantik wie das Schleifenende) und beendet eine evtl. pausiert parkende Schleife über das Terminations-Flag `_loopExitRequested` — nicht positionsbasiert, damit kein „Geister-Replay" entsteht, wenn ein `StepBack` die Position zwischen Gate-Öffnung und Positions-Lesen wieder senkt.
- `StepBack` setzt `_exitedSignaled` zurück (das Ende wurde verlassen → `Exited` darf erneut feuern), löscht im ViewModel `_replayExited` (→ „Abspielen" setzt an der Position fort statt eine frische Session zu erzeugen) und feuert kein `OutputChunk`.
- Reines Schreiten ohne gestartete Schleife lässt `RuntimeStatus = Inactive` — es gibt keinen eigenen Schritt-Status.

**Umsetzung:** `TerminalReplaySession.StepForward`/`StepBack`/`RebuildBufferAndParserFromPrefix`/`ApplyChunkUnderLock`, `RaiseExited(onlyAtEnd)` (atomare Positions-Prüfung + Signal unter `_renderLock`, Event-Invoke nach Lock-Freigabe), `ConsoleTestViewModel.StepForward`/`StepBack` (StatusText `„Einzelschritt — Chunk n/y angewendet."` / `„Schritt zurück — Chunk n/y zurückgenommen."`).

## Session-Modus-Auflösung: Konsole ist der konservative Standard

**Beschreibung:** Welcher Hosting-Modus (Konsole oder ACP) beim CLI-Start einer Aufgabe verwendet wird, ergibt sich aus der persistierten Plugin-Einstellung `SessionMode` — aber nur, wenn das Plugin die ACP-Fähigkeit auch deklariert. Jede Unsicherheit fällt auf Konsole zurück, nie umgekehrt.

**Bedingungen:**
- Plugin deklariert `TerminalProviderCapabilities.SupportsAcp` und die Einstellung ist lesbar mit Wert `ACP` → ACP-Modus.
- Einstellung fehlt, ist nicht lesbar oder hat einen anderen Wert → Konsole.
- Plugin deklariert `SupportsAcp` nicht → Konsole; die Modus-Auswahl wird in den Einstellungen nicht angeboten.
- ACP gewählt, aber keine `IAcpSessionFactory` registriert oder Plugin liefert keine `AcpSessionSpec` → Konsole (mit Warnung im Protokoll).

**Verhalten:**
- Die Auflösung passiert bei jedem CLI-Start neu; ein Wechsel der Einstellung wirkt beim nächsten Start, nie an einer laufenden Session.

**Umsetzung:** `AiExecutionService.ResolveSessionModeAsync` bzw. die ACP-Startstrecke in `AiExecutionService`.

## ACP-Startfehler: sichtbar statt stiller Fallback

**Beschreibung:** Schlägt ein konkret versuchter ACP-Start fehl (Executable nicht startbar, alte CLI-Version ohne `acp`, Handshake-Timeout/-Fehler), wird dies als Fehler in der Aufgabenansicht gemeldet — im Gegensatz zur Modus-Auflösung gibt es hier bewusst **keinen** automatischen Rückfall auf die Konsole, damit eine defekte Installation nicht als scheinbar erfolgreiche Session verschleiert wird.

**Bedingungen:**
- Exception mit `[Acp-Diagnose]`-Marker aus der ACP-Startstrecke.

**Verhalten:**
- Die Aufgabe wird nicht als laufend markiert; der Aufgabenzustand bleibt unverändert nutzbar.
- Die Meldung nennt den nächsten Schritt: Installation/Aktualität der CLI prüfen oder Session-Modus auf „Konsole" zurückstellen.
- Bereits gestartete Prozesse werden beim Handshake-Fehler beendet — keine Agenten-Waisen.

**Umsetzung:** `AcpSessionService.StartAsync` (Diagnose-Marker, Prozessbereinigung), `TaskDetailViewModel.IsAcpStartError`/`FormatAcpStartErrorUserMessage` (laienverständliche Aufbereitung).

## ACP-Zeitmarken: ereignisbasiert, sparsam und hydratisierungsstabil

**Beschreibung:** Der strukturierte ACP-Verlauf erhält zur zeitlichen Orientierung höchstens eine dezente Zeitmarken-Zeile pro lokaler Minute. Zeitmarken sind eigenständige Verlaufseinträge/Trenner und erscheinen nicht als zusätzlicher Zeitstempel an jeder Ausgabe.

**Bedingungen:**
- Eine Minute gilt aus Sicht der lokalen Benutzerzeit; Grundlage ist ausschließlich `AcpSessionEvent.TimestampUtc`, nicht der Render- oder Öffnungszeitpunkt.
- Als sichtbare Ausgaben zählen Benutzer-Prompts/lokale Prompt-Ausgaben, Agentenantworten, Denkspuren, Tool-Aufrufe und ihre Statusaktualisierungen, Pläne, Hinweise und Fehler.

**Verhalten:**
- Vor der ersten sichtbaren Ausgabe einer neuen Minute wird genau eine Zeitmarke eingefügt; weitere Ausgaben derselben Minute erzeugen keine weitere.
- Die erste Marke eines Verlaufs und die erste Marke nach einem Datumswechsel zeigen Datum und Uhrzeit (`dd.MM.yyyy HH:mm`); spätere Minuten desselben Tages bleiben sparsam bei `HH:mm`.
- Streaming-Texte derselben Sprecherart werden weiterhin zusammengeführt, aber nicht über eine Minutengrenze hinweg — so steht die neue Zeitmarke chronologisch korrekt zwischen den Textteilen.
- Eine Tool-Statusaktualisierung ergänzt die bereits vorhandene einmalige Tool-Zeile derselben `ToolCallId` und positioniert sie ans aktuelle Verlaufsende; sie erzeugt keine zweite Karte. Ist die Minute des Updates noch nicht zeitmarkiert, steht genau eine neue Zeitmarke vor der verschobenen Zeile.
- Einmal eingefügte Zeitmarken werden niemals verändert oder entfernt. Bei Hydratisierung/Reattach werden sie aus demselben geordneten Ereignisstrom an denselben Positionen rekonstruiert.
- Zeitmarken sind reine Anzeigeinformationen: Sie verändern weder `LastActivityUtc` noch die Aufgabenlistensortierung. Das aus dem Bestand geerbte 4096-Ereignis-Budget kann sehr frühe Minuten extrem langer Sitzungen abschneiden.

**Umsetzung:** `AcpSessionViewModel.EnsureTimeMarker`/`GetLocalMinute`, `AcpSessionEntryKind.TimeMarker`, `AcpSessionControl` (`TimeMarkerEntryTemplate`, `AcpTimeMarker`).

## ACP-Transkript: bewusst flüchtig

**Beschreibung:** Der ACP-Mitschnitt wird ausschließlich im Arbeitsspeicher gehalten und nicht wie die Konsolen-Artefakte persistiert — das Transkript enthält den vollständigen Protokollverkehr inklusive aller Prompts und Antwortinhalte und soll keine dauerhaften Kopien hinterlassen, die der Anwender nicht bewusst angelegt hat.

**Bedingungen:**
- Mitschnitt existiert nur während derselben Anwendungslaufzeit; Budget 8 MB, bei Überschreitung intaktes Präfix mit `IsComplete = false`.

**Verhalten:**
- Export nur über die bewusste Aktion **ACP-Transkript** als `.acptranscript`-JSONL.
- Ein Moduswechsel oder Neustart der Anwendung lässt den Mitschnitt verfallen.
- Im ACP-Modus entstehen keine `.raw`/`.clireplay`-Mitschnitte — die Export-Schaltflächen dafür deaktivieren sich.

**Umsetzung:** `AcpTranscriptRecorder`, `AiExecutionService.GetAcpTranscript`, `CliAcpTranscriptExportService`, `TaskDetailViewModel.ExportCanAcpTranscript`/`ShowAcpTranscriptExport`.

## Interaktionswarteschlange: keine unbeantwortbare Anfrage

**Beschreibung:** Überlappende Berechtigungsanfragen des Agenten dürfen die gerade sichtbare Karte nicht ersetzen — sonst bliebe die erste Anfrage im Agenten offen, ohne dass der Anwender sie je gesehen hätte, und die Sitzung würde unerklärlich warten.

**Verhalten:**
- Pro Anfrage-ID existiert höchstens eine Karte (Deduplizierung).
- Nach Beantwortung einer Karte erscheint sofort die nächste noch offene Anfrage.
- Bei Session-Ende werden alle ausstehenden Anfragen verworfen.

**Umsetzung:** `AcpSessionViewModel.EnqueueInteraction`/`ShowNextPendingInteraction`/`ClearPendingInteractions`.
