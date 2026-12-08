# Dokumentations- und Konfigurationsbestand

## `server/Softwareschmiede.StatusServer/appsettings.json`
Datei: `server/Softwareschmiede.StatusServer/appsettings.json`

Aktueller `GitHub`-Abschnitt (Zeilen 5–9):

| Schlüssel | Aktueller Wert | Beschreibung |
|-----------|----------------|--------------|
| `Repositories` | `[]` | Leere explizite Repository-Liste. |
| `Token` | `null` | Kein Token in der eingecheckten Konfiguration. |
| `CacheTtlSeconds` | `60` | Cache-Mindestabstand. |

Es sind keine Discovery-Schlüssel eingetragen. `appsettings.Development.json` ist leer (Zeilen 1–2).

## `server/README.md`
Datei: `server/README.md`

Relevanter Bestand:

- Die Endpunkttabelle beschreibt `GET /` als HTML-Statusseite und `GET /status.json` als maschinelle Sicht mit `GeneratedUtc`, `Instances`, `GitHub` (Zeilen 12–15).
- Die Konfigurationstabelle enthält für `GitHub` nur `Repositories`, `Token` und `CacheTtlSeconds` (Zeilen 95–103).
- `GitHub:Token` wird als optionales PAT für höhere Rate-Limits beschrieben; als Scope ist aktuell nur `public_repo` angegeben (Zeile 101).
- Der Token-Hinweis verlangt, das Token nicht einzuchecken, sondern per Umgebungsvariable/User-Secrets zu setzen (Zeilen 114–115).
- Die GitHub-App-Authentifizierung ist ausdrücklich getrennt; die bisherige read-only PAT-Statusaggregation unter `GitHub:Token` bleibt davon unberührt (Zeilen 195–202).
- Für Updates wird dasselbe optionale `GitHub:Token` im Update-Client mitverwendet; dort ist es nur ein Rate-Limit-Token für Release-Abfragen (Zeilen 405–407).

Nicht dokumentiert sind `AutoDiscover`, Archive-/Fork-Verhalten, Sichtbarkeit privater Repositories, `/user/repos`, `affiliation`, `visibility`, `sort`, eine Repository-Obergrenze oder unterschiedliche Token-Scopes für öffentliche/private Sichtbarkeit.

## `docs/help/status-webseite/installation.md`
Datei: `docs/help/status-webseite/installation.md`

Relevanter Bestand:

- Die Konfigurationstabelle enthält `GitHub:Repositories` mit Standard `[]`, `GitHub:Token` mit Standard `null` und `GitHub:CacheTtlSeconds` mit Standard `60` (Zeilen 30–37).
- Der Token wird dort allgemein als optionales PAT für höhere Rate-Limits beschrieben (Zeile 35).
- Die Umgebungsvariablen-Konvention nennt `GitHub__Token` als Beispiel (Zeilen 106–110).
- Der Update-Abschnitt beschreibt die Mitverwendung von `GitHub:Token` durch den Update-HttpClient und dass kein separater Update-Token nötig ist (Zeilen 95–97).

Nicht dokumentiert sind auch hier alle Discovery-Optionen, Filter-Defaults, private Repository-Sichtbarkeit, Token-Scope-Unterschiede und Fehler-/Leerzustände einer automatischen Repository-Erkennung.

## Suchbefund zu Discovery-Begriffen

Eine Suche nach `user/repos`, `AutoDiscover`, `IncludeArchived`, `IncludeForks`, `affiliation` und `visibility` findet im `server/`-Bereich und in `docs/help/status-webseite` keine vorhandene Discovery-Implementierung oder -Dokumentation. Treffer zu `user/repos` existieren nur im Desktop-GitHub-Plugin und dessen Tests (`plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.cs`, `src/Softwareschmiede.Tests/Infrastructure/Plugins/GitHubPluginTests.cs`).
