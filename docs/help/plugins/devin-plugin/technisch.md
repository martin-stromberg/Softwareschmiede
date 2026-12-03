← [Zurück zur Übersicht](index.md)

# Devin-Plugin - Technische Hinweise

## Plugin-Vertrag

`DevinPlugin` ist ein `DevelopmentAutomation`-Plugin und nutzt die gemeinsame `CliAiPluginBase`-Infrastruktur. Der Standardaufruf lautet `devin`; falls `Softwareschmiede.Devin.ExecutablePath` gesetzt ist, verwendet das Plugin diesen absoluten Pfad.

Der Prozess wird im lokalen Aufgaben-Repository gestartet. `UseShellExecute` ist deaktiviert und `CreateNoWindow` bleibt `false`, damit die vorhandene Terminal- und ConPTY-Ausfuehrung die interaktive Sitzung anzeigen und Eingaben annehmen kann.

## Authentifizierung

Das Plugin setzt keine Devin-spezifischen Authentifizierungsargumente und keine Umgebungsvariablen wie Tokens oder API Keys. Die Devin CLI liest ihre eigenen Anmeldedaten, die vorher mit `devin auth login` eingerichtet wurden.

Wichtige Konsequenzen:

- Es gibt kein Feld `Token`, `ApiKey` oder vergleichbares Secret im Devin-Plugin.
- Health-Check und Prozessstart setzen voraus, dass `devin` lokal erreichbar ist.
- Authentifizierungsprobleme werden ueber die Devin CLI beziehungsweise deren Terminalausgabe sichtbar.

## Parameterweitergabe

Die Softwareschmiede uebergibt die vom Anwender gesetzten Parameter unveraendert an `ProcessStartInfo.Arguments` und haengt gespeicherte `CommandLineParameters` an. Dadurch koennen Devin-Optionen wie `--continue`, `--resume`, `--print`, `--prompt-file`, `--model` und `--permission-mode` verwendet werden, ohne dass das Plugin eine eigene Devin-spezifische Parserlogik besitzt.

Die offizielle Referenz befindet sich unter https://docs.devin.ai/cli/reference/commands.

## ACP-Session-Modus

Das Plugin deklariert `TerminalProviderCapabilities.SupportsAcp` (neben `SupportsPty`/`RequiresPty`) und implementiert `GetAcpSessionSpecAsync`: Die Spec startet `devin acp` im Aufgabenverzeichnis (`CreateNoWindow = true`, stdio-Umleitung durch den Host) und haengt die gespeicherten `CommandLineParameters` wie beim Konsolenpfad an. Die Executable-Aufloesung (inkl. `ExecutablePath`-Einstellung) nutzt denselben Resolver wie der Terminalpfad.

Der Session-Modus ist ein Enum-Einstellungsfeld `SessionMode` in der Einstellungsgruppe „Session" mit den Optionen `Konsole` (Default) und `ACP`, persistiert im Credential Store unter `Softwareschmiede.Devin.SessionMode`. Die Modus-Aufloesung, der Start/Handshake und die Fehlersichtbarkeit liegen in der Host-Anwendung (`AiExecutionService`, `AcpSessionService`) — siehe [Terminal-Integration, technischer Ablauf](../../terminal/ablauf-technisch.md). Im ACP-Modus wird die Session-Fortsetzung ueber `session/load` mit der frueheren Session-ID abgebildet, sofern der Agent die Capability deklariert; im Konsolen-Modus bleibt `SupportsSessionContinuation()` mit den bekannten `--continue`-/`--resume`-Parametern wirksam.
