# Detail: ACP-Darstellung, Eventlog, Zeitstempel und Testserver

## 1. `AcpSessionEvent` und Eventlog (Zeitstempel-Grundlage)

`src/Softwareschmiede/Infrastructure/Acp/AcpSessionEvent.cs`:

- `AcpSessionEvent` (Z. 35–64): `Sequence` (fortlaufend je Sitzung), `Kind` (AgentMessage/Thought/UserMessage/ToolCall/Plan/Notice/Error), **`TimestampUtc` („UTC-Zeitpunkt des Empfangs", Z. 44)**, `Text`, `ToolCallId`, `Title`, `Status`, `PlanEntries`, `RawPayload`.
- Zeitpunkt und Sequenz werden zentral in `AcpSession.AppendEvent` (AcpSession.cs Z. 519–531) gesetzt: `Sequence = ++_nextSequence`, `TimestampUtc = _timeProvider.GetUtcNow()` — die Zeitquelle ist ein injizierter `TimeProvider`, in Unit-Tests also deterministisch steuerbar.
- Eventlog: `EventLog`-Property (Z. 118), Budget `MaxEventLogEntries = 4096` (Z. 13); beim Überschreiten werden die ältesten Einträge abgeschnitten (Z. 530–531). Hydratisierte Verläufe sehr langer Sessions können daher frühe Minuten nicht mehr enthalten.
- Wichtig: `TimestampUtc` des lokalen UserMessage-Echos wird beim clientseitigen Append gesetzt — d. h. die lokale Prompt-Ausgabe besitzt bereits einen echten Ereigniszeitpunkt und erfüllt damit die Zeitmarken-Anforderung „auch die Promptausgabe muss eine Zeitmarke auslösen" ohne Protokolländerung.

## 2. `AcpSessionViewModel` — Mapping, Merging, Hydratisierung

`src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs` (464 Z.):

- `AcpSessionEntry` (Z. 29–69): `Sequence`, `Kind` (`AcpSessionEntryKind`, Z. 10–26), `Text`, `Title`, `Status`, `ToolCallId`, `Heading`, `StatusText`, `ToolLine`, `StatusGlyph`, `StatusAutomationText`, `IsCollapsible`, `CollapsedText`. **Kein Zeitstempel-/Zeitmarken-Feld und kein Zeitmarken-Kind vorhanden.**
- Konstruktor (Z. 90–112): erst Events abonnieren, dann `session.EventLog` sortiert nach `Sequence` komplett durch `AppendEvent` hydratisieren; die Überlappung wird per `_seenSequences` dedupliziert (Z. 296–297, Sequenz 0 = manuell erzeugte Testevents, nie Duplikat). **Zeitmarken, die ausschließlich aus `(Kind, TimestampUtc)` des Ereignisstroms abgeleitet werden, sind auf diesem Pfad automatisch hydratisierungsidentisch** — das ist die im Requirement geforderte deterministische Rekonstruktion.
- `AppendEvent` (Z. 287–353):
  - ToolCall-Merging per `ToolCallId` (Z. 303–332): Statusupdates ersetzen den bestehenden Eintrag in-place, Titel/Text werden zusammengeführt.
  - Text-Chunk-Merging (Z. 334–350): unmittelbar aufeinanderfolgende Chunks gleicher Sprecherart (`Sequence == last.Sequence + 1`) werden zu einer wachsenden Karte konkateniert — `Entries[lastIndex] = last with { Sequence = entry.Sequence, Text = last.Text + entry.Text }`.
  - **Wechselwirkung mit Zeitmarken:** Ein über eine Minutengrenze laufender Textstrom ist heute eine einzige wachsende Karte; eine Zeitmarke „vor der ersten Ausgabe der neuen Minute" kann nur entstehen, wenn der Strom an der Grenze in zwei Karten gebrochen wird. Das Requirement benennt genau diesen Eingriff als zulässig. Umgekehrt gilt: ToolCall-Updates und Agent/Thought/User-Wechsel unterbrechen den Strom ohnehin — die Minutenlogik muss am **auslösenden Ereigniszeitpunkt**, nicht am Renderzeitpunkt hängen; `AcpSessionEntry` trägt den Zeitpunkt aktuell nicht, müsste also erweitert werden.
- `Map` (Z. 358–409) erzeugt die Einträge inkl. deutscher Übersetzungen (`TranslateStatus`, Z. 442–451) und Status-Glyphen (`StatusToGlyph`, Z. 434–440: ✓/✗/⊘/⟳).
- Sendepfad `SendPromptAsync` (Z. 194–212): s. inventory/prompt-pfade.md — Leerung erst nach Turn-Ende (Z. 204); bei Fehler bleibt der Text stehen und `ErrorMessage` wird gesetzt (Z. 210). `CanSendPrompt` (Z. 179) hängt nur an `PromptInput`/`IsInputEnabled` — **mehrfaches Senden während eines laufenden Turns ist heute weder verhindert noch gequeued**; `IsAgentWorking` (Z. 182–186, aus `RuntimeStatusChanged`) steuert nur die Fortschrittsanzeige.
- `Entries` ist eine `ObservableCollection<AcpSessionEntry>` (Z. 115); UI-Thread-Marshalling über `DispatcherInvokeFactory.CreateNonBlocking` (s. unten).
- Permission-Queue (`EnqueueInteraction`/`ShowNextPendingInteraction`, Z. 253–276) ist für Zeitmarken irrelevant, zeigt aber das etablierte Muster „überlappende Protokollereignisse geordnet darstellen".

## 3. `AcpSessionControl.xaml` — Symbole, Farben, Eingabe

`src/Softwareschmiede.App/Controls/AcpSessionControl.xaml` (326 Z.):

- **Eintragsart-Symbole ohne explizite Farbe** (die vom Issue beschriebene dunkle-Darstellung ist exakt so im Code):
  - Agentennachricht: `<TextBlock Text="💬" …/>` Z. 35 — kein `Foreground`.
  - Benutzernachricht: `<TextBlock Text="🗨" …/>` Z. 46 — kein `Foreground`.
  - Denkspur: `<TextBlock Text="💭" …/>` Z. 111 — kein `Foreground` (zusätzlich `Opacity="0.82"` auf dem Grid).
  - Werkzeug: `<TextBlock Text="🛠" …/>` Z. 123 — kein `Foreground`.
  - Gegenbeispiel mit Theme-Anbindung: das Status-Glyph des Werkzeugs (Z. 135–157) nutzt `DynamicResource AccentBrush` mit `DataTrigger`-Overrides auf `SuccessBrush`/`ErrorBrush`/`SecondaryTextBrush` je `Status` — unmittelbar angrenzendes, wiederverwendbares Muster.
- Alle Text-`TextBox`es nutzen `Foreground="{DynamicResource PrimaryTextBrush}"` bzw. `SecondaryTextBrush`; Karten `SurfaceBrush`/`BorderBrush` (`AcpEntryCardStyle`, Z. 20–27).
- Eingabefeld (Z. 304–316): `Text="{Binding PromptInput, UpdateSourceTrigger=PropertyChanged}"`, `IsEnabled="{Binding IsInputEnabled}"` — **nicht** an den Turn gebunden, d. h. die UI blockiert die Eingabe während des Turns bereits heute nicht; einzig das ViewModel leert spät. `AcceptsReturn=True`, Strg+Enter sendet (`OnPromptInputPreviewKeyDown`, xaml.cs Z. 42–50).
- Automation-IDs vorhanden für alle relevanten Elemente (`AcpSessionPanel`, `AcpEntriesList`, `AcpEntriesViewport`, `AcpPromptInput`, `AcpSendPromptButton`, `AcpWorkingIndicator`, `AcpPendingInteractionCard`, `AcpErrorMessage`, `AcpSessionStatusMessage`, `AcpPermissionOptionButton`, `AcpPromptExpandToggle`) — eine neue Zeitmarkenzeile braucht analoge Benamung; Requirement verlangt Automation-Name „Ausgaben um HH:mm".
- TemplateSelector `AcpSessionEntryTemplateSelector` (xaml.cs Z. 58–77): Mapping `AcpSessionEntryKind` → Template-Key, Fallback `AgentMessageEntryTemplate`. Neue Eintragsart ⇒ neuer Enum-Wert + Template + Case.
- Auto-Scroll-Logik in `OnEntriesScrollChanged` (xaml.cs Z. 28–38): verfolgt das Ende nur, wenn die Anwenderin nicht hochgescrollt hat — mit häufigeren kleinen Einträgen (Zeitmarken) unverändert funktional.

## 4. Themes und Farbressourcen

`src/Softwareschmiede.App/Themes/DarkTheme.xaml` / `LightTheme.xaml`:

- Struktur: je `Color x:Key="…Color"` + `SolidColorBrush x:Key="…Brush" Color="{StaticResource …Color}"`.
- DarkTheme-Auszug: `PrimaryTextColor #F0F0F0`, `SecondaryTextColor #A0A0A0`, `AccentColor #4CC2FF`, `SuccessColor #6CCB5F`, `ErrorColor #FF6B6B`, `WarningColor #FCE100`; Flächen `BackgroundColor #1C1C1C`, `SurfaceColor #2D2D2D`, `BorderColor #3D3D3D`.
- LightTheme enthält dieselben Schlüssel mit hellen Werten — `DynamicResource`-Verweise sind damit automatisch theme-tauglich. Für „dezente" Zeitmarken bieten sich die vorhandenen `SecondaryTextBrush`/`DisabledTextBrush`-Abstufungen an; ein neuer zentraler Schlüssel müsste in **beiden** Theme-Dateien gepflegt werden.

## 5. Zeitformatierung — vorhandene Muster

- `TaskDetailViewModel.cs` Z. 544: `$"⏸ Pausiert bis {…ToLocalTime():dd.MM.yyyy HH:mm}"`; Z. 2021: `status.TargetTime.ToLocalTime().ToString("HH:mm")` — exakt das vom Requirement genannte `HH:mm`-Muster in lokaler Benutzerzeit.
- `PauseWorkItemDialogViewModel.cs` Z. 73: `TimeZoneInfo.ConvertTime(pause, _timeProvider.LocalTimeZone)` — testbare Zeitzonenauflösung über `TimeProvider`.
- `ScmEventQueueViewModel.cs` Z. 399/467: `…ToLocalTime():g` — kompaktes Datum+Zeit-Muster bei mehrtägigen Angaben.
- Kein zentrales Zeitformatierungs-Helper vorhanden; die Formate sind an den ViewModel-Stellen inline.

## 6. Tests und Testserver

### Unit-Tests

- `src/Softwareschmiede.Tests/App/ViewModels/AcpSessionViewModelTests.cs` (347 Z., xUnit v3 + FluentAssertions): synchroner Test-Dispatcher, `ReplayableFakeAcpSession` (Z. 301–347) implementiert `IAcpSession` mit `FireUpdate`, manuell setzbarem `EventLog` und `RuntimeStatus`. Abgedeckt u. a.: Chunk-Merging (Z. 35), Hydratisierung nach Reattach (Z. 106), Deduplizierung gemergter/replayter Chunks (Z. 174), Collapsible-Logik (Z. 210/234), ToolLine/StatusGlyph (Z. 251–288), `SendPrompt_EnqueuesSessionPrompt` (Z. 140) — das Fake ist direkt für Zeitmarken- und Prompt-Leerungstests erweiterbar (Sequenz 0-Sonderregel für manuell erzeugte Testevents beachten, Kommentar Z. 294–296 im ViewModel).
- `src/Softwareschmiede.Tests/App/Controls/AcpSessionControlTests.cs` (93 Z.) — Control-Ebene.
- `TimestampUtc` wird in keinem bestehenden Test ausgewertet.

### `Softwareschmiede.AcpTestServer`

`src/Softwareschmiede.AcpTestServer/Program.cs` (374 Z.) — eigenständiger Konsolenprozess, der als „Devin"-Executable registriert wird und ACP über stdin/stdout JSON-RPC spricht:

- `session/prompt` (Z. 269–315): sendet `user_message_chunk`-Echo, `agent_thought_chunk` („ACP_TEST_THOUGHT"), `plan`, `tool_call` („ACP_TEST_TOOL"); je nach Szenario `session/request_permission` (Optionen „Einmal erlauben"/"Ablehnen") oder direkt `tool_call_update` + `FinishPromptAsync("end_turn")` (Z. 141–150: Response mit `stopReason`).
- `ACP_TEST_BUSY:`-Präfix verzögert die Verarbeitung um 2,5 s — vorhandenes Mittel, um im E2E einen laufenden Turn zu erzeugen (direkt nutzbar für „Eingabefeld leert sich sofort, während der Turn läuft").
- `session/load` unterstützt (Z. 251–268), inkl. Szenarien `auth_required`/`session not found`.
- Konfiguration über Umgebungsvariablen/Argumente (Szenario `permission`/`happy` u. a.).

### E2E

`src/Softwareschmiede.Tests/E2E/E2E_AcpSessionMode.cs` (260 Z.) — **bereits konsolidierte** Methode `AcpSessionMode_StructuredUiPermissionReattachAndTranscriptExport_E2E`: strukturierte Updates, Permission-Beantwortung, geometrische Layout-Assertions, mehrzeilige Eingabe mit Höhenbegrenzung, zugeklappte Langprompts, Strg+Enter-Pfad, Busy-Indikator, **UI-Neuanbindung mit Hydratisierung** (GoBack/OpenFirstTask, Z. ~120 ff.), Transkript-Export. Neue ACP-Chat-Aspekte (Zeitmarken, sofortige Prompt-Leerung, Symbol-Sichtbarkeit) gehören konventionsgemäß hier oder in einen bestehenden konsolidierten Lauf angehängt — nicht in neue Einzeltestmethoden.

`src/Softwareschmiede.Tests/E2E/WpfTestBase.cs`:

- `WaitForElement`/`WaitWhileMainHandleIsMissing` — bei Timeout zuerst das App-Log der gestarteten Instanz prüfen (`src/Softwareschmiede.App/bin/<Config>/<TFM>/logs/softwareschmiede-*.log`, vgl. CLAUDE.md).
- `CaptureEvidence(element, fileName)` (Z. 1151–1166) — Screenshot-Nachweis für UI-Befunde (geeignet für die manuelle/automatisierte Symbol-Sichtbarkeits-Dokumentation in beiden Themes).
- Kategorisierung: E2E/ConPTY/Clipboard/echte Prozessstarts laufen in der `OsInterface`-Lane (vgl. Kopfkommentare z. B. `E2E_AutoShutdown.cs` Z. 18–19: Regular-Lauf `--filter "Category!=OsInterface"`); in dieser Sandbox `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` inline setzen; `dotnet test` nie im Hintergrund.
