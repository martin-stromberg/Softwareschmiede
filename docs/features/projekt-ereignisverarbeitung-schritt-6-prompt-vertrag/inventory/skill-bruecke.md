# Detailinventar: Skill-Brücke

## Isolierte Layouts

### Devin

`DevinOrchestrationLayoutFactory.CreateLayout` (`src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationLayoutFactory.cs:168-188`) bildet:

- Home: `<sessionroot>/home`
- AppData: `<sessionroot>/home/AppData/Roaming`
- Devin-Konfiguration: `<sessionroot>/home/AppData/Roaming/devin`

`DevinOrchestrationPlugin.CreateLaunchSpec` (`src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationPlugin.cs:52-88`) setzt `HOME`, `USERPROFILE`, `APPDATA`, `LOCALAPPDATA`, XDG-Home und Temp kontrolliert auf dieses Sessionroot. Ein Skill im realen `%APPDATA%\devin\skills` ist daher unsichtbar.

### Copilot

`CopilotOrchestrationLayoutFactory` erzeugt `<sessionroot>/copilot-home` (Zeilen 45-58). `CopilotOrchestrationPlugin.CreateLaunchSpec` setzt `COPILOT_HOME` auf genau dieses Verzeichnis (`src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationPlugin.cs:71-78`). Es werden keine Skill-Verzeichnisse erzeugt.

## Veröffentlichte Skill-Konventionen

Recherchestand der dokumentierten Konventionen:

- Devin CLI: `%APPDATA%\devin\skills\<skill-name>\SKILL.md` auf Windows; zusätzlich wird der `.agents/skills`-Standard unterstützt.
- Copilot CLI: `~/.copilot/skills/<skill-name>/SKILL.md` beziehungsweise `~/.agents/skills/<skill-name>/SKILL.md`.

Da `COPILOT_HOME` im Orchestrierungslayout bereits die Rolle des copilot-eigenen Benutzerkonfigurationsroots übernimmt, ist `<sessionroot>/copilot-home/skills/<skill-name>/SKILL.md` die plugin-naheliegende Brücke. Für Devin ist `<sessionroot>/home/AppData/Roaming/devin/skills/<skill-name>/SKILL.md` die direkte Windows-Entsprechung.

## Inventory-Scanner und fail-closed-Prüfung

`DevinUserToolingInventoryScanner.Scan` (`src/Softwareschmiede/Infrastructure/Orchestration/DevinUserToolingInventoryScanner.cs:86-131`) inventarisiert reale Benutzer-/Arbeitsverzeichnis-Konfigurationen. Die fail-closed-Entscheidung betrifft MCP-Servernamen im internen Namensraum (`IsCollision`, Zeilen 213-216). Regel-/Skill-Dateien werden lediglich aggregiert gezählt (`CountRuleAndSkillFiles`, Zeilen 231-262) und sind für sich kein Ablehnungsgrund.

Eine Brücke, die ausschließlich `SKILL.md`-Skillverzeichnisse in das isolierte Devin-/Copilot-Home kopiert und keine `mcp_config*.json` verändert, löst die Namenskollisionsprüfung nicht aus. Symlinks sind dagegen unter Windows unzuverlässig (Rechte-/Reparse-Point-Problematik); die kontrollierte Home-Isolation lehnt Reparse-Point-Bestandteile in kontrollierten Pfaden ausdrücklich ab (`IsolatedAcpProcessFactory.cs:104-159`).

## Nicht vorhanden

- keine Entität, keine Einstellung und kein Dienst für Skill-Authoring;
- keine Kopie/Referenz von Skill-Verzeichnissen in Orchestrierungslayouts;
- keine Worker-Brücke — und gemäß Nutzerentscheidung auch nicht gewünscht;
- keine dokumentierte verbindliche Ablagekonvention für den Projekt-Skill.
