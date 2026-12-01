← [Zurück zur Übersicht](index.md)

# GitHub-Ereignisüberwachung — Einrichtung

## Voraussetzungen

- Das GitHub-SCM-Plugin ist aktiviert. Die GitHub CLI (`gh`) wird für die Überwachung und alle lesenden Zugriffe **nicht** benötigt — sie läuft über direkte HTTP-Aufrufe. `gh` muss nur vorhanden sein, wenn die seltenen Komfortaktionen Issue-Anlage, PR-Anlage oder PR-Abschluss (Merge/Review) aus der Anwendung heraus genutzt werden, Backmerge-Pull-Requests automatisch gemergt oder als Entwurf markierte Backmerge-PRs aktiviert werden sollen oder Agenten in ihrer Sitzung selbst `gh` aufrufen sollen.
- Ein gültiger **Personal Access Token** ist unter **Einstellungen → Plugins → GitHub → Authentifizierung** gespeichert.
- Der Token muss auf die betroffenen Repositorys zugreifen können. Für Ereignisantworten benötigt er außerdem Schreibrechte für Issues und Pull Requests.
- Aufgaben müssen mit einem GitHub-Repository und der passenden Issue- oder Pull-Request-Referenz verknüpft sein.
- Für die CLI-Verarbeitung ist aktuell Codex CLI, Claude CLI oder Devin CLI mit einem unterstützten Schreibmodus und einem tatsächlich erreichbaren privaten Antwortkanal erforderlich. Die Anwendung prüft die Berechtigung, statt sie selbst zu erweitern. Bei Devin CLI wird `Softwareschmiede.Devin.CommandLineParameters` auf einen unterstützten Startvertrag gesetzt, z. B. `--permission-mode accept-edits --respect-workspace-trust false`.

## Einrichtung

1. Öffne **Einstellungen** und wähle **Plugins**.
2. Wähle **GitHub** und trage unter **Authentifizierung** den **Personal Access Token** ein.
3. Klicke **Speichern**.
4. Prüfe in einer Aufgabe, dass Repository und Issue- oder Pull-Request-Referenz korrekt verknüpft sind.
5. Schreibe als Repository-Owner einen Text mit dem Trigger-Keyword (Standard `$Softwareschmiede`) in die Beschreibung oder Diskussion und prüfe **SCM-Ereignisse**.

## Separates Konto (Bot-Konto)

Alternativ kann die Überwachung unter **Einstellungen → Automatisierung → Aufgaben ausführen → Überwachungsmodus** auf **„Separates Konto“** umgeschaltet werden. Dann enumeriert die Ereignisüberwachung nicht mehr repository-weit, sondern liest ausschließlich die GitHub-Notifications-Inbox eines eigenen Bot-Kontos; aus `reason = mention`-Einträgen entstehen Ereignisse, aus `reason = assign`-Einträgen (Zuweisung des Issues oder Pull Requests an das Bot-Konto) ebenfalls — die Referenzbeschreibung wird dann ohne Erwähnung oder Keyword zum Auftragsinhalt. Lediglich die unabhängigen Prüfzyklen der Backmerge-Automatik und der Issue-Aufbereitung enumerieren weiter — stets unter dem Benutzerkonto, nicht über das separate Konto.

1. Lege ein separates GitHub-Konto an und lade es als **Collaborator mit Schreibrecht** in die zu überwachenden Repositories ein.
2. Erstelle für dieses Konto einen Personal Access Token mit den Scopes `notifications` und `repo` und trage ihn unter **Einstellungen → Plugins → GitHub → Authentifizierung** im Feld **„Personal Access Token des separaten Kontos“** ein.
3. Wähle unter **Automatisierung → Aufgaben ausführen** den **Überwachungsmodus „Separates Konto“** und speichere. Ohne eingetragenes Token des separaten Kontos bricht das Speichern mit einer Fehlermeldung ab.
4. Eine Aufgabe wird ausgelöst, wenn der Repository-Owner das separate Konto frei stehend als `@bot-name` in einer Beschreibung oder einem Kommentar erwähnt — oder wenn er dem Bot-Konto ein Issue oder einen Pull Request zuweist; dann trägt die Referenzbeschreibung den Auftrag (leere Beschreibungen erzeugen keine Aufgabe). Als Zuweisende gelten neben dem Owner auch das separate Konto selbst und das vertrauenswürdige `github-actions`-Konto; Zuweisungen anderer Konten werden mit Begründung in den Integrationshinweisen verworfen.

### Automatisierte Review-Issues aus dem Repository

Das Repository kann zeitgesteuerte Abläufe enthalten, die regelmäßig Prüfauftrags-Issues mit frei stehender Erwähnung des separaten Kontos anlegen (wiederkehrende Architektur-/Sicherheits-, NuGet- und Compliance-Reviews). Damit diese Issues Ereignisse auslösen, gelten betriebsseitig zusätzliche Voraussetzungen:

- Das separate Konto muss — wie oben beschrieben — Collaborator mit Schreibrecht auf dem Repository sein; sonst stellt GitHub die Erwähnungs-Benachrichtigung gar nicht zu.
- Im Repository muss ein Secret mit einem Zugriffstoken des Repository-Owners hinterlegt sein — ohne dieses Secret bricht der geplante Lauf bereits in seinem Guard-Schritt mit einer Fehlermeldung ab. Das Token sorgt dafür, dass die erzeugten Issues unter der Owner-Identität erscheinen; die Ereignisüberwachung selbst würde auch ein Issue des GitHub-Actions-Kontos (`github-actions[bot]`) annehmen — das Konto gilt als vertrauenswürdige Automatisierungs-Identität.

