← [Zurück zur Übersicht](index.md)

# Devin-Plugin - Technische Hinweise

## Plugin-Vertrag

`DevinPlugin` ist ein `DevelopmentAutomation`-Plugin und nutzt die gemeinsame `CliAiPluginBase`-Infrastruktur. Der Standardaufruf lautet `devin`; falls `Softwareschmiede.Devin.ExecutablePath` gesetzt ist, verwendet das interaktive Plugin diesen Startwert ohne eigene PATH- oder Native-Pruefung als Executable-Angabe (typischerweise einen absoluten Pfad, aber auch ein ueber `PATH` auffindbarer Kommandoname ohne Verzeichnisangabe ist moeglich, weil ihn der Prozessstart selbst ueber `PATH` findet). Die strikte native Aufloesung mit MZ-Nachweis, Shim-Ablehnung und Eindeutigkeit gilt nur fuer die smarte Orchestrierung.

Der Prozess wird im lokalen Aufgaben-Repository gestartet. `UseShellExecute` ist deaktiviert und `CreateNoWindow` bleibt `false`, damit die vorhandene Terminal- und ConPTY-Ausfuehrung die interaktive Sitzung anzeigen und Eingaben annehmen kann.

## Authentifizierung

Das Plugin setzt keine Devin-spezifischen Authentifizierungsargumente und keine Umgebungsvariablen wie Tokens oder API Keys. Die Devin CLI liest ihre eigenen Anmeldedaten, die vorher mit `devin auth login` eingerichtet wurden.

Wichtige Konsequenzen:

- Es gibt kein Feld `Token`, `ApiKey` oder vergleichbares Secret im Devin-Plugin.
- Health-Check und Prozessstart setzen voraus, dass `devin` lokal erreichbar ist.
- Authentifizierungsprobleme werden ueber die Devin CLI beziehungsweise deren Terminalausgabe sichtbar.

## Parameterweitergabe

Im Konsolen-Modus uebergibt die Softwareschmiede die vom Anwender gesetzten Parameter unveraendert an `ProcessStartInfo.Arguments` und haengt gespeicherte `CommandLineParameters` an. Dadurch koennen Devin-Optionen wie `--continue`, `--resume`, `--print`, `--prompt-file`, `--model` und `--permission-mode` verwendet werden, ohne dass das Plugin eine eigene Devin-spezifische Parserlogik besitzt.

Im ACP-Modus gilt eine bewusst strengere Startvertrags-Pruefung: Nur Optionen, die `devin acp` selbst kennt (`--model`, `--agent-type`, `--refusal-fallback`, `--process-model`, `--cloud`), werden als Startflags uebernommen. Konsolen-spezifische oder unbekannte Parameter werden verworfen und im Log benannt, damit der `acp`-Prozess nicht mit einem clap-Parsefehler endet. `--permission-mode` ist die fachliche Ausnahme: Der Modus wird nicht als Startflag weitergereicht, sondern als `RequestedSessionModeId` in der `AcpSessionSpec` vermerkt und nach dem Handshake per `session/set_mode` aktiviert; die Werte `dangerous` und `yolo` werden dabei auf den ACP-Modus `bypass` abgebildet.

Die offizielle Referenz befindet sich unter https://docs.devin.ai/cli/reference/commands.

## ACP-Session-Modus

Das Plugin deklariert `TerminalProviderCapabilities.SupportsAcp` (neben `SupportsPty`/`RequiresPty`) und implementiert `GetAcpSessionSpecAsync`: Die Spec startet `devin acp` im Aufgabenverzeichnis (`CreateNoWindow = true`, stdio-Umleitung durch den Host). Von den gespeicherten `CommandLineParameters` werden nur ACP-kompatible Optionen als Prozessargumente uebernommen; ein konfigurierter Berechtigungsmodus wird als `RequestedSessionModeId` abgebildet. Die Executable-Aufloesung (inkl. `ExecutablePath`-Einstellung) nutzt denselben Resolver wie der Terminalpfad.

Der Session-Modus ist ein Enum-Einstellungsfeld `SessionMode` in der Einstellungsgruppe „Session" mit den Optionen `Konsole` (Default) und `ACP`, persistiert im Credential Store unter `Softwareschmiede.Devin.SessionMode`. Die Modus-Aufloesung, der Start/Handshake und die Fehlersichtbarkeit liegen in der Host-Anwendung (`AiExecutionService`, `AcpSessionService`) — siehe [Terminal-Integration, technischer Ablauf](../../terminal/ablauf-technisch.md). Im ACP-Modus wird die Session-Fortsetzung ueber `session/load` mit der frueheren Session-ID abgebildet, sofern der Agent die Capability deklariert; im Konsolen-Modus bleibt `SupportsSessionContinuation()` mit den bekannten `--continue`-/`--resume`-Parametern wirksam.
## Beziehung zur smarten Orchestrierung (devin-acp)

Neben der hier beschriebenen interaktiven Aufgabenbearbeitung kann die lokale Devin CLI auch als **Orchestrierungs-Plugin der smarten Orchestrierung** dienen (Katalogeintrag „Devin ACP", Plugin-ID `devin-acp`, Auswahl unter Einstellungen → Automatisierung → Verarbeitungsmodus). Beide Pfade sind streng getrennt:

- Das interaktive Plugin startet Devin im Aufgaben-Arbeitsverzeichnis mit der normalen Benutzerumgebung, den anwendergesetzten `CommandLineParameters` und interaktiven Berechtigungsfreigaben.
- Die Orchestrierungs-Session ist eine nicht-interaktive, streng isolierte Sonderform: eigenes kontrolliertes Profil (HOME/APPDATA/XDG mit privaten ACLs, repo-fernes Arbeitsverzeichnis), fixierter Start als `devin acp --process-model in-process` **ohne `--cloud`** und ohne Benutzer-Freitextparameter, ausschließlich Berechtigungsmodus `smart` mit least-privilege-Deny/Allow-Regeln — `bypass` (und die `dangerous`/`yolo`-Abbildungen) sowie jede interaktive Freigabe sind dort ausdrücklich ausgeschlossen. Permission Requests beantwortet der Host deshalb selbst je Anfrage: bevorzugt über eine angebotene `allow_once`-/`allowOnce`-Option, sonst über eine andere maschinell erkennbare `allow*`-Option; ohne solche Option mit `cancelled`. Jede Entscheidung wird geheimnisfrei gezählt und als hostgenerierter Verlaufseintrag nachvollziehbar gemacht.
- Authentifizierung der Orchestrierung: Die Anmeldung bleibt die der Devin CLI (`devin auth login`); die Anwendung liest `windsurf_api_key` nur lesend aus der Benutzer-`credentials.toml` und übergibt ihn ausschließlich im Speicher beim ACP-Handshake — keine Tokens in Argumenten, Umgebung oder Profildateien.
- Die Zertifizierung ist kompatibilitätsbasiert (Aktivierungsprobe mit deterministischen Prüfpunkten und genau einem kontrollierten Probe-Modellturn), **nicht** versionsfest — Details und Sicherheitsgrenzen stehen in der [Orchestrierungsdokumentation](../copilot-acp-orchestrierung.md).

Für die interaktive Nutzung gelten weiterhin ausschließlich die oben beschriebenen Plugin-Einstellungen; die Orchestrierung verwendet weder `SessionMode` noch `CommandLineParameters` des interaktiven Pfads.
