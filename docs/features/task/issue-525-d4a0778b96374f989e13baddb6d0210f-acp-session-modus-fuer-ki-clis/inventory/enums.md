# Enums (Bestand)

## `TerminalProviderCapabilities`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Enums/TerminalProviderCapabilities.cs`

`[Flags]`-Enum. **Kein `SupportsAcp`-Wert vorhanden.**

| Wert | Bedeutung |
|------|-----------|
| `None = 0` | Keine besonderen Terminal-Fähigkeiten. |
| `SupportsPty = 1` | CLI kann in einer Pseudo Console (ConPTY/PTY) laufen. |
| `RequiresPty = 2` | CLI benötigt echte Pseudo Console, versagt ohne TTY. Devin, ClaudeCli, Codex, GitHubCopilot deklarieren `RequiresPty \| SupportsPty`. |

## `PluginSettingFieldType`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/PluginSettingFieldType.cs`

| Wert | Bedeutung |
|------|-----------|
| `Text` | Einzeiliger Text. |
| `Secret` | Maskiertes Passwort-/Token-Feld. |
| `Url` | URL-Eingabe. |
| `Integer` | Ganzzahl. |
| `Boolean` | Checkbox. |
| `Enum` | Auswahl über feste Werte (`PluginSettingField.EnumOptions`, ComboBox-Template existiert bereits in `SettingsView.xaml` + `PluginSettingFieldTemplateSelector`). |
| `FilePath` | Dateipfad mit Auswahldialog. |
| `CommandLineParameters = 8` | CLI-Parameter-Feld mit Hilfe-Button (Wert 7 reserviert). |

## `CliRuntimeStatus`
Datei: `src/Softwareschmiede/Infrastructure/Terminal/PseudoConsoleSession.cs` (Zeilen 650–658)

| Wert | Bedeutung |
|------|-----------|
| `Inactive` | Kein laufender CLI-Prozess. |
| `Running` | CLI hat kürzlich Ausgabe/Eingabe verarbeitet. |
| `WaitingForInput` | Keine I/O-Aktivität seit `WaitingThreshold` (Default **4 s**, `PseudoConsoleSessionContext.WaitingThreshold`) — die reine Inaktivitäts-Heuristik, die im ACP-Modus durch Protokoll-Anfragen ersetzt werden soll. |

## `WorkItemRunStatus`
Datei: `src/Softwareschmiede/Domain/Enums/WorkItemRunStatus.cs`

| Wert | Bedeutung |
|------|-----------|
| `Running` | CLI läuft/verarbeitet. |
| `WaitingForInput` | CLI wartet vermutlich auf Benutzereingabe. Mapping über `CliRuntimeStatusExtensions.ToWorkItemRunStatus()` (`CliRuntimeStatus.Inactive` → `null`). |

## `ScmPromptReadyStatus`
Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (Zeilen 9–21)

| Wert | Bedeutung |
|------|-----------|
| `Unknown` | Kein verifizierter Eingabeprompt. |
| `Ready` | Bestätigter KI-Eingabeprompt für den aktuellen Lauf. |
| `Busy` | Turn oder Benutzereingabe läuft. |
| `TrustPrompt` | CLI wartet auf Vertrauensentscheidung (Workspace-Trust-Dialog). |
| `Exited` | Gebundener Lauf beendet/fehlgeschlagen. |

## `CliProcessStatus`
Datei: `src/Softwareschmiede/Application/Services/AiExecutionService.cs` (Zeilen 912–920)

| Wert | Bedeutung |
|------|-----------|
| `Started` | Prozess läuft. |
| `Stopped` | Prozess wurde gestoppt. |
| `Error` | Prozess mit Fehler beendet. |

## `TerminalExecutableStatus`
Datei: `src/Softwareschmiede/Infrastructure/Terminal/TerminalExecutableResolver.cs`

| Wert | Bedeutung |
|------|-----------|
| `Direct` | Executable direkt startbar (`.exe`/endungslos). |
| `CmdWrapped` | `.cmd`/`.bat`-Shim → zu `cmd.exe /d /s /c` normalisiert. |
| `NotFound` | Kein Treffer in `WorkingDirectory`/`PATH` (PATHEXT). |
| `NotExecutable` | Treffer nicht per `CreateProcess` ausführbar (z. B. `.ps1`). |

## `TerminalBackendRecommendation`
Datei: `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionDiagnostics.cs` (Zeilen 15–25)

| Wert | Bedeutung |
|------|-----------|
| `Pty` | PTY-/ConPTY-Backend. |
| `Pipe` | Pipe-Fallback-Backend. |
| `Error` | Start nicht möglich (harter Fehler). |

## `ScmCliRecognitionState`
Datei: `src/Softwareschmiede/Application/Services/ScmCliPromptProfile.cs` (im selben File wie die Profile)

| Wert | Bedeutung |
|------|-----------|
| `Unknown` | CLI nicht erkannt. |
| `Supported` | Erkannte CLI mit unterstützter Version. |
| `Unsupported` | Erkannte CLI außerhalb der Versionsrange (manuell bestätigbar). |

## `ScmExchangeAccessStatus`
Datei: `src/Softwareschmiede/Application/Services/ScmCliAccessEvaluator.cs` (Zeile 10; verwendet von `CheckExchangeAccessAsync`)

| Wert | Bedeutung |
|------|-----------|
| `Supported` | Antwortkanal nachgewiesen nutzbar (Dateitool-Probe bestanden). |
| `Denied` | Kanal strukturell verweigert. |
| `Unknown` | Kanalverfügbarkeit ungeklärt (z. B. Probe ausstehend). |

## `PluginType` (Kontext)
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Enums/PluginType.cs`

Devin trägt `PluginType.DevelopmentAutomation` → Registrierung als `IAiPlugin` im `PluginManager`.
