# Release Notes

## Important Notes Before Update

- There are no special notices.

## What's New

- New one-off action "Jetzt verarbeiten…" in the SCM event queue: a waiting event without a started delivery attempt can be pushed into processing immediately via a confirmation dialog that names the overridden waiting reason — the action overrides the admission and delay gates exactly once for this attempt (retry backoff/due time, predecessor order, task pause, parallelism limits including the start-slot reservation, stability period), while delivery validations, CLI readiness and consistency checks stay in effect; the intervention is logged in the task log including the overridden reason, and for a keyword-deferred event the directive-derived task pause is stepped back like on cancel while a deliberately set user pause keeps blocking the other events.
- Fixed: the "N Todos" button on task tiles (sidebar and dashboard "Active Tasks" list) is no longer clipped when space runs short — the symbol/button row now wraps to a second line, so the button stays fully visible and clickable and all prefix symbols (work item kind, SCM plugin, AI plugin, status glyph) remain completely visible.
- The work item kind badge on task tiles now shows only the symbol — the full kind name (e.g. "Issue-Aufbereitung") remains readable via the badge tooltip.
- Fixed: the sidebar's "Active Tasks" list is now fully hidden while the sidebar is collapsed to its 48-px state and reappears when the sidebar is expanded again.

## Wichtige Hinweise vor dem Update

- Es gibt keine besonderen Hinweise.

## Neuerungen

- Neue Einmal-Aktion „Jetzt verarbeiten…" in der SCM-Ereignisübersicht: Ein wartendes Ereignis ohne begonnenen Zustellversuch lässt sich über einen Bestätigungsdialog, der den überstimmten Wartegrund benennt, sofort in die Verarbeitung geben — die Aktion überstimmt genau für diesen einen Versuch die Zulassungs- und Verzögerungsregeln (Wiederholungs-Backoff und Fälligkeit, Vorgänger-Reihenfolge, Aufgabenpause, Parallel-Limits inklusive Startplatz-Reservierung, Stabilitätsfrist), während Zustell-Validierungen, CLI-Bereitschafts- und Konsistenzprüfungen wirksam bleiben; der Eingriff wird mit dem überstimmten Grund im Aufgabenprotokoll vermerkt, bei einem per Keyword verzögerten Ereignis wird die direktivenabgeleitete Aufgabenpause wie beim Abbrechen zurückgestuft, während eine bewusst gesetzte Anwenderpause die übrigen Ereignisse weiter sperrt.
- Behoben: Der „N Todos"-Button auf den Aufgabenkacheln (Liste „Aktive Aufgaben" in Seitenleiste und Dashboard) wird bei Platzmangel nicht mehr abgeschnitten — die Symbol-/Buttonzeile bricht jetzt auf eine Folgezeile um, sodass der Button vollständig sichtbar und klickbar bleibt und alle vorgelagerten Symbole (Auftragsart, SCM-Plugin, KI-Plugin, Statussymbol) komplett sichtbar bleiben.
- Das Auftragsart-Badge auf den Aufgabenkacheln zeigt jetzt nur noch das Symbol — der Auftragsart-Volltext (z. B. „Issue-Aufbereitung") bleibt über den Tooltip des Badges lesbar.
- Behoben: Die Liste „Aktive Aufgaben" der Seitenleiste ist im eingeklappten 48-px-Zustand jetzt vollständig ausgeblendet und erscheint beim Aufklappen der Seitenleiste wieder.
