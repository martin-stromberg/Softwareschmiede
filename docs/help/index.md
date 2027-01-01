# Dokumentation

Übersicht über alle dokumentierten Funktionsbereiche der Softwareschmiede.

## Kernfunktionen

- [Aufgaben & KI-Entwicklungsprozess](aufgaben/index.md) — Aufgaben sind die Arbeitseinheiten der Softwareschmiede. Der optimierte Aufgabenworkflow kombiniert Repository-Klone und CLI-Start in einem Schritt über einen einzelnen „Starten"-Button; die KI-Plugin-Auswahl erfolgt per Dialog mit optionaler Speicherung als Projekt-Standard. Die Aufgabendetailansicht mit Ribbon-Menü bietet umfassende Verwaltung mit Status-abhängigem Content-Switching (Edit-, CLI-, Diff-, Todos-Panels), eingebettetem Terminalfenster, Info-Toggle, Pull-Request-Erstellung und automatischem CLI-Neustart. Jede Aufgabe kann eine To-Do-Liste zur Aufgabengliederung verwenden; Aufgaben können nur beendet werden, wenn alle To-Dos erledigt sind. Die Navigationsmenü-Seitenleiste zeigt alle aktiven Aufgaben ohne Mengenlimit als kompakte Kacheln mit Auftragsart-Badge (nur Symbol, Klartext per Tooltip), SCM-, KI- und Statussymbolen sowie der Anzahl offener Todos an — priorisiert mit laufenden und klärungsbedürftigen Aufgaben vorn; die Liste lässt sich über Modus-Buttons nach Datum (flach), Repository, KI oder Auftragsart gruppieren — die Auswahl wird je Ansicht gespeichert, und die entstehenden Gruppen sind einzeln auf-/zuklappbar (Kopf zeigt Name und Anzahl; Zustand je Ansicht und Modus gespeichert). Ein Klick auf die Kachel öffnet die Aufgabe; das Todo-Label öffnet einen read-only Dialog mit den offenen Todos der Aufgabe. Der Status und die Todo-Anzahl werden automatisch aktualisiert, ohne dass der Benutzer die Ansicht neu laden muss. Dies ermöglicht schnellen Zugriff auf laufende Arbeiten mit durchgehend aktuellem Status. Aufgaben können bis zu einem wählbaren Zeitpunkt pausiert werden (Countdown in der Seitenleiste); erkannte Session-Limits eines KI-Plugins pausieren alle laufenden Aufgaben dieses Plugins automatisch, ohne laufende CLI-Prozesse zu unterbrechen.
- [Projekte](projekte/index.md) — Projekte sind die zentrale Organisationseinheit; jedes Projekt fasst ein oder mehrere Git-Repositories sowie zugehörige Aufgaben zusammen. Ein Suggestions-Panel auf der Projektübersicht zeigt unzugeordnete Repositories aus allen SCM-Plugins und ermöglicht schnelle Projekterstellung. Die Projektdetailansicht bietet umfassende Verwaltung mit Ribbon-Menü, Bearbeitung und Repository-Management; im smarten Verarbeitungsmodus steuert zusätzlich ein projektbezogener Opt-in-Schalter mit sicherem Default „deaktiviert", ob neue Ereignisse des Projekts orchestriert werden.

## Remote-Übersicht

- [Status-Webseite](status-webseite/index.md) — Die separat betriebene Status-Webseite zeigt den Gesamtzustand aller angebundenen Softwareschmiede-Instanzen im Browser, geschützt durch eine Anmeldung mit Benutzerkonten in den Stufen Administration und Überwacher; die Verwaltung von Benutzern, Relay-Tokens, Sitzungsdauer und der automatischen Server-Aktualisierung aus den GitHub-Releases (Kanal, Automatisierungsmodus, manuelle Aktionen) erfolgt direkt auf der Seite.

## Anwendung

Eigenschaften und Präsentation der Softwareschmiede Desktopanwendung.

