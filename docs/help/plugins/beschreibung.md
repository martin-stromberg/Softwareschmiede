# Plugin-System — Beschreibung

## Zweck

Das Plugin-System trennt die Kernlogik der Softwareschmiede von den konkreten Integrationen. So kann die Anwendung unterschiedliche Git-Provider und KI-Tools nutzen, ohne dass die Kernanwendung geändert werden muss.

## Funktionsweise

Jedes Plugin implementiert `IPlugin` und gehört einem von zwei Typen an:

| Typ | Interface | Aufgabe |
|-----|-----------|---------|
| `SourceCodeManagement` | `IGitPlugin` | Klonen, Branchen, Committen, Pushen, Pull Requests |
| `DevelopmentAutomation` | `IKiPlugin` | KI starten, Agentenpaket deployen, Tests ausführen |

### Verfügbare Plugins

| Plugin | Typ | Beschreibung |
|--------|-----|--------------|
| `GitHubPlugin` | SCM | GitHub-Integration über direkte HTTP-API-Aufrufe (`gh` nur für Issue-/PR-Anlage und PR-Abschluss) |
| `BitbucketPlugin` | SCM | BitBucket Cloud und Self-Hosted (Server/Data Center); Jira-Integration |
| `LocalDirectoryPlugin` | SCM | Arbeitet direkt auf einem lokalen Verzeichnis ohne Remote |
| `ClaudeCliPlugin` | KI | Claude Code CLI – nutzt `claude` CLI mit Stream-JSON-Output |
| `GitHubCopilotPlugin` | KI | GitHub Copilot CLI – nutzt `copilot` CLI |
| `CodexPlugin` | KI | Codex CLI – nutzt `codex` CLI aus der Anwendung heraus |
| `DevinPlugin` | KI | Devin CLI – nutzt `devin` als lokalen interaktiven Coding-Agent ueber die eingebettete Terminaloberflaeche |
| `AiSimulatorPlugin` | KI | Simulierter KI-Agent für Entwicklung und Tests |

### Einstellungen

Jedes Plugin deklariert Einstellungsgruppen (`PluginSettingGroup`) mit typisierten Feldern (`PluginSettingField`). Werte werden verschlüsselt im Windows Credential Store gespeichert unter dem Schlüssel `<PluginPrefix>.<FieldKey>`.

Das Standard-SCM-Plugin und das Standard-KI-Plugin werden in den App-Einstellungen hinterlegt und per `PluginDefaultSettingsService` verwaltet.

### Zugangsdaten und Sicherheit

Der GitHub-Token bleibt ausschließlich verschlüsselt im Windows Credential Store gespeichert. Für Git-Operationen wie Klonen, Push, Pull und das Abrufen von Branches wird er nur innerhalb des laufenden Prozesses als Authentifizierungs-Header an GitHub übergeben — er landet weder in Repository-URLs noch in Befehlszeilen oder Dateien.

Alle Git-Operationen der SCM-Plugins (GitHub und Bitbucket) laufen ausschließlich über die gesicherte HTTPS-Verbindung; das in früheren Versionen abgeschaltete Sicherheitsmerkmal zur Überprüfung der Serveridentität bei SSH-Verbindungen wird nicht mehr umgangen. Repository-Adressen im SSH-Format (z. B. `git@github.com:owner/repo`) dürfen weiterhin bei der Verknüpfung angegeben werden — sie werden bei der Verwendung automatisch in die HTTPS-Form umgewandelt, ebenso die in bereits geklonten Arbeitskopien hinterlegte Verbindungsadresse beim nächsten Push, Pull oder Pull-Request-Bezug. Für den Anwender ist keine Aktion nötig; lediglich Adressen, die sich nicht eindeutig in eine HTTPS-Adresse überführen lassen (etwa SSH-Verbindungen auf einem abweichenden Port), werden beim Klon mit einer verständlichen Meldung abgelehnt.

Das Laden der Plugins selbst ist ebenfalls abgesichert: Nur die mit der Anwendung ausgelieferten Plugin-Assemblies werden aus dem `plugins`-Verzeichnis geladen (Whitelist über Datei- und Assembly-Namen); fremde DLLs werden übersprungen und im Protokoll als Warnung festgehalten.