Einrichtung, Gültigkeitsdauer und Erneuerung dieses Secrets sowie das Troubleshooting der Review-Workflows sind in `docs/CI_CD.md` (Abschnitt „Geplante Review-Workflows") beschrieben.

## Hinweise

- Die Ereignisüberwachung beginnt automatisch im Hintergrund; das Abfrageintervall beträgt standardmäßig 60 Sekunden.
- Unter **Einstellungen → Automatisierung → Aufgaben ausführen** lässt sich die Überwachung abschalten („Aufgaben automatisch starten") und das Trigger-Keyword anpassen. Beide Änderungen wirken ohne Neustart. Ein deaktivierter Schalter stoppt alle GitHub-Abfragen der Ereignisüberwachung und die automatische Zustellung; bereits eingegangene Ereignisse bleiben bestehen.
- Die übrigen Automatisierungsfunktionen werden in denselben Register-Panels gesteuert: die Abschlussüberwachung (Schalter „Aufgaben automatisch beenden", **Prüfmodus** „Nur ereignisgesteuerte Aufgaben"/„Alle Aufgaben" und **Wartezeit für Beendigung**) unter **Einstellungen → Automatisierung → Aufgaben beenden** sowie die Backmerge-Prüfung (Modus **„Backmerge-Pull-Requests"** plus die Optionen **„Draft-Pull-Requests vor dem Merge automatisch aktivieren"** und **„Bei blockiertem Merge Admin-Merge erlauben"**) unter **Einstellungen → Automatisierung → Prozessabläufe**. Die Backmerge-Prüfung läuft unabhängig von der Ereignisüberwachung und immer unter dem Benutzerkonto. Ebenfalls in einem eigenen, modusunabhängigen Zyklus unter dem Benutzerkonto läuft die Issue-Aufbereitung (Panel **Issue-Aufbereitung** im selben Register: Schalter **„Neu angelegte Issues automatisch analysieren und verbessern"**, Auswahl **„KI-Plugin für die Aufbereitung"**, die Repository-Freischaltung unter **„Überwachte Repositories"** sowie die Option **„Analyseergebnisse als Issue-Kommentar dokumentieren"**).
- Weitere Optionen für Ereignisabfrage und Verarbeitungsfristen sind derzeit nicht in der Benutzeroberfläche konfigurierbar.
- Standard-SCM-Plugins wie Bitbucket und Local Directory werden nicht automatisch ereignisfähig, nur weil sie in der Anwendung verfügbar sind. Derzeit implementiert ausschließlich GitHub diese Fähigkeit.
- Bei Codex, Claude und Devin CLI genügt die Auswahl des Plugins nicht: Versionen außerhalb der unterstützten Bereiche (Codex `v0.114.x`, Claude Code `v2.1.x`, Devin CLI `v3000.x`), unbekannte Promptformate, nicht unterstützte Berechtigungen oder ein fehlender tatsächlicher Kanalzugriff lassen das Ereignis wartend. Eine erkannte, aber außerhalb des Bereichs liegende Version kann in der Ereignisübersicht ausdrücklich bestätigt werden. GitHub Copilot CLI unterstützt den Ereignis-Antwortkanal derzeit nicht. Der KI-Simulator dient nur der lokalen Entwicklung und wird für diesen Zweck im SCM-Modus gestartet.

## Technische Konfiguration (Betreiber)

Für Betreiber bindet die Konfigurationssektion `ScmEvents` technische Laufzeitoptionen (appsettings-Umgebung, kein UI-Schalter). Ohne gesetzte Werte gelten die Standardwerte.

| Parameter | Typ | Standardwert | Beschreibung |
|-----------|-----|--------------|--------------|
| `ScmEvents:PollInterval` | `TimeSpan` | `00:01:00` | Poll-Rhythmus der SCM-Hintergrunddienste (`ScmEventOptions`). |
| `ScmEvents:AcceptanceTimeout` | `TimeSpan` | `00:02:00` | Frist für die korrelierte Annahme (`ScmEventOptions`). Überschreiten allein deklariert das Ereignis nicht unklar — bei lebender, korrelierter CLI-Sitzung bleibt die Verarbeitung offen; die Frist fließt als Anmerkung in den Grundtext ein, sobald ein Sitzungsproblem (fehlende, beendete oder fremd zugeordnete Sitzung) zur Deklaration „Verarbeitung ungeklärt" führt. |
| `ScmEvents:CompletionTimeout` | `TimeSpan` | `00:30:00` | Frist für den korrelierten Abschluss (`ScmEventOptions`). Gleiche Semantik wie `AcceptanceTimeout`: Wirksam nur in Verbindung mit einem Sitzungsproblem, nicht als alleinige Unklar-Bedingung bei laufender korrelierter Verarbeitung. |
| `ScmEvents:MaxResponseCorrectionRounds` | `int` | `3` | Maximale Zahl über `error.json` zurückgemeldeter, jeweils unterschiedlicher ungültiger CLI-Antwortablagen (`accepted.json`, `actions/{id}.json`, `complete.json`) je Zustellversuch (`ScmEventOptions`); die nächste abweichende ungültige Ablage führt zu „Verarbeitung ungeklärt". Werte kleiner als 1 gelten als 1. |
| `ScmEvents:RepositoryResolutionCacheTtl` | `TimeSpan` | `00:15:00` | Lebensdauer eines erfolgreich aufgelösten Repository-Ergebnisses im plugin-internen Auflösungscache (`ScmResolutionCacheOptions`). Werte außerhalb 1 Minute bis 24 Stunden werden auf die Grenzen geklemmt; ungültige oder nicht-positive Werte fallen auf den Standard zurück. Längere Laufzeiten sparen API-Aufrufe, verzögern aber die Erkennung von Berechtigungsentzug und Repository-Umbenennungen entsprechend. |
