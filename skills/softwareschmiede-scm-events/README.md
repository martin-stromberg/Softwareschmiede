# Skill-Versionierung: softwareschmiede-scm-events

Dieses Verzeichnis enthält die im Repository versionierte Fassung von `SKILL.md` für den Skill `softwareschmiede-scm-events`.

## Verbindliche Richtungsregel V4

Das Benutzerverzeichnis `~/.agents/skills/softwareschmiede-scm-events` bleibt inhaltlich hoheitlich. Bei einem Konflikt zwischen der Benutzerverzeichnis-Fassung und dieser Repo-Fassung gewinnt immer die Fassung aus dem Benutzerverzeichnis; die Repo-Fassung wird anschließend nachgezogen.

Die Gegenrichtung (Repo-Fassung → Benutzerverzeichnis) erfolgt niemals automatisch. Sie ist ausschließlich nach ausdrücklicher Nutzerbestätigung zulässig, etwa als Verteilungsweg für projektseitig vorbereitete Updates.

## Divergenz-Erkennung

Vom Repository-Stamm aus prüft das folgende Kommando, ob beide Fassungen byte-identisch sind:

```bash
python tools/compare-skill-version.py
```

Exit-Codes:

- `0`: beide Fassungen sind identisch
- `1`: beide Fassungen sind divergent oder die Repo-Fassung fehlt
- `2`: die Benutzerverzeichnis-Fassung fehlt

## Archiv-Hinweis

`docs/features/projekt-ereignisverarbeitung-schritt-8-event-skill/skill-entwurf/SKILL.md` ist eine historische Archiv-Fassung aus Schritt 8. Diese Datei gilt nicht als Referenz und darf bei Konflikten oder Abgleichen nicht als maßgebliche Quelle verwendet werden.