Frühere Versionen hatten den Token zusätzlich im Klartext in der Datei `_netrc` (Windows) bzw. `.netrc` im Benutzerprofil hinterlegt. Beim Programmstart entfernt das GitHub-Plugin diese älteren GitHub-Einträge (`github.com` und `api.github.com`) automatisch aus einer vorhandenen Datei — Einträge anderer Anbieter (z. B. Bitbucket oder selbst gehostete Server) bleiben unverändert erhalten. Bestand die Datei nur aus den GitHub-Einträgen, wird sie gelöscht; eine nicht vorhandene Datei wird nicht angelegt. Für den Anwender ist keine Aktion nötig — die Migration läuft transparent beim Programmstart.

> **Hinweis:** Auch manuell gepflegte Einträge für `github.com` in dieser Datei werden entfernt, da sie von den früher automatisch angelegten nicht unterscheidbar sind. Werden sie für andere Werkzeuge erneut angelegt, entfernt der nächste Programmstart sie wieder — andere Werkzeuge sollten daher einen eigenen Anmeldemechanismus (z. B. den Git Credential Manager) verwenden.

## Beispiele

- Für GitHub-Repositories wird `GitHubPlugin` als SCM gewählt; der GitHub-Token wird unter `Softwareschmiede.GitHub.Token` gespeichert.
- Das GitHub-Plugin kann offene Code-Scanning-Alerts lesen und sie in der Projektdetailansicht als offene Anforderungen anzeigen. Beim Erstellen einer Aufgabe aus einem Alert legt die Anwendung automatisch ein GitHub-Issue an und speichert die Alert-Herkunft lokal.
- Das GitHub-Plugin kann Pull-Request-Status und GitHub-Actions-/Workflow-Runs fuer gespeicherte Aufgaben-Pull-Requests abfragen. Optional kann es Pull Requests nach erfolgreichen Actions automatisch abschliessen.
- Für KI-Läufe mit Claude wird `ClaudeCliPlugin` gewählt; der Anthropic API Key wird optional als `ANTHROPIC_API_KEY`-Umgebungsvariable übergeben.
- Für KI-Läufe mit Codex wird `CodexPlugin` gewählt; optional kann ein absoluter Pfad zur `codex`-Executable unter `Softwareschmiede.Codex.ExecutablePath` gespeichert werden. Zusätzliche Codex-Argumente werden unter `Softwareschmiede.Codex.CommandLineParameters` gespeichert und nur verwendet, wenn sie vom Anwender gesetzt wurden. Automatische Defaults werden für diesen Wert nicht übernommen.
- Für KI-Läufe mit Devin wird `DevinPlugin` gewählt; die Anmeldung erfolgt vorher in der Devin CLI mit `devin auth login`. Optional kann unter `Softwareschmiede.Devin.ExecutablePath` ein absoluter Pfad zur `devin`-Executable oder nur der über `PATH` auffindbare Kommandoname ohne Verzeichnisangabe (`devin`/`devin.exe`) gespeichert werden. Das Plugin bietet keine Token- oder API-Key-Konfiguration an.

### Aktivierung und Deaktivierung

Jedes Plugin kann in den Einstellungen (Tab „Plugins") einzeln aktiviert oder deaktiviert werden. Der Aktivierungsstatus wird persistiert und bleibt nach Anwendungsneust bestehen. Neue oder erstmals entdeckte Plugins sind standardmäßig aktiviert. Deaktivierte Plugins:

- Erscheinen nicht in der Plugin-Auswahl von Projekten und Aufgaben
- Werden nicht als Standard-Plugin vorgeschlagen
- Sind nicht in der KI-Plugin-Auswahl von neuen Aufgaben verfügbar

Wichtig: Es muss stets mindestens ein Plugin je Kategorie (SCM oder KI) aktiv bleiben. Das Deaktivieren des letzten aktiven Plugins einer Kategorie wird durch Validierung verhindert.

**Single-Plugin-Verhalten:** Wenn genau ein Plugin einer Kategorie aktiv ist, wird es automatisch ohne Auswahldialog verwendet. Der Plugin-Selector wird in diesem Fall ausgeblendet.

## Einschränkungen

- Plugins liegen als fest referenzierte Klassenbibliotheken vor; dynamisches Laden zur Laufzeit ist nicht implementiert.
- Pro Aufgabe kann immer nur ein KI-Plugin und ein SCM-Plugin gleichzeitig aktiv sein.
- Der globale Aktivierungsstatus ist nicht pro Projekt konfigurierbar; er gilt für die gesamte Anwendung.
