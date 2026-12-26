# Softwareschmiede Orchestrator

Kopflose Entwicklungsphase des Orchesters (Schritt 0c): ein .NET-Worker, der dauerhaft auf dem
Entwicklungsrechner läuft und seine Betriebsbereitschaft nachweisbar dokumentiert. Endziel ist die
Einbettung in die Softwareschmiede-UI; bis dahin läuft der Orchestrator als eigenständiger,
fensterloser Prozess ohne Produktivkontakt.

## Nachweisinfrastruktur

Der Orchestrator hat zwei Nachweiskanäle mit unterschiedlichen Haltbarkeiten:

| Kanal | Pfad | Charakter |
|---|---|---|
| Betriebstagebuch | `%LOCALAPPDATA%\Softwareschmiede.Orchestrator\diary\diary-yyyy-MM-dd.jsonl` | **Durable Langzeitbelegquelle**: append-only JSONL, Tagesrotation (UTC), Flush bis auf den Datenträger nach jedem Eintrag |
| health.json | `%LOCALAPPDATA%\Softwareschmiede.Orchestrator\status\health.json` | Flüchtiger Momentzustand, wird alle 10 s komplett neu geschrieben |

Tagebuch-Ereignisse: `start`, `stop` (graceful), `alive` (periodisch, Default 5 min),
`heartbeat-failure`, `listening`/`listen-failure`/`stopped` der Status-Schnittstelle.
**Wichtig:** Die 10-s-Heartbeats werden *nicht* ins Tagebuch geschrieben — das würde es
zumüllen. Fehlt nach einem Prozessende der `stop`-Eintrag, ist das selbst ein Befund
(harter Kill/Absturz).

Eintragsformat:

```json
{"timestampUtc":"...","level":"info","component":"host","event":"alive","data":{...}}
```

## Komponentenmodell und „zuletzt gesund"

Die Anwendung kennt benannte Komponenten mit je einem `lastHealthyUtc`-Zeitstempel in
`health.json` (`components: { host: {...}, diary: {...} }`). Aktuell nur `host` und `diary`;
das Modell (`ComponentHealthRegistry`) ist bewusst erweiterbar — später kommen u. a.
`pull`, `mcp`, `acp`, `orchestrator` dazu. Zustände: `starting | healthy | degraded`.

## Status-Abrufschnittstelle

Loopback-only auf `http://127.0.0.1:4731` (Port konfigurierbar über `Orchestrator:StatusPort`
in `appsettings.json`):

- `GET /status` — aktueller health.json-Inhalt (JSON)
- `GET /status/diary/today` — heutige Tagebuchzeilen (plain text, JSONL)

Die Schnittstelle ist **nicht lebenswichtig**: Bei belegtem Port wird ein `listen-failure`-Eintrag
ins Tagebuch geschrieben und der Orchestrator läuft ohne sie weiter.

Technische Entscheidung: roher `TcpListener` mit Minimal-HTTP statt Kestrel/HttpListener, weil
HttpListener auf Windows (HTTP.sys) eine urlacl-Reservierung mit Admin-Rechten bräuchte und ein
Kestrel-Bind-Fehler den ganzen Host fatal beendet — hier soll aber genau dieser Fehlerfall
unkritisch sein.

**Sicherheit:** loopback-only, ohne Authentifizierung — in dieser kopflosen Entwicklungsphase
bewusst so. Spätere Schichten (UI-Einbettung, externe Clients) müssen diese Schnittstelle härten.

**Instanzannahme:** Der Orchestrator ist als Einzelinstanz konzipiert. Parallel läuft eine zweite
Instanz, gewinnt die erste die exklusive Schreibsperre auf die Tagebuchdatei — die zweite kann dann
nichts belegen (Fehler nur im Konsolenlog und im Komponentenzustand `degraded` sichtbar).

## Autostart (Windows-Aufgabenplanung)

`publish-and-install.ps1` erledigt in einem Lauf (idempotent):

1. `dotnet publish` als self-contained single-file win-x64 nach `orchestrator/publish/`
   (wird nicht ins Repo committet — steht in `.gitignore`)
2. Registrierung der Aufgabe **SoftwareschmiedeOrchestrator** in der Aufgabenplanung:
   Start bei Anmeldung des Nutzers, Neustart-Versuche bei Abbruch (3×, 1 min Abstand).
   Der Task startet die veröffentlichte exe direkt (kein `dotnet run`).
3. Start der Aufgabe.

```powershell
pwsh ./orchestrator/publish-and-install.ps1            # installieren/aktualisieren + starten
pwsh ./orchestrator/publish-and-install.ps1 -Uninstall # Task entfernen + Prozess beenden
```

Manuell verwalten:

```cmd
schtasks /query /tn SoftwareschmiedeOrchestrator
schtasks /run /tn SoftwareschmiedeOrchestrator
taskkill /PID <pid> /F
```

Der Prozess braucht kein Konsolenfenster und blockiert nicht ohne interaktive Konsole
(er liest nie von stdin).

## Entwicklung: Neubau und manueller Start

```bash
dotnet build orchestrator/Softwareschmiede.Orchestrator/Softwareschmiede.Orchestrator.csproj
dotnet run --project orchestrator/Softwareschmiede.Orchestrator
```

Konfiguration (`appsettings.json`, Abschnitt `Orchestrator`):

| Schlüssel | Default | Bedeutung |
|---|---|---|
| `StatusPort` | 4731 | Port der Status-Schnittstelle (Loopback) |
| `AliveIntervalMinutes` | 5 | Abstand der `alive`-Tagebucheinträge |

## Probebetrieb

Seit Schritt 0c läuft die installierte Instanz dauerhaft (24-h-Probebetrieb). Der Nachweis
erfolgt über das Tagebuch: fortlaufende `alive`-Einträge, `start`-Einträge nach Reboot/Neustart,
kein unerklärter Aussetzer.
