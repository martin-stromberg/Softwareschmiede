# Plugin-System — Installation und Konfiguration

## Voraussetzungen

| Plugin | Voraussetzung |
|--------|---------------|
| `GitHubPlugin` | GitHub Personal Access Token; GitHub CLI (`gh`) nur für die optionalen Aktionen Issue-/PR-Anlage und PR-Abschluss sowie für Agenten-Sitzungen — lesende Zugriffe und Überwachung laufen über HTTP ohne `gh` |
| `BitbucketPlugin` | Git und curl installiert; BitBucket Cloud oder Self-Hosted Account |
| `LocalDirectoryPlugin` | Git installiert |
| `ClaudeCliPlugin` | Claude Code CLI (`claude`) installiert; optionaler Anthropic API Key |
| `GitHubCopilotPlugin` | GitHub Copilot CLI (`copilot`) installiert und eingeloggt |
| `CodexPlugin` | Codex CLI (`codex`) installiert und eingeloggt |
| `DevinPlugin` | Devin CLI (`devin`) installiert und mit `devin auth login` eingeloggt |
| `AiSimulatorPlugin` | Keine — nur für Tests |

## Plugin-Verzeichnis

Jedes Plugin muss im "plugins"-Verzeichnis der Anwendung abgelegt sein. Der `PluginManager` betrachtet als Ladekandidaten DLLs direkt im Verzeichnis sowie je Unterordner der ersten Ebene nur die zum Ordnernamen passende DLL (`<Ordner>\<Ordner>.dll`); übrige DLLs dort sind Abhängigkeiten des Plugins.

Zusätzlich gilt eine fest kodierte Whitelist: Nur die mit der Anwendung ausgelieferten Plugin-Assemblies (Dateiname und echter Assembly-Name müssen übereinstimmen) werden geladen. Fremde DLLs im Plugin-Verzeichnis werden nicht ausgeführt und erzeugen einen Warn-Eintrag im Anwendungsprotokoll.

Mit dem Kompilieren des Anwendungsprojekts werden die im Projekt enthaltenenen Plugins in das Buildverzeichnis kopiert, so dass sie auch ind er ENtwicklungsumgebung autmatisch verfügbar sind.

## Plugin-Einstellungen konfigurieren

Plugin-Einstellungen werden in der **Einstellungsseite** verwaltet:

1. In der Seitenleiste auf **Einstellungen** klicken.
2. Plugin in der Liste wählen.
3. Felder ausfüllen (z.B. Token, URL).
4. Auf **Speichern** klicken — Werte werden im Windows Credential Store abgelegt.

### Einstellungsfelder je Plugin

**GitHubPlugin**

| Feld | Beschreibung |
|------|--------------|
| Token | GitHub Personal Access Token (PAT) mit `repo`-Scope. Für private Organisationen kann zusätzlich `read:org` erforderlich sein. Zum Lesen von Code-Scanning-Alerts muss der Token Zugriff auf Code-Scanning-Alerts des Repositories haben. |
| Personal Access Token des separaten Kontos | Optionaler PAT eines eigenen Bot-Kontos für den Überwachungsmodus „Separates Konto" (Notifications-Inbox). Empfohlene Scopes: `notifications` + `repo`; das Bot-Konto benötigt Collaborator-Schreibrecht auf den überwachten Repositories. Pflicht, sobald der Überwachungsmodus „Separates Konto" gewählt ist. |
| Automatischer PR-Abschluss | Aktiviert den automatischen Abschluss gespeicherter Pull Requests nach erfolgreichen zugeordneten Actions. Standard: deaktiviert. |
| Abschlussstrategie | Strategie fuer den automatischen Abschluss: `Merge`, `AutoMerge` oder `ApprovalOnly`. Standard: `Merge`. |
| Merge-Methode | Merge-Methode fuer direkte Merges: `Merge`, `Squash` oder `Rebase`. Standard: `Squash`. |
| Protected-Branch-Bypass erlauben | Erlaubt Abschlussversuche mit administrativem Bypass (`gh pr merge --admin`), sofern GitHub und Token dies unterstuetzen. Standard: deaktiviert. |

**BitbucketPlugin**

| Feld | Beschreibung |
|------|--------------|
| Hosting-Modus | Cloud oder Self-Hosted |
| BitBucket Username | E-Mail oder Benutzername |
| App Password | App Password / Token mit `repository:read`, `repository:write`, `pullrequest:write` |
| BitBucket Workspace | Workspace-Name (Cloud) oder Project Key (Self-Hosted) |
| BitBucket URL (Self-Hosted) | Basis-URL der Self-Hosted-Installation (nur bei Self-Hosted erforderlich) |
| Jira Base URL | (Optional) Jira Cloud Basis-URL |
| Jira Project Key | (Optional) Jira Project Key |
| Jira Login E-Mail | (Optional) Jira API Benutzername |
| Jira API Token | (Optional) Jira API Token |

Für detaillierte Anleitung siehe [BitBucket-Plugin — Installation & Konfiguration](bitbucket-plugin/installation.md).

**ClaudeCliPlugin**

| Feld | Beschreibung |
|------|--------------|
| Anthropic API Key | Wird als `ANTHROPIC_API_KEY`-Umgebungsvariable übergeben. Optional, wenn Claude CLI bereits über OAuth angemeldet ist. |

**CodexPlugin**

| Feld | Beschreibung |
|------|--------------|
| ExecutablePath | Optionaler absoluter Pfad zur `codex`-Executable. Leer bedeutet: `codex` wird über `PATH` aufgelöst. |
| CommandLineParameters | Optionale zusätzliche Argumente für die Codex CLI. Der Wert wird ausschließlich aus der Anwenderkonfiguration übernommen; automatische Defaults werden für Codex nicht eingetragen. Ein leer gespeicherter Wert bedeutet bewusst: keine zusätzlichen Parameter. |

**DevinPlugin**

| Feld | Beschreibung |
|------|--------------|
| ExecutablePath | Optionaler absoluter Pfad zur `devin`-Executable oder nur der Kommandoname ohne Verzeichnisangabe (`devin`/`devin.exe`), sofern ueber `PATH` auffindbar. Leer bedeutet: `devin` wird ueber `PATH` aufgeloest. |
| CommandLineParameters | Optionale zusaetzliche Argumente fuer die Devin CLI, z. B. `--continue`, `--resume <SESSION_ID>`, `--print`, `--prompt-file <FILE>`, `--model <MODEL>` oder `--permission-mode <MODE>`. |

Devin-Zugangsdaten werden nicht in der Softwareschmiede konfiguriert. Die Anmeldung bleibt vollstaendig bei der Devin CLI:

```powershell
devin auth login
```

Details siehe [Devin-Plugin](devin-plugin/index.md).

## Standard-Plugin festlegen

In den **Einstellungen** lässt sich das Standard-SCM-Plugin und das Standard-KI-Plugin auswählen:

- Registerkarte **Quellcodeverwaltung** → Abschnitt „Standard SCM-Plugin"
- Registerkarte **KI** → Abschnitt „Standard KI-Plugin"

Diese Auswahl gilt als Fallback, wenn eine Aufgabe kein explizites Plugin vorgibt.

## Überprüfung

- Über `IKiPlugin.CheckHealthAsync` kann geprüft werden, ob das CLI erreichbar ist (z.B. `claude --version`).
- Fehler beim Plugin-Aufruf erscheinen im Aufgabenprotokoll.