- [Programmsymbol](anwendung/index.md) — Visuelles Markenidentitäts-Symbol (Hammer-/Spitzhacken) der Softwareschmiede, angezeigt im Windows-Explorer, in der Taskleiste und im Fenster-Titel.
- [Versionsanzeige](anwendung/versions-anzeige.md) — Zeigt die aktuell installierte Programmversion dauerhaft in der Fußzeile der Navigations-Seitenleiste an, sodass Benutzer die Version auf einen Blick erkennen.
- [Programmupdate](programmupdate/index.md) — Aktualisiert die Anwendung über das GUI mit konfigurierbarem Update-Modus, Sicherheitsprüfung und Fortschrittsanzeige. In den Einstellungen legt der Benutzer fest, ob Updates deaktiviert sind, nur geprüft oder beim Programmstart geprüft und automatisch installiert werden; ein wählbarer Update-Pfad trennt den Update-Kanal strikt zwischen ausschließlich stabilen Versionen („Produktivversionen") und ausschließlich Vorabversionen („Vorabversionen"). Vor dem Update wird überprüft, ob laufende CLI-Aufgaben das Update blockieren würden; der Benutzer wird ggf. gewarnt. Aufgaben mit bekanntem, noch laufendem Plugin-Session-Limit gelten dabei nicht als blockierend. Der Fortschrittsdialog zeigt den Status der Update-Vorbereitung (Download, Verifikation, Entpacken, Validierung) an und erlaubt dem Benutzer, den Prozess abzubrechen.

## Benutzeroberfläche

- [Dateiexplorer](dateiexplorer/index.md) — Durchsucht und inspiziert die lokale Dateistruktur des geklonten Repositories in zwei Modi: Standard (Arbeitsbaum mit Lazy-Loading — initial 2 Ebenen, beim Aufklappen nachladen) und Vergleich (nur geänderte Dateien mit farblich hervorgehobenem Diff). Integriert in die Aufgabendetailansicht.
- [Dateisystem-Integration](dateisystem-integration/index.md) — Öffnet das Arbeitsverzeichnis im Standard-Dateiexplorer des Betriebssystems oder eine gefundene Visual-Studio-Solution direkt aus dem Ribbon der Aufgabendetailansicht heraus; bei mehreren Solutions wählt der Benutzer per Dialog aus, ohne Solution kann optional Visual Studio Code geöffnet werden.
- [Terminal-Integration](terminal/index.md) — KI-CLI-Tools (Claude, Codex, GitHub Copilot, Devin) werden als gemeinsame Terminal-Sessions gestartet — direkt aus der Plugin-Startbeschreibung über Windows Pseudo Console (ConPTY) oder einen sichtbar diagnostizierten Pipe-Fallback („eingeschränkter Modus") — und in der WPF-Aufgabendetailansicht gerendert. Der VT100/ANSI-Output wird mit voller Farbunterstützung, Alternate Screen und Scroll-Regionen in einem benutzerdefinierten Control angezeigt; Tastatureingaben werden nativ an den Prozess weitergeleitet. Die Eingabeverarbeitung unterstützt Alt Gr-Sonderzeichen (z. B. auf deutschem Tastaturlayout) und wortweise Cursor-Navigation mit Ctrl+Pfeiltasten. Zur Diagnose von Darstellungsfehlern wird die Ausgabe jeder Session automatisch als Rohbyte-Mitschnitt aufgezeichnet, der als `.clireplay` exportierbar und im Konsolentestfenster zeitgesteuert sowie im Einzelschrittmodus (vorwärts/rückwärts) wieder abspielbar ist. ACP-fähige Plugins (derzeit Devin) können alternativ im ACP-Session-Modus gehostet werden — die Aufgabenansicht zeigt dann einen strukturierten Sitzungsverlauf mit per Klick beantwortbaren Berechtigungsanfragen statt des Terminals, inklusive exportierbarem `.acptranscript`-Mitschnitt.
- [Diff-Anzeige](diff/index.md) — Zeigt die Unterschiede zwischen zwei Versionen einer Datei, integriert in die Aufgabendetailansicht.

## Systemverwaltung & Konfiguration

- [Einstellungen](einstellungen/index.md) — Bündelt alle systemweiten Konfigurationen: Plugin-Einstellungen, Arbeitsverzeichnis, Benachrichtigungen und Erscheinungsbild. Das Register „Automatisierung" steuert in drei Panels die zyklischen Automatisierungsfunktionen: SCM-Ereignisüberwachung („Aufgaben ausführen"), Abschlussüberwachung („Aufgaben beenden") und Backmerge-Prüfung („Prozessabläufe"). Der Abschnitt „Datenbank" legt den Speicherort des Datenbestands fest (automatisch getrennt je Versionsart oder eigener Speicherort, beim Wechsel optional mit Übernahme des bisherigen Bestands nach Neustart).
- [Entwicklungsumgebungen](entwicklungsumgebungen/index.md) — IDE-Plugin-System mit automatischer Erkennung und Auswahl der passenden Entwicklungsumgebung (Visual Studio für `.sln`/`.slnx`-Dateien, Visual Studio Code als Fallback). Split-Button-Muster im Ribbon: Haupt-Button öffnet direkt die erste IDE/den ersten Einstiegspunkt, Dropdown-Button (nur bei mehreren Einstiegspunkten sichtbar) zeigt einen Dialog zur gezielten Auswahl zwischen verfügbaren Solutions oder Workspaces. Benutzer können IDEs aktivieren/deaktivieren und ihre Prioritätsreihenfolge konfigurieren.
- [Plugin-System](plugins/index.md) — SCM- und KI-Plugins werden als separate .NET-Klassenbibliotheken bereitgestellt und per `PluginManager` zur Laufzeit entdeckt. Jedes Plugin kann selektiv aktiviert/deaktiviert werden; deaktivierte Plugins verschwinden aus Auswahllisten. Bei genau einem aktiven Plugin einer Kategorie wird dieses automatisch ohne Auswahl verwendet. Das GitHub-SCM-Plugin kann außerdem lokal verknüpfte Issue- und Pull-Request-Texte überwachen.
- [Stabilität & Fehlerbehandlung](stabilitaet/index.md) — Fängt Fehler an allen relevanten Stellen zentral ab und protokolliert sie, statt unkontrolliert abzustürzen: globale Exception-Handler, abgesicherte Fire-and-Forget-Aufrufe, geschützte Prozess-Event-Handler und zuverlässige Freigabe nativer ConPTY-Handles.

