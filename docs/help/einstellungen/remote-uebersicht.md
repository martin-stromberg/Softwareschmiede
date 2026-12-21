← [Zurück zur Übersicht](index.md)

# Einstellungen — Remote-Übersicht

Der Abschnitt **„Remote-Übersicht"** in der Registerkarte **„Automatisierung"** bindet
diese App-Instanz an einen externen Status-Server an. Sobald der Schalter aktiv ist und
die Konfiguration vollständig ist, sendet die App regelmäßig einen Status-Snapshot
(laufende Aufgaben, wartende Anwenderaktionen, letzte SCM-Ereignisse) an den Server,
der daraus eine öffentlich abrufbare, rein lesende Status-Webseite rendert.
Dieselbe Server-URL, dasselbe Relay-Token und dieselbe Instanz-ID nutzt die App auch,
um serverseitig gepufferte SCM-Arbeitsaufträge abzuholen und in ihre lokale
SCM-Ereignisverarbeitung aufzunehmen. Ein eigener zusätzlicher Zugang ist dafür nicht
erforderlich; die Abholung folgt dem vorhandenen Schalter der SCM-Ereignisüberwachung.

## Felder

| Feld | Bedeutung |
|------|-----------|
| **Funktionsschalter** | Aktiviert/deaktiviert die Remote-Übersicht. Deaktiviert bleiben die Eingabefelder sichtbar, aber gesperrt — Instanz-ID und Verbindungsstatus bleiben einsehbar. |
| **Server-URL** | Adresse des Status-Servers, z. B. `http://localhost:5055` oder `https://status.example.org`. `http(s)` und `ws(s)` werden akzeptiert und intern auf den Hub-Pfad `/relay` normalisiert. |
| **Anzeigename** | Frei wählbarer Name, unter dem diese Instanz auf der Status-Seite erscheint (z. B. `Martin-PC`). |
| **Relay-Token** | Shared Secret, mit dem sich die Instanz am Server authentifiziert. Der Token wird in der Admin-UI des Status-Servers (`/admin/tokens`) erzeugt und dort **genau einmal** im Klartext angezeigt. Er wird beim Speichern im Credential Store abgelegt und **nie wieder angezeigt** — das Feld bleibt beim erneuten Öffnen leer; der Hinweis „Token hinterlegt" zeigt an, dass bereits eines gespeichert ist. Ein neuer Eintrag überschreibt den bisherigen Token. Zum vollständigen Entfernen geben Sie zunächst beliebige Zeichen ein und leeren das Feld anschließend wieder vollständig — ein leeres Feld beim Speichern entfernt das hinterlegte Token. („Nie wieder angezeigt" bezieht sich ausschließlich auf die Anzeige: Das Token liegt zur verlustfreien Weiterverwendung verschlüsselt im Credential Store.) Für die bestehende klassische App muss das Token auf dem Server die Consumer-Art **Klassische Überwachung** besitzen. |
| **Token für die smarte Orchestrierung** | Eigenes Shared Secret ausschließlich für den Abruf der smarten Orchestrierung (Zwei-Token-Modell). Es wird in der Admin-UI des Status-Servers (`/admin/tokens`) mit der Consumer-Art **Smarte Orchestrierung** erzeugt — oder ein vorhandener Token wird dort auf diese Art umgestellt — und wie das Relay-Token im Credential Store abgelegt und nie wieder angezeigt. Push und klassischer Abruf verwenden weiterhin das Relay-Token; weil beide Tokens dauerhaft getrennt registriert bleiben, sind beide Verarbeitungsmodi jederzeit verlustfrei wechselbar, ohne die Token-Registrierung auf dem Server umhängen zu müssen. |
| **Instanz-ID** | Eindeutige, unveränderliche Kennung dieser Installation. Sie wird beim ersten Speichern automatisch erzeugt und ist schreibgeschützt. |
| **Verbindungsstatus** | Ehrlicher Live-Status: `deaktiviert`, `Konfiguration unvollständig`, `Verbinde…`, `Verbunden` (inkl. Zeitpunkt des letzten Snapshot-Versands) oder `Fehler` mit Grund. Fehler werden rot dargestellt. |

## Einrichtung

1. Öffnen Sie **Einstellungen → Automatisierung** und klappen Sie **„Remote-Übersicht"** auf.
2. Tragen Sie **Server-URL** und optional einen **Anzeigenamen** ein.
3. Hinterlegen Sie das **Relay-Token**, das der Server-Betreiber für diese Instanz
   in der Admin-UI des Status-Servers (`/admin/tokens`) erzeugt hat — Details zur
   Token-Erzeugung und -Verwaltung auf der Webseite beschreibt die Hilfe zur
   [Status-Webseite](../status-webseite/index.md), der Betrieb des Servers
   `server/README.md`.
4. Aktivieren Sie den **Funktionsschalter** und klicken Sie **Speichern**.
5. Der Verbindungsstatus meldet wenige Sekunden später „Verbunden"; auf der
   Status-Seite erscheint die Instanz mit ihrem Anzeigenamen.
