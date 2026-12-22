# Teil A — Repo-Bootstrap des Sample-Calculator (A1–A3)

**Datum:** 2026-12-22 · **Ausführender:** Projektagent (per `gh` als `martin-stromberg`) · **Entscheidungsgrundlage:** E1/E2 (Nutzer, 2026-12-22)

## Ausgeführte Aktionen

1. Initialer Commit auf `main` in `martin-stromberg/Sample-Calculator` — ausschließlich Infrastruktur, **kein Anwendungscode** (E1):
   - `README.md` — erklärt Sandbox-Charakter: Anwendung entsteht vollständig durch orchestrierte Issue-Bearbeitung
   - `.github/workflows/pr-ci.yml` — PR-Checks für PRs gegen `staging` (E2): generische Technologie-Erkennung (Node.js / .NET / Python), im Bootstrap-Zustand (noch keine Projektstruktur) trivial grün mit Notice. **Designentscheidung (im Nutzer-Freiraum):** Da die Technologie des Rechners erst durch Issue #1 entsteht und unbekannt ist, erkennen beide Workflows die Projektstruktur generisch statt eine Technologie festzulegen — so erzwingt die Infrastruktur keine Technologieentscheidung, die dem Orchestrierer vorbehalten sein soll.
   - `.github/workflows/staging-release.yml` — minimaler Pre-Release-Workflow (E2): Push auf `staging` → Tests (gleiche Erkennung) → Pre-Release mit einfachem monotonem Tag-Schema `v0.1.0-pre.<run_number>`, Release-Body mit Commit-Liste seit letztem Pre-Release, `--prerelease`, ohne semantic-release/Backmerge/Asset-Repair. Permissions `contents: write`, Concurrency ohne cancel-in-progress.
2. `staging`-Branch von `main` abgezweigt, beides gepusht (ausdrücklich freigegeben — Sandbox-Repo).

## Nachweis (selbst geprüft)

| Prüfung | Befehl | Ergebnis |
|---|---|---|
| Branches existieren | `gh api repos/martin-stromberg/Sample-Calculator/branches` | `main`, `staging` |
| Pre-Release-Workflow lief beim staging-Push | `gh run list -R martin-stromberg/Sample-Calculator` | Run 51053775523 „Pre-Release", **completed / success**, 34 s, 2026-12-22T12:09:35Z |
| Erstes Pre-Release automatisch erzeugt | `gh release list -R martin-stromberg/Sample-Calculator` | **„Pre-Release v0.1.0-pre.1"**, prerelease, Tag `v0.1.0-pre.1`, 2026-12-22T12:10:06Z |

Damit ist die Kernmechanik „Push auf staging → Tests → Pre-Release" im Bootstrap-Zustand bereits einmal echt durchlaufen (A3-Trockenverifizierung). Der pr-ci.yml wird erst mit dem ersten echten PR erprobt (erfolgt im Nachweis Teil B durch den Orchestrierungs-PR selbst; ein separater synthetischer Test-PR wurde nicht angelegt, weil er unvermeidbare SCM-Ereignisse erzeugt, die später die Nachweis-Beobachtung verrauschen würden — Designentscheidung).

## Verbleibende Einschränkungen

- Kein Branch-Schutz konfiguriert (weder main noch staging). Für den Nachweis nicht zwingend; der Admin-Merge (N8) ist ohnehin manuell. Bei Bedarf nachträglich.
- Der Workflow `pr-ci.yml` ist unerprobt, bis der erste echte PR läuft — das ist Teil des Nachweises, keine Vorbereitungslücke.
- Bootstrap-Arbeitskopie lag temporär unter `D:\temp\sample-calculator-bootstrap` (kein dauerhafter Klon nötig; weitere Arbeit am Repo erfolgt durch die Orchestrierung).