### KI-Plugins (Entwicklungsautomatisierung)

- [Claude CLI](plugins/index.md) — Claude CLI aus Aufgaben heraus starten
- [GitHub Copilot](plugins/index.md) — GitHub Copilot CLI aus Aufgaben heraus starten
- [Codex CLI](plugins/index.md) — Codex CLI aus Aufgaben heraus starten

### SCM-Plugins (Quellcodeverwaltung)

- [GitHub-Plugin](plugins/index.md) — GitHub.com Integration über GitHub CLI
- [BitBucket-Plugin](plugins/bitbucket-plugin/index.md) — BitBucket Cloud und Self-Hosted (Server/Data Center) mit optionaler Jira-Integration
- [Local Directory Plugin](plugins/index.md) — Lokale Git-Repositories ohne Remote

## Entwicklung & Test-Infrastruktur

Interne Infrastruktur für Tests und Produktentwicklung. Diese Dokumentation ist für Entwickler bestimmt, nicht für Anwender.

- [E2E-Test-Infrastruktur](e2e-test-infrastruktur/index.md) — View-Pattern für wartbare UI-Automatisierung. Strukturierte Klassenhierarchie mit `BaseWindowView` abstrahiert wiederholte FlaUI-Interaktionsmuster und ermöglicht automatische Erkennung der aktuellen Anwendungsansicht anhand charakteristischer UI-Marker.
- [Projektseite (GitHub Pages)](projektseite/index.md) — Öffentliche, statische Landing-Page der Softwareschmiede unter `https://martin-stromberg.github.io/Softwareschmiede/`, ausgeliefert aus dem Quellordner `site/` über den Deploy-Workflow `pages.yml` vom `main`-Stand.
