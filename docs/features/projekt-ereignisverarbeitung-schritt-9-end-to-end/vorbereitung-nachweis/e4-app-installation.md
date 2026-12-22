# E4 — GitHub-App-Installationserweiterung: API-Versuch und Ergebnis

**Datum:** 2026-12-22 · **Ergebnis: API-Weg mit den vorhandenen Credentials NICHT möglich → Nutzerhandlung erforderlich (Eskalation)**

## Versuchte API-Wege (selbst ausgeführt)

| Versuch | Befehl | Ergebnis |
|---|---|---|
| Installationen des Nutzers auflisten | `gh api user/installations` | **HTTP 403** — „You must authenticate with an access token authorized to a GitHub App in order to list installations". Der `gh`-Token ist ein **OAuth-App-Token** (Scopes repo, workflow, read:org, gist); die Installations-Endpunkte unter `/user/installations` akzeptieren nur GitHub-App-User-to-Server-Tokens, keine OAuth-App-Tokens. Damit ist auch `PUT /user/installations/{id}/repositories/{repo_id}` (Repo zu Installation hinzufügen) nicht erreichbar — selber Token-Typ nötig. |
| Repo-Installation direkt lesen | `gh api repos/martin-stromberg/Sample-Calculator/installation` | **HTTP 401** — „A JSON web token could not be decoded": Endpunkt erfordert App-JWT (App-private-key-Authentifizierung). Der private Schlüssel der GitHub App liegt ausschließlich auf dem Status-Server. |

**Weitere Erkundung:** Der Account `softwarewerkstatt` ist ein regulärer Benutzer-Account (COLLABORATOR, `performed_via_github_app: null` bei seinen Kommentaren in Softwareschmiede#584) — nicht die GitHub App selbst. Die App-Identität (Slug/App-ID) ist in den Projektartefakten nicht namentlich dokumentiert; sie ist dem Nutzer bekannt bzw. in der Server-Administration ersichtlich.

**Fazit:** Die Installation einer GitHub App bzw. die Erweiterung des Repo-Zugriffs ist bei GitHub bewusst eine interaktive Zustimmungshandlung des Kontoinhabers; es gibt keinen API-Weg mit den vorhandenen Mitteln. E4-Eskalationspfad tritt ein.

## Erforderliche Nutzerhandlung (exakt)

1. In GitHub öffnen: **https://github.com/settings/installations** (oder Einstellungen → Applications → GitHub Apps).
2. Die GitHub App auswählen, die für den Status-Server (`mstromberg.ddns.net`) eingerichtet ist — diejenige, deren Webhook-URL auf den Server zeigt bzw. die in der Softwareschmiede-Server-Administration als Anbindung geführt wird.
3. **Configure** → Abschnitt **Repository access**:
   - Falls „Only select repositories": `Sample-Calculator` hinzufügen und speichern.
   - Falls „All repositories": nichts zu tun — das Repo ist automatisch abgedeckt.
4. Fertig. **Keine serverseitige Nachkonfiguration nötig:** Der Server synchronisiert Installationen periodisch selbst (`GitHubAppInstallationSyncBackgroundService` — erster Lauf 30 s nach Serverstart, dann alle 6 h; außerdem feuert GitHub bei der Installationsänderung ein `installation_repositories`-Event, das der Server entgegennimmt und best-effort verarbeitet). Nach der Änderung liefert die App Webhooks des Sample-Calculator an die Webhook-URL.

## Verifikation der Anbindung (nach der Nutzerhandlung, durch den Agenten)

1. Sondierungs-Ereignis erzeugen, das keine fachliche Verarbeitung auslöst — Vorschlag: im Sample-Repo ein Label oder ein *unzugewiesenes* Kommentar-Ereignis; noch besser geeignet: der erste reale Durchlauf selbst (Issue-Neuanlage), weil ohnehin beobachtet. Alternativ: Test-Webhook über GitHub-UI („Recent Deliveries" → Redeliver).
2. Serverseitig prüfen (SSH oder Admin-API mit Relay-Token): Eingang in `GitHubWebhookDeliveries`, keine Signatur-Fehlschlag-Zähler (Schritt-2-AK5-Sichtbarkeit), Auftragsanlage in `ScmWorkOrders` für aktive Consumer-Arten.
3. Artefakt: `vorbereitung-nachweis/n1-app-anbindung.md` (wird nach der Nutzerhandlung erstellt).

## Wichtige Einschränkung für die Verarbeitungswirkung

Webhook-Ereignisse werden erst dann für die **smarte** Consumer-Art aufgefächert, wenn mindestens ein Smart-Orchestration-Token existiert und der Smart-Modus aktiv ist (Backfill-Horizont: keine nachträgliche Kopie älterer Ereignisse — Befund #586/K2). Konsequenz für das Drehbuch: **Issue #1 darf erst angelegt werden, wenn die Testinstallation vollständig vorbereitet ist** (Smart-Token hinterlegt, Modus aktiv), sonst verwaist das erste Ereignis.

## KORREKTUR / Auflösung (2026-12-22, Nutzerbestätigung)

**E4 entfällt vollständig:** Die GitHub-App ist mit Zugriff auf **alle Repositories** installiert (Nutzerbestätigung). Das Sample-Calculator ist automatisch abgedeckt — es ist keine Installationserweiterung nötig. Die oben dokumentierte „erforderliche Nutzerhandlung" war zudem in ihrem konkreten UI-Pfad (github.com/settings/installations) vom Agenten ungeprüft übernommen und vom Nutzer als nicht zutreffend beanstandet — der Pfad ist damit als unbelegt gestrichen. Verbleibende Verifikation: Webhook-Eingang des ersten realen Ereignisses (im Drehbuch ohnehin beobachtet) plus serverseitiger Eingangsnachweis in `GitHubWebhookDeliveries`.
