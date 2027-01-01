# Trigger-Notiz: Pre-Release-Bau der 1.86er-Linie (01.01.)

Diese Datei existiert, damit der Trigger-Commit zur Versionsanhebung eine
echte Tree-Änderung trägt — ein leerer Commit würde vom Backmerge-Skip der
staging-CI als „tree-identisch mit main" erkannt und der Bau übersprungen.

## Sachverhalt

- semantic-release ermittelt Versionen aus den im Branch erreichbaren Tags.
- Der Backmerge (PR #606) machte den Tag v1.86.0-rc.2 in staging erreichbar;
  vorher produzierte die staging-Linie 1.85er-Versionen, während Server und
  main längst in der 1.86er-Linie waren — Pre-Releases aus staging waren für
  den Update-Mechanismus damit unsichtbar („NoUpdate").
- Für die Orchestrierer-Probe der Fehlerklasse `server` wird ein
  Pre-Release-Artefakt benötigt, das die 503-Fehlerinjektion (PR #605) enthält
  und dessen Version über 1.86.0-rc.2 liegt.
- Diese Datei kann nach erfolgreichem Bau entfernt werden; sie dokumentiert
  bis dahin, warum der Trigger-Commit kein reiner Leer-Commit sein durfte.
