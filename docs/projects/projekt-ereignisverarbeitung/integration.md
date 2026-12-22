# Integrationsziel und Upstream-Abgleich

## Zielintegrationsbranch

**`staging`** — Quelle: dokumentierter Repository-Workflow (Staging-Workflow: Feature-/Projektbranches → staging → Promotion nach main; vgl. `.github/workflows/pr-staging-ci.yml` und Projektpraxis).

Der Projekt-Basisbranch `projekt-ereignisverarbeitung` wurde von `origin/staging` abgezweigt (Ausgangspunkt 91731462, 2026-12-20).

## Upstream-Abgleich

Nach jedem erfolgreich gemergten Entwicklungsschritt wird geprüft, ob `origin/staging` gegenüber dem Basisbranch fortgeschritten ist; bei Fortschritt wird staging in den Basisbranch gemergt (Ergebnis hier dokumentiert), bevor der nächste Schritt startet.

### Protokoll

| Datum | Prüfung | Ergebnis |
|-------|---------|----------|
| 2026-12-20 | Initial | Basisbranch auf Stand von origin/staging erstellt, keine Differenz |
