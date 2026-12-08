# Requirement: StatusServer – optionale automatische Repository-Erkennung

## Fachliche Zusammenfassung

`GitHubStatusService` wird um eine opt-in Repository-Discovery erweitert. Bei `GitHub:AutoDiscover=true` und gesetztem `GitHub:Token` ermittelt der StatusServer die für das Token-Konto sichtbaren Repositories über `GET /user/repos` vollständig paginiert, filtert sie serverseitig und führt sie mit den explizit konfigurierten `GitHub:Repositories` nach einer noch festzulegenden Merge-Semantik zusammen. Die so bestimmten Repositories durchlaufen die bestehende Aggregation von Pull Requests, Releases und offenen Issues und werden auf `/` sowie `/status.json` sichtbar. Mit `AutoDiscover=false` bleiben bestehende Deployments exakt unverändert.

## Fachlicher Scope

- **Verarbeitungseinheit:** Ein anzuzeigendes GitHub-Repository im Format `owner/repo` als Eingangseinheit der bestehenden Repository-Statusaggregation. Die Discovery bestimmt ausschließlich die Menge dieser Repository-Einheiten; die fachliche Aggregation der Inhalte je Repository bleibt die bestehende Verarbeitung in `GitHubStatusService.GetRepositoryStatusAsync`.
- **Auslösende Ereignisse:** Aufrufe von `GET /` oder `GET /status.json`, die `GitHubStatusService.GetRepositoryStatusesAsync` ausführen. Die Discovery wird dabei nur aktiv, wenn `GitHub:AutoDiscover=true` gesetzt ist; HTTP-Abrufe unterliegen zusätzlich dem bestehenden TTL-/ETag-Cache.
- **Erwartete Wirkung:** Repositories des Token-Kontos erscheinen nach Aktivierung ohne manuelle Pflege in der GitHub-Sektion der Status-Seite und im maschinellen `status.json`, jeweils mit den bestehenden Informationen zu Pull Requests, Releases und Issue-Anzahl. Archivierte Repositories und Forks sind standardmäßig ausgeblendet und können per Konfiguration einbezogen werden. Fehler der Discovery führen nicht zu einer still leeren oder irreführenden Anzeige: Explizit konfigurierte Repositories bleiben sichtbar und der Discovery-Fehler wird als Status-Fehler erkennbar.
- **Umgang mit fehlenden Objekten:**
  - Nicht konfigurierte, aber erkannte Repositories werden als flüchtige `GitHubRepositoryOptions`-Einträge im Arbeitsspeicher erzeugt; es gibt keine Persistenz und keine Datenbankmigration.
  - Explizit konfigurierte `GitHub:Repositories` werden weiterhin über `GitHubRepositoryOptions.TryParse` gelesen und wiederverwendet.
  - `GitHub:Token` wird ausschließlich aus der bestehenden Serverkonfiguration wiederverwendet; das Feature erzeugt oder verwaltet kein Token. Bei fehlendem Token kann `/user/repos` nicht aufgerufen werden; ob dieser Fall nur inaktiv bleibt oder sichtbar gemeldet wird, ist zu klären.
  - Cache-Einträge werden im vorhandenen TTL-/ETag-Mechanismus von `GetCachedJsonAsync` geführt und wiederverwendet; veraltete erfolgreiche Antworten dürfen bei späteren Fehlern als Stale-Daten weitergenutzt werden.
- **Scope-Ausschlüsse:**
  - Keine Verhaltensänderung für Deployments mit `GitHub:AutoDiscover=false` oder ohne die neue Option.
  - Keine automatische Auswahl durch Endbenutzer und keine neue Admin-UI; die Discovery ist eine deployment-weite Serverkonfiguration.
  - Keine automatische Erkennung, Anlage oder Bearbeitung von Softwareschmiede-Aufgaben, GitHub-Projekten oder SCM-Arbeitsaufträgen. Die ursprünglich genannte Erwartung zu „Aufgaben“ ist nicht Teil dieses Features.
  - Keine Erweiterung der GitHub-App-/Webhook-/Reconciliation-Verarbeitung; die Discovery betrifft nur die bestehende PAT-basierte GitHub-Statusaggregation.
  - Keine Vollständigkeitsgarantie für Pull-Request-, Release- oder Issue-Listen über die bestehenden Top-N-/Seitenbegrenzungen hinaus. Die neue Paginierung betrifft zunächst nur `/user/repos`; eine Änderung der bestehenden Endpunktabfragen ist nicht Teil des festen Scopes, sofern nicht anders entschieden wird.
  - Kein tokenloser Fallback auf öffentliche Benutzer-Repositories, solange die Herkunft des dafür benötigten `{owner}` nicht definiert ist.
  - Keine Unterstützung von GitHub-App-Installation-Tokens für `/user/repos`, solange Verhalten und Fehlermeldung dafür nicht festgelegt sind.

## Betroffene Klassen und Komponenten

