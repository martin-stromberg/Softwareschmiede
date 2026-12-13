← [Zurück zur Übersicht](index.md)

# GitHub-App vollständig einrichten

Diese Anleitung führt Sie Schritt für Schritt durch die Einrichtung der GitHub-App-Überwachung. Sie richtet sich bewusst an Anwender ohne GitHub-App-Erfahrung.

## Wofür ist das?

Ohne GitHub App fragt die Softwareschmiede GitHub regelmäßig selbst ab. Mit GitHub App meldet GitHub neue Issues, Kommentare und Pull Requests sofort an den Status-Server. Die Softwareschmiede holt die vorbereiteten Aufträge dort ab und verarbeitet die drei klassischen Erstellungs-/Kommentarereignisse wie gewohnt.

Zusätzlich kann die App bereits für den erweiterten Ereignisumfang vorbereitet werden: Der Status-Server nimmt dann auch Zuweisungen, Reviewer-Anforderungen, Schließ-/Wiedereröffnungsereignisse, Dependabot-Alerts und fehlgeschlagene Workflow-Runs entgegen, normalisiert sie und stellt sie der Softwareschmiede transportbereit zur Verfügung. Diese erweiterten Daten sind die Grundlage der weiteren Orchestrierung; die klassische automatische Aufgabenverarbeitung bleibt unverändert.

## Voraussetzungen

- Der Status-Server ist eingerichtet und in der Softwareschmiede unter **Einstellungen → Automatisierung → Remote-Übersicht** gespeichert.
- Die dort eingetragene Server-Adresse muss **von GitHub aus erreichbar** sein. Eine Adresse wie `http://localhost:5055` funktioniert nur für lokale Servertests, nicht für echte GitHub-Zustellungen.
- Läuft der Server über einen Reverse-Proxy mit Unterpfad, muss dieser Unterpfad bereits in der Server-URL der Remote-Übersicht stehen. Der Wizard übernimmt ihn automatisch in die Webhook-Adresse.

## Die empfohlene Reihenfolge

Die endgültige Webhook-Adresse enthält eine Kennung, die der Status-Server erst beim Speichern vergibt. Deshalb ist die sinnvollste Reihenfolge:

1. GitHub App registrieren, aber den Webhook zunächst deaktiviert lassen.
2. Berechtigungen und Ereignisse einstellen.
3. Secret und Private Key erzeugen.
4. Wizard in der Softwareschmiede durchlaufen und die fertige Webhook-Adresse kopieren.
5. Webhook-Adresse und Secret bei GitHub nachtragen und den Webhook aktivieren.
6. App auf den gewünschten Repositories installieren.
7. In der Softwareschmiede den Beobachtungsweg auf **„GitHub-App“** stellen.

## Schritt 1: GitHub App registrieren

1. Melden Sie sich bei GitHub an.
2. Öffnen Sie oben rechts Ihr Profilbild und dann **Settings**. Für eine App einer Organisation öffnen Sie stattdessen die Einstellungen dieser Organisation.
3. Öffnen Sie links **Developer settings → GitHub Apps**.
4. Klicken Sie **New GitHub App**.
5. Vergeben Sie einen eindeutigen **GitHub App name**, z. B. `softwareschmiede-ihre-firma`.
6. Die **Homepage URL** ist für diese Anwendung nicht wichtig. Sie darf einfach auf Ihr Repository oder Ihre Firmen-/Projektseite zeigen.
7. Lassen Sie den Bereich **Webhook** zunächst **deaktiviert** (Haken bei **Active** entfernen). Falls Sie ihn nicht deaktivieren können oder die App schon existiert, tragen Sie vorläufig eine harmlose Platzhalter-Adresse ein und korrigieren Sie sie später. Wichtig ist nur: Die echte Adresse existiert erst nach dem Wizard in der Softwareschmiede.
8. Felder für Benutzeranmeldung/OAuth-Callbacks werden nicht benötigt und können leer bzw. in der Voreinstellung bleiben.

## Schritt 2: Berechtigungen und Ereignisse einstellen

Öffnen Sie in den Einstellungen der GitHub App **Permissions & events** und setzen Sie nur diese Repository-Berechtigungen:

