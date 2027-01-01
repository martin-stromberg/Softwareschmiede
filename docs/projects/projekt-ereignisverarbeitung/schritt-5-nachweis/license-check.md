# License Check – Schritt 5: Projektzuordnung

Unabhängig verifiziert am Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `e4916c00`.

## Vorgehen

- Diff des Branches gegen Merge-Base mit `origin/staging` (`91731462`) auf Änderungen an `*.csproj`, `*.props`, `packages.lock.json` und `Directory.Packages.props` geprüft.
- Schritt-5-Commit `e4916c00` selbst: **keine** Änderungen an Projekt-/Paketdateien (verifiziert via `git show e4916c00 --stat`).

## Ergebnis

### Neue Paket-Abhängigkeiten im Schritt-5-Commit

Keine. Der Commit `e4916c00` fügt keine Paket-Abhängigkeiten hinzu.

### Neue Paket-Abhängigkeiten im Gesamt-Branch-Diff (alle Schritte 1–5 kumuliert)

| Paket | Version | Lizenz | Bewertung |
|---|---|---|---|
| `ModelContextProtocol.AspNetCore` | 2.5.0 | **Apache-2.0** (verifiziert auf nuget.org, License-Expression) | Unkritisch – permissive Lizenz, offizielles Microsoft/ModelContextProtocol-SDK-Paket, kompatibel mit kommerzieller und nicht-kommerzieller Nutzung |

**Einordnung:** Diese Abhängigkeit wurde **nicht** in Schritt 5 eingeführt, sondern in Schritt 2 (Commit `9e215fdf`, „serverseitige ereignisbereitstellung", Issue #586) in `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`. Sie taucht im kumulierten Branch-Diff auf, weil die Schritt-Branches aufeinander aufbauen.

## Fazit

- Schritt 5 selbst führt **keine neuen Paket-Abhängigkeiten** ein – keine Lizenzprüfung erforderlich.
- Die einzige im Branch-Diff neue Abhängigkeit (`ModelContextProtocol.AspNetCore` 2.5.0, aus Schritt 2) steht unter Apache-2.0 und ist lizenzrechtlich unbedenklich.
