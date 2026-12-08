# Bestandsaufnahme: StatusServer – optionale automatische Repository-Erkennung

Analysiert wurde der bestehende StatusServer rund um die PAT-basierte GitHub-Statusaggregation, ihre Anzeige über `/` und `/status.json` sowie vorhandene GitHub-Paginierungs- und `/user/repos`-Referenzen im Projekt. Grundlage ist die übersetzte Anforderung in `requirement.md`.

## Zusammenfassung

- Die StatusServer-GitHub-Aggregation ist bereits vollständig repository-zentriert vorhanden: `GitHubStatusService.GetRepositoryStatusesAsync` verarbeitet ausschließlich die explizit konfigurierte Liste `GitHub:Repositories` in konfigurierter Reihenfolge.
- Eine automatische Repository-Discovery existiert im StatusServer nicht. Es gibt weder `GitHub:AutoDiscover` noch Optionen für Archive, Forks, `affiliation`, `visibility`, `sort` oder eine maximale Repository-Anzahl; `/user/repos` wird im StatusServer nicht aufgerufen.
- Die bestehende Aggregation nutzt je Repository drei unpaginierte Endpunkte: Pull Requests (`per_page=20`), Releases (`per_page=5`) und Issues (`per_page=100`). Der vorhandene In-Memory-Cache ist TTL-/ETag-basiert und kann bei späteren Fehlern stale Daten zurückgeben.
- Fehler werden aktuell nur innerhalb eines einzelnen `GitHubRepositoryStatus` transportiert und repository-bezogen in HTML angezeigt. Ein repository-übergreifender Discovery-Fehler hat im vorhandenen Rückgabe-, HTML- und JSON-Modell keinen eigenen Platz.
- Es existieren zwei serverseitige vollständig paginierende GitHub-API-Clients (`GitHubReconciliationApiClient`, `GitHubAppInstallationApiClient`) sowie eine ältere Desktop-Plugin-Implementierung von `GET user/repos?affiliation=owner&per_page=100` mit Link-Header-Paginierung. Keine dieser Implementierungen ist unverändert an den TTL-/ETag-Cache des StatusServers angeschlossen.
- Für den fachlichen Bereich ist kein eigenes Interface und kein eigener Enum vorhanden. Einzig der Desktop-GitHub-Transport verwendet das austauschbare Interface `IGitHubEventApiClient`; der StatusServer hängt direkt am konkreten `GitHubStatusService`.
- Die Dokumentation beschreibt aktuell nur `GitHub:Repositories`, `GitHub:Token` und `GitHub:CacheTtlSeconds`; Discovery-Optionen, Token-Scopes für private Repositories und Sichtbarkeitshinweise fehlen.
- Die Anforderung ändert keine projektweite Konvention im Sinne der Querschnittsanalyse (kein neues URL-, Auth-, Serialisierungs- oder Datenzugriffsmuster für bestehende Funktionen); eine Datei `inventory/querschnitt.md` wurde daher nicht angelegt.

Test-Ausgangszustand: Der vollständige Debug-Build war erfolgreich (0 Warnungen, 0 Fehler). Die drei blockierenden regulären Testläufe waren erfolgreich: `Softwareschmiede.Tests` 3213 bestanden / 0 fehlgeschlagen / 3 übersprungen, `Softwareschmiede.IntegrationTests` 445 bestanden / 0 fehlgeschlagen / 0 übersprungen (Wiederholungslauf mit Exit-Code 0 nach einem initialen Harness-/Pipe-Problem), `Softwareschmiede.StatusServer.Tests` 256 bestanden / 0 fehlgeschlagen / 0 übersprungen. Es wurden keine bereits vorhandenen Testfehler nachgewiesen. Die separate, nicht blockierende OS-interface-Lane wurde nicht ausgeführt; Details und Nachweise stehen in [inventory/tests.md](inventory/tests.md).

## Details

- [Datenmodell](inventory/models.md)
- [Logik](inventory/logic.md)
- [Interfaces](inventory/interfaces.md)
- [Dokumentation und Konfigurationsdateien](inventory/documentation.md)
- [Tests](inventory/tests.md)