| Bereich | Einstellung | Wofür die Softwareschmiede sie braucht |
|---------|-------------|----------------------------------------|
| **Issues** | **Read-only** | Lesen von Issues und Issue-Kommentaren; Voraussetzung für die Webhook-Ereignisse `issues` und `issue_comment` |
| **Pull requests** | **Read-only** | Lesen von Pull Requests, Reviews und Review-Kommentaren; Voraussetzung für die Webhook-Ereignisse `pull_request`, `pull_request_review` und `pull_request_review_comment` |
| **Dependabot alerts** | **Read-only** | Lesen von Dependabot-Sicherheitsmeldungen; Voraussetzung für das Webhook-Ereignis `dependabot_alert` |
| **Actions** | **Read-only** | Lesen von Workflow-Läufen; Voraussetzung für das Webhook-Ereignis `workflow_run` |
| **Metadata** | **Read-only** | Von GitHub automatisch vorgegebene Grundberechtigung; nötig für Repository-Grunddaten |

Es werden **keine Schreibrechte** und keine Organisations- oder Konto-Berechtigungen benötigt.

Setzen Sie anschließend unter **Subscribe to events** diese Haken:

- **Issues** (GitHub-Ereignis `issues`; ausgewertet werden `opened`, `assigned`, `closed` und `reopened`)
- **Issue comment** (GitHub-Ereignis `issue_comment`; ausgewertet wird `created`)
- **Pull request** (GitHub-Ereignis `pull_request`; ausgewertet werden `opened`, `assigned`, `closed` und `review_requested`)
- **Pull request review** (GitHub-Ereignis `pull_request_review`; ausgewertet wird `submitted` mit nicht leerem Review-Text)
- **Pull request review comment** (GitHub-Ereignis `pull_request_review_comment`; ausgewertet wird `created`)
- **Dependabot alert** (GitHub-Ereignis `dependabot_alert`; ausgewertet werden Erstellung, Wiedereröffnung und die Schließvarianten)
- **Workflow run** (GitHub-Ereignis `workflow_run`; ausgewertet wird `completed` mit den handlungsbedürftigen Abschlüssen `failure`, `timed_out`, `startup_failure` und `action_required`)

Der Bereich **Checks** ist in dieser Ausbaustufe bewusst nicht erforderlich; `check_run` und `check_suite` erzeugen keine normalisierten Ereignisse.

Zusätzlich verwendet der Server die Ereignisse `installation` und `installation_repositories`, damit er weiß, auf welchen Repositories die App installiert ist. Diese beiden Ereignisse sendet GitHub bei jeder GitHub App **automatisch**; sie können nicht manuell angehakt werden und müssen daher nicht gesucht werden.

Speichern Sie die Einstellungen.

## Schritt 3: Secret und Private Key vorbereiten

1. Wählen Sie ein langes, zufälliges **Webhook Secret**, zum Beispiel eine zufällige Zeichenfolge aus einem Passwort-Manager. Bewahren Sie es vorübergehend sicher auf; Sie müssen es gleich im Wizard und danach bei GitHub eintragen.
2. Öffnen Sie die Seite Ihrer GitHub App und erzeugen Sie im Bereich **Private keys** mit **Generate a private key** einen Schlüssel.
3. GitHub lädt dabei eine `.pem`-Datei herunter. Öffnen Sie sie mit einem Texteditor und kopieren Sie den **vollständigen Inhalt**, einschließlich der Zeilen `-----BEGIN ...` und `-----END ...`.
4. Notieren Sie außerdem die numerische **App ID** oben in den App-Einstellungen.

## Schritt 4: Wizard in der Softwareschmiede durchlaufen

1. Öffnen Sie **Einstellungen → Automatisierung → Remote-Übersicht**.
2. Klicken Sie **„GitHub-App einrichten…“**.
3. Der erste Schritt prüft die gespeicherte Server-Verbindung und zeigt, ob bereits eine Anbindung vorhanden ist.
4. Im zweiten Schritt tragen Sie Name, App-ID, vollständigen Private Key und Webhook Secret ein.
5. Klicken Sie **„Auf dem Server speichern“**.
6. Nach erfolgreicher Übertragung bleibt der Wizard bewusst offen und zeigt die fertige **Webhook-Adresse**. Kopieren Sie sie über **Kopieren** oder direkt aus dem Textfeld.

