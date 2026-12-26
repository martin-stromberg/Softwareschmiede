# Bestandsaufnahme – Schritt 19 (Isolationsbruch / Wiederanlauf)

Erstellt am: 2026-12-26. Basiert auf eigener Code- und Systembefundprüfung im Worktree
sowie auf Live-Forensik der produktiven Maschine.

## 1. Forensische Ermittlungsfragen (a–c) — selbst geprüfte Antworten

### (a) Welcher Prozess schreibt den Registry-Eintrag?

**Antwort: `devin-updater.exe` der Devin CLI — belegt durch Stringanalyse der Binärdatei.**
Die Kopie unter
`C:\Users\Martin\AppData\Local\Softwareschmiede\orchestration-sessions\9811a494…\plugins\devin-acp\home\AppData\Local\devin\cli\bin\devin-updater.exe`
enthält im Klartext die Zeichenfolgen `open HKCU\Environment`, `write updated PATH to registry`,
`# Added by Devin installer`, `could not determine LOCALAPPDATA directory` sowie den Quellpfad
`chisel-updater/src/layout.rs` (Rust-Binary). Mechanismus: Der Updater läuft innerhalb der
isolierten Session, installiert die neue CLI-Version in das — per Umgebungsvariablen
umgeleitete — isolierte `LOCALAPPDATA` (`…\plugins\devin-acp\home\AppData\Local\devin\cli`) und
registriert diesen bin-Pfad anschließend in `HKCU\Environment\Path`. Die Registry ist durch die
Umgebungsvariablen-Umleitung **nicht** virtualisiert: `HKCU\Environment` ist die reale, persistente
Benutzerumgebung. Der Schreibvorgang wirkt also außerhalb der Isolation, obwohl der Installations-
pfad selbst flüchtig ist. Zeitstempel-Befund (selbst geprüft): `devin.exe` der Session-Kopie und
`_versions\3000.18.13` tragen `26.12. 00:15`, passend zum erfolgreichen Worker-Prompt; das Update
auf 3000.18.13 ist der auslösende Kontext.

Reproduzierbarkeit: strukturell reproduzierbar — jedes Devin-CLI-Selbstupdate innerhalb einer
isolierten Session schreibt erneut einen session-internen Pfad in die reale Benutzerumgebung.
Ein kontrollierter Live-Nachweis des Schreibzugriffs selbst (ProcMon o. ä.) wurde nicht
durchgeführt; die Zuordnung gilt durch die eindeutigen Binärstrings und den exklusiven
Zeit-/Pfadzusammenhang als belegt, der Issue-Punkt „Laufzeitbeweis" bleibt als externe
Herteller-Eskalation offen.

### (b) Warum sieht die Host-Anwendung den verschmutzten PATH?

**Antwort: Prozessumgebungs-Snapshot + Anwendungsneustart um 07:56.**
`Environment.GetEnvironmentVariable("PATH")` im Hostprozess liefert den beim Prozessstart
geerbten Snapshot. Die Verschmutzung entstand um 00:15; die produktive Anwendung
(`C:\Users\Martin\Desktop\Softwareschmiede-Projektleiter\Softwareschmiede.exe`, PID 42680) wurde
am **26.12.2026 um 07:56:11 gestartet** (selbst geprüft via Win32_Process.CreationDate) — zu diesem
Zeitpunkt erbte der neue Prozess den bereits verschmutzten Benutzer-PATH (Explorer übernimmt
Registry-Änderungen über WM_SETTINGCHANGE und gibt sie an Kindprozesse weiter). Die zuvor laufende
Instanz hatte einen sauberen Snapshot — deshalb begann die fail-closed-Schleife erst mit dem
Anwendungsneustart. Die Session-Prozess-Umgebung wird nicht „anders zusammengestellt" im relevanten
Sinne: Der Resolver läuft im Hostprozess, nicht in der Session.

### (c) Warum beginnt die Neustart-Schleife erst um 07:56 — was war der Auslöser?