- `server/Softwareschmiede.StatusServer/Options/StatusServerOptions.cs`
  - `GitHubOptions` wird um die Discovery-Konfiguration erweitert, mindestens um `AutoDiscover` sowie Optionen für Archive- und Fork-Filter.
  - Zusätzlich sind je nach Klärung Optionen für `affiliation`, `visibility`, `sort` und eine maximale Repository-Anzahl erforderlich; verbindliche Namen und Typen werden in der Planung festgelegt.
- `server/Softwareschmiede.StatusServer/Options/GitHubRepositoryOptions.cs`
  - Wird als bestehende, fachliche Repository-Einheit wiederverwendet; keine zwingende Änderung erkennbar.
- `server/Softwareschmiede.StatusServer/GitHub/GitHubStatusService.cs`
  - `GetRepositoryStatusesAsync` erhält eine vorgelagerte Ermittlung der effektiven Repository-Menge aus expliziter Liste und optionaler Discovery.
  - Neuer Discovery-Pfad für `GET /user/repos` mit Paginierung, Filterung und Mapping auf `GitHubRepositoryOptions`.
  - Neues internes Response-Model für `/user/repos`, mindestens mit `full_name`, `fork`, `archived` und `private`.
  - Bestehender TTL-/ETag-Cache `GetCachedJsonAsync` und bestehende Fehlerübersetzung `DescribeError` sind zu nutzen bzw. für den Discovery-Fall zu erweitern.
  - `GitHubRepositoryStatus` oder das umgebende Rückgabemodell muss möglicherweise erweitert werden, damit ein Discovery-Fehler auch dann sichtbar transportiert werden kann, wenn kein einzelnes auto-erkanntes Repository vorhanden ist.
- `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs`
  - Voraussichtlich nur betroffen, falls für den Discovery-Fehler ein eigenes Anzeigeelement oder ein erweitertes Modell nötig wird. Die Darstellung der Repository-Stati selbst existiert bereits.
- `server/Softwareschmiede.StatusServer/Program.cs`
  - Keine zwingende DI-Änderung, solange die Discovery in `GitHubStatusService` bleibt; bei einem eigenständigen Discovery-Service oder geändertem JSON-Vertrag sind Registrierung bzw. Endpunkt-Mapping zu prüfen.
- Interfaces
  - Kein neues fachliches Interface zwingend erkennbar. Die Paginierungsmuster in `GitHubReconciliationApiClient.EnumeratePagedArrayAsync` und `GitHubAppInstallationApiClient` können als Referenz dienen, sind aber wegen abweichender Authentifizierung und fehlendem ETag-/TTL-Cache nicht unverändert wiederverwendbar.