Private Key und Secret werden nach der Übertragung in der Softwareschmiede sofort verworfen und nicht lokal gespeichert. Der Server legt sie verschlüsselt ab. Wenn Sie eine bestehende Anbindung nur aktualisieren, bleibt ihre bereits vorhandene Webhook-Adresse gültig; eine bei GitHub bereits eingetragene Adresse muss dann nicht erneut geändert werden.

## Schritt 5: Webhook bei GitHub aktivieren

1. Kehren Sie zu den Einstellungen Ihrer GitHub App bei GitHub zurück.
2. Öffnen Sie den Bereich **Webhook**.
3. Tragen Sie die kopierte Adresse als **Webhook URL** ein.
4. Wählen Sie als **Content type** `application/json`.
5. Tragen Sie als **Webhook secret** exakt dasselbe Secret ein, das Sie im Wizard verwendet haben.
6. Aktivieren Sie **Active** und speichern Sie.

Ab diesem Moment kann GitHub Ereignisse an den Status-Server senden. Vorher fließen keine Webhook-Ereignisse — das ist normal und der Grund für diese Reihenfolge.

## Schritt 6: App auf Repositories installieren

1. Öffnen Sie in den App-Einstellungen links **Install App**.
2. Wählen Sie das gewünschte Benutzer- oder Organisationskonto.
3. Installieren Sie die App entweder für alle Repositories oder nur für die ausgewählten Repositories, die die Softwareschmiede überwachen soll.
4. Bestätigen Sie die Installation.

Die Installationsereignisse kommen danach automatisch beim Server an. Haben Sie die App schon installiert, bevor der Webhook aktiv war, ist das nicht verloren: Der Server gleicht Installationen zusätzlich periodisch über die GitHub-API ab. Eine Änderung der Repository-Auswahl löst ebenfalls ein Aktualisierungsereignis aus.

## Schritt 7: Beobachtungsweg umstellen

1. Öffnen Sie **Einstellungen → Automatisierung → Remote-Übersicht**.
2. Stellen Sie **„Beobachtungsweg für GitHub-Ereignisse“** auf **„GitHub-App (GitHub meldet neue Ereignisse sofort)“**.
3. Speichern Sie die Einstellungen.

Zur Sicherheit schaltet die Softwareschmiede den bisherigen regelmäßigen Abruf erst ab, wenn der Server die Einrichtung als vollständig bestätigt. Ist der Server nicht erreichbar oder die Einrichtung unvollständig, bleibt der bisherige Abruf automatisch aktiv, damit keine Ereignisse verloren gehen. Doppelt eintreffende Ereignisse werden nur einmal verarbeitet.

## Ereignis-Migration prüfen

In **Einstellungen → Automatisierung → Remote-Übersicht** zeigt der Abschnitt **Ereignis-Migration**, ob die gespeicherte GitHub-App bereits die erweiterte Zielkonfiguration zustellen kann. Die Softwareschmiede fragt dazu die nicht geheimen App-Metadaten über den Server ab und kombiniert sie mit den tatsächlich bereits eingegangenen Webhook-Arten.

- **Grün/ohne Handlungsweg:** Berechtigungen und Webhook-Abonnements sind nachweisbar vorhanden oder die Ereignisse wurden bereits erfolgreich zugestellt.
- **Rot/markiert:** Es fehlt eine benannte Repository-Berechtigung oder ein benanntes Webhook-Abonnement. Der angezeigte manuelle Weg führt zu den GitHub-App-Einstellungen: Berechtigung auf **Read** setzen, Ereignis abonnieren, speichern und bei bestehenden Installationen die neue Berechtigungsanfrage genehmigen.
- **Metadaten nicht abrufbar:** Die Diagnose bleibt sichtbar, kann aber keine verlässliche Aussage zur aktuellen Registrierung treffen. Prüfen Sie Server, Private Key und GitHub-Erreichbarkeit; bereits beobachtete Zustellungen bleiben als positive Belege erhalten.