**Antwort: Der Anwendungsneustart der Softwareschmiede um 07:56:11, nicht eine neue Verschmutzung.**
Die PATH-Verschmutzung lag seit 00:15 vor, war aber für die damals laufende Anwendung unsichtbar
(Snapshot). Auslöser des Neustarts selbst ist nicht zweifelsfrei belegbar — naheliegend ist ein
manueller Neustart im Zuge der Turn-Stall-Untersuchung (#603) am selben Morgen. Kein Systemreboot
(LastBootUpTime 21.12. 20:39, selbst geprüft). Der Befund widerlegt die Lesart „neues Ereignis um
07:56" und bestätigt: Jeder Anwendungsneustart nach einer Verschmutzung aktiviert den Defekt —
die Verschmutzung ist persistent wirksam, auch wenn die Session längst weggeräumt ist.

## 2. Code-Befunde (selbst geprüft, Stand des Worktree-Branch)

### Executable-Auflösung

- `src/Softwareschmiede/Infrastructure/Orchestration/DevinNativeExecutableResolver.cs`:
  PATH-Kandidaten aller PATH-Verzeichnisse werden als native devin.exe akzeptiert (MZ-Prüfung),
  bei >1 unterschiedlichem Treffer fail-closed `InvalidOperationException` (Zeilen 65–80).
  Keinerlei Filterung session-interner Pfade. Präzedenz: expliziter Parameter → persistierte
  Plugin-Einstellung (`Softwareschmiede.Devin.ExecutablePath`) → `SOFTWARESCHMIEDE_DEVIN_EXE` → PATH
  (Zeilen 99–136). Explizite Konfiguration löst Mehrdeutigkeit bereits heute verbindlich auf —
  sie ist die dokumentierte Sofortmaßnahme.
- Tests: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinNativeExecutableResolverTests_PathResolution.cs`
  — Shim-Verwurf, Mehrdeutigkeit, Bare-Command-Prezedenz; keine session-internen Fälle.

### Isolation

- `src/Softwareschmiede/Infrastructure/Orchestration/IsolatedAcpProcessFactory.cs`: Kindumgebung wird
  vollständig geleert und aus System-Whitelist (inkl. `PATH` vom Host!) plus kontrollierten
  Home-Overrides (HOME/USERPROFILE/APPDATA/LOCALAPPDATA innerhalb des Sessionroots, validiert gegen
  Symlinks und Root-Escape, Zeilen 104–159) neu aufgebaut. **Grenze: keine Registry-Virtualisierung** —
  bestätigt den Isolationsbruch als strukturell, nicht als Implementierungsfehler einzelner Pfade.
- `OrchestrationSessionRootLayout.cs`: Sessionroot-Layout `…\orchestration-sessions\<id>\plugins\<pluginId>`;
  das Segment `orchestration-sessions` ist produktseitig kontrolliert und stabil
  (`ProjectOrchestrationSessionManager.cs:195`).

### Neustart-/Backoff-Logik

- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs`:
  - Fehlerpfad der Hauptschleife (Zeilen ~574–638): `_consecutiveFailures`++, Backoff
    `min(5s · 2^(n-1 bis max 2^6), 5min)` — die beobachtete Endlosschleife im 5-Minuten-Takt ist die
    erreichte Kappe bei unverändert identischem Fehler. Keine Unterscheidung transient/deterministisch,
    keine Eskalationsstufe, Fehlermeldung jedes Mal identisch ins Transkript.
  - `MarkDeliverySucceeded` (Zeile 1236): Reset von `_consecutiveFailures` und `_lastUnhandledError`.
  - `_lastUnhandledError` wird projektbezogen über `ProjectOrchestrationHostRuntimeSnapshot` →
    `ProjectOrchestrationInsightService` → `ProjectDetailViewModel.BuildOpenOrchestrationErrorText`
    im Fehlerbereich der Projektansicht angezeigt (bereits vorhandener Sichtbarkeitspfad —
    Anschluss für die Eskalation, nichts Neues erfinden).

### Sichtbarkeit / Lokalisierung

- `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs` Zeilen 892–924: Fehlertexte werden
  im ViewModel aus strukturierten Fakten mit `UiStrings.Get(...)` lokalisiert zusammengesetzt —
  etabliertes Muster (Backend liefert Fakten, UI lokalisiert), z. B. Quarantänetexte.
- `src/Softwareschmiede.App/Localization/UiStrings.resx` (de, neutral) und `UiStrings.en.resx`:
  bestehende `Orch_*`-Schlüssel in beiden Dateien.

## 3. Querschnittsliste (repoweite Verwendungen des betroffenen Musters)

- `orchestration-sessions`-Pfadsegment: `ProjectOrchestrationSessionManager.cs:195` (Erzeugung),
  `OrchestrationRetentionService.cs` (Aufräumung). Kein weiterer produktiver Pfad erzeugt dieses Segment.
- `DevinNativeExecutableResolver`: Verwendung im Devin-Backend/Plugin
  (`DevinOrchestrationAgentBackend`, Aktivierungsprobe `DevinOrchestrationActivationProbe`) —
  beides host-seitige Auflösungen; die Session selbst löst ihre eigene Kopie niemals über den
  Resolver auf (sie wird mit dem bereits aufgelösten Pfad gestartet). Eine Filterung
  session-interner Kandidaten gefährdet daher keinen legitimen Auflösungspfad.
- PATH-Übernahme in die Kindumgebung: `IsolatedAcpProcessFactory` Whitelist `PATH` — eine
  Verschmutzung des Host-PATH propagiert zusätzlich in jede neue Session (sekundärer Befund,
  im Rahmen der Erkennungsmeldung dokumentiert; eine kontrollierte Kind-PATH-Neuaufbaulogik
  ist ausdrücklich NICHT Teil dieses Schritts — Risiko funktionaler Brüche der CLI).

## 4. Offene Eingrenzungen / Scope-Entscheidungen

- Kein automatischer Registry-Eingriff des Produkts (Benutzerhoheit; Issue-Risikoanalyse).
- Kein Deaktivieren des Devin-Auto-Updates ohne Herstellerschalter — externe Eskalation, kein
  Produktcode. Die Erkennung + Abhilfeanleitung ist die produktseitige Erfüllung von AK-1.
- Explizite Konfiguration bleibt ungefiltert/strikt (fail-closed).