- Enums
  - Kein neuer Enum zwingend erkennbar. Für `affiliation`, `visibility` und `sort` sind konfigurierbare Zeichenketten oder typsichere interne Auswahlen in der Planung zu entscheiden.
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubStatusServiceTests.cs`
  - Erweiterung über den vorhandenen `FakeHandler` und `TestTimeProvider` für Discovery, Pagination, Filter, Merge-Verhalten, Cache-/ETag-Verhalten und Fehlerfälle.
- Dokumentation
  - `server/README.md`: Konfigurationstabelle und Token-Scope-Hinweis aktualisieren.
  - `docs/help/status-webseite/installation.md`: Konfigurationstabelle, Standardwerte, Voraussetzungen und Sichtbarkeitshinweise aktualisieren.

## Implementierungsansatz

1. In `GitHubStatusService.GetRepositoryStatusesAsync` wird zunächst die effektive Repository-Menge bestimmt. Explizit konfigurierte Einträge werden wie bisher in konfigurierter Reihenfolge über `GitHubRepositoryOptions.TryParse` verarbeitet; ungültige Einträge bleiben übersprungen und werden geloggt.
2. Bei aktiver Discovery und gesetztem Token wird `GET /user/repos` paginiert mit `per_page=100` und aufsteigendem `page` aufgerufen, bis eine Seite weniger als die Seitengröße liefert. Die konkreten API-Parameter `affiliation`, `visibility` und `sort` werden konfigurierbar bzw. nach den zu klärenden Defaults gesetzt.
3. Die Discovery-Antworten laufen durch denselben TTL-/ETag-Mechanismus wie die übrigen Endpunkte. Ob dabei jede Page einzeln oder das aggregierte Discovery-Ergebnis als Einheit gecacht wird, ist unter Rate-Limit-, Konsistenz- und Fehleraspekten festzulegen.
4. Erkannte Repositories werden serverseitig anhand von `archived` und `fork` gefiltert; beide Typen sind per Default ausgeschlossen und über Konfiguration einblendbar. `full_name` wird auf `GitHubRepositoryOptions` abgebildet.
5. Explizite und erkannte Repositories werden entsprechend der noch zu entscheidenden Merge-Semantik kombiniert. Bei einer Union ist eine eindeutige Deduplizierung und deterministische Reihenfolge erforderlich.
6. Für die effektive Repository-Menge wird die bestehende `GetRepositoryStatusAsync`-Verarbeitung unverändert je Repository ausgeführt, sodass Pull Requests, Releases, Issue-Anzahl, Cache, Stale-Verhalten und Fehleranzeige konsistent bleiben.
7. Discovery-Fehler werden geloggt und dürfen explizit konfigurierte Repositories nicht unterdrücken. Für die sichtbare Fehleranzeige muss ein geeigneter Transport im vorhandenen repository-zentrierten Anzeige-/JSON-Modell gewählt werden, ohne Bestandsnutzer unnötig zu brechen.
8. Die Paginierung orientiert sich fachlich an den vorhandenen vollständig paginierenden GitHub-Clients (`GitHubReconciliationApiClient`, `GitHubAppInstallationApiClient`). Eine Extraktion gemeinsamer Hilfslogik ist nur sinnvoll, wenn sie die unterschiedlichen Authentifizierungs- und Cache-Anforderungen nicht verwischt.

## Konfiguration

Die Konfiguration liegt auf Server-/Deployment-Ebene in der bestehenden `GitHub`-Sektion (`appsettings.json`, Umgebungsvariablen oder User-Secrets) und gilt global für alle Benutzer der Status-Webseite. Eine benutzerspezifische oder datenbankpersistierte Admin-Einstellung ist nicht vorgesehen.

Verbindlich ist:

- `GitHub:AutoDiscover`: `bool`, Default `false`.
- Archive und Forks sind bei aktiver Discovery per Default ausgeblendet und per Konfiguration einblendbar.

Zu konkretisieren sind insbesondere:

- Default und Konfigurationsname für `affiliation` (Vorschlag der Anforderung: Default `owner`).
- Default und Konfigurationsname für `visibility`, insbesondere im Hinblick auf private Repositories.
- Default und Konfigurationsname für `sort` sowie die Reihenfolge relativ zu explizit konfigurierten Repositories.
- Optionaler Höchstwert für auto-erkannte Repositories, z. B. zur Begrenzung von Rate-Limit und Seitenlänge.

`GitHub:Token` bleibt ein Geheimnis und darf nicht ins Repository eingecheckt werden. Die Dokumentation muss die benötigten Token-Scopes getrennt für rein öffentliche und für private Repository-Sichtbarkeit beschreiben.

## Offene Fragen

1. **Trigger-/Merge-Semantik:** Greift `AutoDiscover` nur, wenn `GitHub:Repositories` leer ist, oder immer als Union mit der expliziten Liste? Bei Union: Wie wird dedupliziert, und welche Reihenfolge gilt bei Überschneidungen?
2. **`affiliation`-Default:** Ist der GitHub-Default `owner,collaborator,organization_member` gewollt oder soll – wie vorgeschlagen – `owner` der Default sein, um unerwartet viele Fremd- und Org-Repositories zu vermeiden?
3. **Private Repositories:** Sollen private Repositories per Default erscheinen dürfen? Deren Namen wären für alle berechtigten Status-Seiten-Nutzer der Rollen `Administration` und `Ueberwacher` sichtbar. Welche Token-Scopes sind dafür verbindlich zu dokumentieren?
4. **Obergrenze:** Soll die Anzahl auto-erkannte Repositories gedeckelt werden, und wie wird eine Überschreitung sichtbar gemacht?
5. **Token-Form:** Wie soll der StatusServer reagieren, wenn `GitHub:Token` kein benutzerbezogenes PAT ist und `/user/repos` deshalb mit 403 scheitert (z. B. GitHub-App-Installation-Token)? Ist dafür ein spezifischer Fehlertext erforderlich?
6. **Sortierung:** Soll die Discovery `sort=updated` verwenden oder eine andere deterministische Sortierung? Stehen explizit konfigurierte Repositories vor oder nach erkannten Repositories?
7. **Tokenloser Fallback:** Wird `GET /users/{owner}/repos` als optionale zusätzliche Betriebsart benötigt, oder wird dieser Weg gestrichen? Falls benötigt: Woher kommt `{owner}` und wie heißt die Option?
8. **Fehlerdarstellung:** Wie wird ein Discovery-Fehler im aktuellen repository-zentrierten Modell sichtbar, insbesondere wenn keine auto-erkannten Repositories vorhanden sind? Dafür sind Auswirkungen auf HTML-Anzeige und `status.json`-Vertrag zu entscheiden.
9. **Fehlendes Token:** Ist `AutoDiscover=true` ohne `GitHub:Token` eine still inaktive Konfiguration oder ein sichtbarer Konfigurations-/Statusfehler?
10. **Paginierungsumfang:** Bestätigt bleibt die neue Paginierung auf `/user/repos` begrenzt? Die bestehenden Pulls-/Releases-/Issues-Abrufe behalten ihre bisherigen Top-N-/Seitenbegrenzungen, sofern keine gesonderte Erweiterung entschieden wird.
11. **Cache-Granularität:** Sollen einzelne `/user/repos`-Pages oder das zusammengesetzte Discovery-Ergebnis im TTL-/ETag-Cache liegen, um Rate-Limit, Konsistenz und Stale-Verhalten ausgewogen zu behandeln?