6. Sobald zusätzlich die SCM-Ereignisüberwachung aktiv ist, holt die Instanz
   Arbeitsaufträge von signaturvalidierten GitHub-App-Webhooks im 60-Sekunden-
   Rhythmus ab. Im klassischen Verarbeitungsmodus deklariert die App die
   klassische Consumer-Art; passende Aufträge erscheinen in der normalen
   SCM-Ereignisübersicht. Im smarten Verarbeitungsmodus verwendet die Instanz das
   dedizierte **Token für die smarte Orchestrierung** und verarbeitet den
   getrennten smarten Auftragsstrom projektverankert; beide Ströme sind disjunkt,
   und Aufträge anderer Instanzen oder Repositories werden wieder freigegeben.
   Für die smarte Orchestrierung ist daher ein zweiter Token in der Admin-UI des
   Status-Servers mit der Consumer-Art **Smarte Orchestrierung** zu erzeugen und im
   Feld **„Token für die smarte Orchestrierung“** zu hinterlegen — ohne dieses Token
   wird die Aktivierung des smarten Modus ehrlich verweigert, und ein im laufenden
   Betrieb fehlendes Token wird als konfigurierbarer Zustand mit Handlungsanleitung
   gemeldet; ein stiller Fallback auf das Relay-Token findet niemals statt.

## Beobachtungsweg für GitHub-Ereignisse

Die Auswahl **„Beobachtungsweg für GitHub-Ereignisse"** im selben Abschnitt legt fest, wie GitHub-Ereignisse diese App erreichen:

| Einstellung | Bedeutung |
|-------------|-----------|
| **„Bisheriger Abruf (diese App fragt GitHub regelmäßig ab)"** | Voreinstellung und bisheriges Verhalten: Die App beobachtet die registrierten Repositories selbst im Poll-Rhythmus. |
| **„GitHub-App (GitHub meldet neue Ereignisse sofort)"** | GitHub meldet Ereignisse über die eingerichtete GitHub-App an den Status-Server; die App holt sie dort ab. |

Die Umstellung ist bewusst abgesichert: Der regelmäßige Abruf für GitHub wird erst abgeschaltet, wenn der Status-Server die App-Einrichtung als vollständig bestätigt. Solange das nicht der Fall ist — oder der Server nicht erreichbar ist — bleibt der bisherige Abruf automatisch aktiv, und der Hinweistext unter der Auswahl warnt verständlich. Treffen Ereignisse in der Übergangszeit über beide Wege ein, werden sie automatisch nur einmal bearbeitet. BitBucket und andere Anbieter bleiben von der Auswahl unberührt; auch das Auslösen per Trigger-Keyword oder Erwähnung funktioniert in beiden Einstellungen gleich.

## GitHub-App einrichten

Wenn der Status-Server GitHub-Webhooks auswerten soll, kann die dazugehörige GitHub App direkt aus diesem Einstellungsabschnitt vorbereitet werden. Öffnen Sie dazu **„GitHub-App einrichten…“**. Der Wizard verwendet dieselbe Server-URL und dasselbe Relay-Token wie die Remote-Übersicht; beide müssen vorher eingegeben und gespeichert sein. Die vollständige Schritt-für-Schritt-Anleitung inklusive Registrierung bei GitHub, Berechtigungen und Fehlersuche steht unter [GitHub-App vollständig einrichten](github-app-einrichten.md).

Der Wizard führt in drei Schritten:

1. Er prüft die Remote-Status-Verbindung und meldet, ob auf dem Server bereits eine vollständige oder unvollständige GitHub-App-Anbindung existiert. Fehlt die Remote-Verbindung, erklärt er die nötige Vorbereitung, statt nur einen technischen Fehler anzuzeigen.
2. Er überträgt **Name**, **App-ID**, **Private Key (PEM)** und **Webhook Secret** an die Admin-API des Status-Servers. Bereits vorhandene Daten werden dabei ersetzt.
3. Nach erfolgreicher Übertragung zeigt er die fertige, kopierbare Webhook-Adresse mit der serverseitig vergebenen Anbindungs-ID. Diese Adresse muss bei GitHub in den App-Einstellungen als Webhook-URL eingetragen und der Webhook aktiviert werden; erst dann fließen Ereignisse. Bei einer bloßen Aktualisierung bleibt eine bereits eingetragene Adresse unverändert gültig.

Private Key und Webhook Secret werden nur flüchtig für diese eine Übertragung verwendet und beim Schließen oder nach erfolgreicher Übertragung verworfen; sie werden nicht in den Einstellungen oder im Credential Store dieser App gespeichert. Das Ausrufezeichen neben **„GitHub-App-Einrichtung“** erscheint, wenn der Server noch keine vollständig eingerichtete GitHub-App meldet. Kann der Serverstatus nicht abgefragt werden, wird stattdessen der Grund verständlich angezeigt.

## Lokale Prüfung

Zum Ausprobieren genügt ein lokal gestarteter Server:

```bash
cd server/Softwareschmiede.StatusServer
dotnet run   # lauscht auf http://localhost:5055
```

Als Server-URL `http://localhost:5055` eintragen. Beim ersten Aufruf der Seite landen
Sie im Setup (`/register`): Legen Sie dort das Administratorkonto an und erzeugen Sie
anschließend unter `/admin/tokens` ein Relay-Token für die App. Die Seite ist danach
unter `http://localhost:5055` abrufbar, die maschinelle Sicht unter
`http://localhost:5055/status.json`.

> **Hinweis:** Bei aktivem Schalter sendet die App Snapshots (Projekttitel,
> Issue-/PR-Verweise, SCM-Ereignisse) an den konfigurierten Server. Richten Sie den
> Endpunkt daher auf einen Server Ihres Vertrauens — die Status-Seite ist für jeden
> zugänglich, der sich am Server mit einem Benutzerkonto (Stufe `Administration`
> oder `Ueberwacher`) anmelden kann.