Nach dem Speichern der App-Registrierung bei GitHub aktualisiert sich die Anzeige beim nächsten Öffnen bzw. Aktualisieren der Remote-Übersicht. Die Genehmigung neuer Berechtigungen in der Installation ist ein separater GitHub-Schritt und wird nicht durch den Wizard ausgelöst.

## Fehlersuche

- **Ausrufezeichen bei „GitHub-App-Einrichtung“:** Der Server meldet noch keine vollständige Einrichtung. Öffnen Sie den Wizard erneut und prüfen Sie die Meldung. Häufig fehlt Private Key oder Webhook Secret auf dem Server oder die Remote-Verbindung ist nicht gespeichert.
- **GitHub zeigt Zustellfehler:** Öffnen Sie bei GitHub **Settings → Developer settings → GitHub Apps**, wählen Sie **Edit** neben der App und dann links **Advanced**. Unter **Recent deliveries** sehen Sie die Zustellungen der letzten Tage, den HTTP-Antwortcode und können eine Zustellung erneut senden.
- **401 Unauthorized in Recent deliveries:** Das Secret bei GitHub stimmt nicht mit dem Secret überein, das im Wizard an den Server übertragen wurde. Tragen Sie beide erneut ein.
- **404 Not Found:** Die eingetragene Webhook-Adresse gehört nicht zu einer vorhandenen Anbindung. Kopieren Sie die Adresse nach dem Wizard erneut vollständig.
- **Keine Ereignisse nach der Installation:** Prüfen Sie, ob die App auf dem betroffenen Repository installiert ist, die benötigten Ereignis-Haken gesetzt sind und die Softwareschmiede den Beobachtungsweg „GitHub-App“ verwendet. Bedenken Sie außerdem, dass ein verpasster Installationsbestand erst durch den periodischen Abgleich nachgezogen werden kann.
- **Der Server ist nicht öffentlich erreichbar:** GitHub kann keine Webhooks zustellen. Die Server-URL in der Remote-Übersicht muss dieselbe öffentlich erreichbare Adresse enthalten, die auch in der Webhook-URL steht.

## Technischer Hintergrund

Der Server normalisiert die oben genannten unterstützten Ereigniskombinationen in das generische SCM-Ereignismodell. Die drei klassischen Kombinationen `issues.opened`, `issue_comment.created` und `pull_request.opened` werden von der Softwareschmiede weiterhin fachlich wie bisher verarbeitet. Erweiterte Zustands-, Security- und Workflow-Ereignisse werden versioniert transportiert: Der klassische Ereigniskern gibt sie sauber als nicht zuständig frei; im produktiven smarten Verarbeitungsmodus sind sie der zentrale Eingang der projektverankerten Orchestrierung.

Jede signaturvalidierte Zustellung wird zunächst als Rohpayload durable abgelegt. Payloads werden für die Ablage auf 256 KiB begrenzt; der SHA-256-Hash bezieht sich immer auf die vollständige ursprüngliche Zustellung und ein Trunkierungsflag kennzeichnet gekürzte Daten. Nach 30 Tagen entfernt der Server aus Datensparsamkeitsgründen nur den Payload-Inhalt; die technische Delivery-Zeile, Kennung, Metadaten und Hash bleiben zur Deduplizierung erhalten. Zusätzlich nutzt der Server `installation` und `installation_repositories` für die Repository-Zuordnung sowie lesende GitHub-API-Aufrufe zur regelmäßigen Korrektur verpasster Zustellungen der klassischen Erstellungsereignisse. Die Webhook-Adresse hat die Form:

```text
https://<server-host>[/<reverse-proxy-unterpfad>]/api/github-apps/<anbindungs-id>/webhook
```

Die `anbindungs-id` ist nicht die numerische GitHub-App-ID, sondern eine serverseitig vergebene GUID. Deshalb ist die vom Wizard nach dem Speichern angezeigte Adresse die verlässliche Quelle.

Weitere technische Einzelheiten beschreibt `server/README.md`.
