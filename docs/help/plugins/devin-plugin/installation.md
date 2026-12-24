← [Zurück zur Übersicht](index.md)

# Devin-Plugin - Installation und Konfiguration

## Voraussetzungen

| Komponente | Erforderlich | Beschreibung |
|-----------|-----------|--------------|
| Devin CLI | Ja | Lokaler CLI-Agent mit dem Aufruf `devin` |
| Devin-Konto mit CLI-Zugriff | Ja | Anmeldung erfolgt in der Devin CLI |
| Git-Arbeitsverzeichnis | Ja | Die Softwareschmiede startet Devin im lokalen Aufgaben-Repository |

## Devin CLI installieren

Installiere die Devin CLI gemaess offizieller Dokumentation: https://docs.devin.ai/cli.

Unter Windows kann die Installation per Installer oder in PowerShell erfolgen:

```powershell
irm https://static.devin.ai/cli/setup.ps1 | iex
```

Nach der Installation muss der Befehl `devin` in PowerShell, Windows Terminal oder Git Bash verfuegbar sein:

```powershell
devin --version
```

## Anmeldung

Die Authentifizierung gehoert zur Devin CLI und wird nicht in der Softwareschmiede konfiguriert.

```powershell
devin auth login
```

Folge anschliessend den Anweisungen der CLI. Den Status kannst du mit folgendem Befehl pruefen:

```powershell
devin auth status
```

Die Softwareschmiede speichert fuer Devin keine Tokens, API Keys oder Authentifizierungs-Umgebungsvariablen.

## Plugin-Einstellungen

Oeffne in der Softwareschmiede **Einstellungen -> Plugins** und waehle **Devin CLI**.

| Feld | Credential-Key | Beschreibung |
|------|----------------|--------------|
| Devin CLI Pfad | `Softwareschmiede.Devin.ExecutablePath` | Optionaler Startwert fuer die `devin`-Executable, ueblicherweise ein absoluter Pfad. Auch nur der Kommandoname ohne Verzeichnisangabe (`devin` oder `devin.exe`) ist zulaessig, wenn er ueber `PATH` auffindbar ist. Leer bedeutet: `devin` wird ueber `PATH` aufgeloest. |
| Kommandozeilenparameter | `Softwareschmiede.Devin.CommandLineParameters` | Optionale Zusatzparameter fuer jeden Devin-Aufruf. |
| Session-Modus | `Softwareschmiede.Devin.SessionMode` | Auswahl `Konsole` (Standard) oder `ACP`. ACP zeigt die Arbeit von Devin als strukturierten Chat mit Nachrichten, Werkzeugen und Rueckfragen statt als Terminal. Wirkt beim naechsten Start der KI; bei Startproblemen mit ACP jederzeit auf `Konsole` zurueckstellbar. |

## Session-Modus (Konsole oder ACP)

Das Devin-Plugin kann die CLI auf zwei Arten hosten:

- **Konsole** (Voreinstellung): Die bewaehrte Terminalansicht — Devin laeuft in der eingebetteten Konsole wie bisher.
- **ACP**: Devin wird als Agent-Client-Protocol-Server (`devin acp`) gestartet; die Aufgabenansicht zeigt die Sitzung als strukturierten Verlauf mit Nachrichten, Denkspur, Werkzeugaufrufen mit Status, Plaenen und per Klick beantwortbaren Berechtigungsanfragen. Ausgabetexte sind markier- und kopierbar; eine animierte Anzeige oberhalb des Eingabefelds signalisiert laufende Verarbeitung, und eigene Nachrichten lassen sich per **Senden** oder **Strg+Enter** absenden. Ein fluechtiger Mitschnitt des Sitzungsverlaufs laesst sich ueber die Schaltflaeche **ACP-Transkript** in der Aufgabenansicht als `.acptranscript`-Datei exportieren — er steht nur bis zum Ende der laufenden Anwendung zur Verfuegung. Die Eintragsart-Symbole am linken Rand des Verlaufs (Nachricht, Denkspur, Werkzeug) sowie die Statussymbole der Werkzeugaufrufe (✓ Erfolg, ✗ Fehler, ⊘ abgebrochen, ⟳ laufend) folgen dem jeweils aktiven Design-Modus und bleiben im dunklen wie im hellen Theme lesbar.

Voraussetzung fuer den ACP-Modus ist eine aktuelle Devin-Version, die das `acp`-Subkommando beherrscht. Schlaegt der Start fehl, erscheint eine verstaendliche Fehlermeldung mit dem Hinweis auf die Installation bzw. den Rueckfall auf `Konsole`; die Aufgabe wird nicht als laufend markiert. Details zur Bedienung der ACP-Ansicht stehen in der [Terminal-Integration](../../terminal/index.md).

Der `ExecutablePath` ist nur noetig, wenn `devin` nicht ueber `PATH` gefunden wird oder bewusst eine bestimmte Installation verwendet werden soll.

Fuer die smarte Orchestrierung gilt zusaetzlich: Ein dort verwendeter Kommandoname ohne Verzeichnisangabe wird ueber `PATH` aufgeloest und muss eine native, shim-freie und eindeutig bestimmbare `devin.exe` ergeben. Shims, nicht ausfuehrbare Dateien oder mehrere unterschiedliche native Treffer werden fuer die Orchestrierung nicht akzeptiert; die interaktive Nutzung bleibt davon unveraendert.

## CLI-Parameter

Das Plugin startet ohne Zusatzparameter eine interaktive Devin-Sitzung:

```powershell
devin
```

Ein Prompt oder Devin-Optionen koennen ueber die Aufgaben-Ausfuehrung und ueber das Feld **Kommandozeilenparameter** an die CLI weitergegeben werden. Im ACP-Modus werden nur die Optionen als Startflags uebernommen, die `devin acp` selbst kennt (`--model`, `--agent-type`, `--refusal-fallback`, `--process-model`, `--cloud`). `--permission-mode` wird dort nicht als Startflag verwendet, sondern nach dem Verbindungsaufbau als ACP-Session-Modus aktiviert (z. B. `bypass`). Relevante Devin-Parameter sind unter anderem:

| Parameter | Bedeutung |
|-----------|-----------|
| `<prompt>` | Initiale Nachricht fuer eine neue Sitzung |
| `--continue`, `-c` | Letzte Sitzung im aktuellen Verzeichnis fortsetzen |
| `--resume <SESSION_ID>`, `-r <SESSION_ID>` | Bestimmte Sitzung fortsetzen |
| `--print [PROMPT]`, `-p [PROMPT]` | Antwort ausgeben und Prozess beenden |
| `--prompt-file <FILE>` | Initialen Prompt aus Datei laden |
| `--model <MODEL>` | Modell fuer die Sitzung setzen |
| `--permission-mode <MODE>` | Berechtigungsmodus der Devin CLI setzen |

Bei interaktiven Laeufen bleibt die eingebettete Terminaloberflaeche die Schnittstelle fuer Ein- und Ausgaben.
