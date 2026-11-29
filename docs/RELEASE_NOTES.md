# Release Notes

## Important Notes Before Update

- There are no special notices.

## What's New

- Fixed: the "N Todos" button on task tiles (sidebar and dashboard "Active Tasks" list) is no longer clipped when space runs short — the symbol/button row now wraps to a second line, so the button stays fully visible and clickable and all prefix symbols (work item kind, SCM plugin, AI plugin, status glyph) remain completely visible.
- The work item kind badge on task tiles now shows only the symbol — the full kind name (e.g. "Issue-Aufbereitung") remains readable via the badge tooltip.
- Fixed: the sidebar's "Active Tasks" list is now fully hidden while the sidebar is collapsed to its 48-px state and reappears when the sidebar is expanded again.
- The groups in the grouped modes (Repository, AI, Kind) of the "Active Tasks" list (sidebar and dashboard) can now be collapsed and expanded individually via a toggle in the group header, which shows "Name (count)"; the collapsed state is persisted per view and mode via the `AppSetting` keys `aktiveaufgaben.gruppen.zugeklappt` / `aktiveaufgaben.gruppen.zugeklappt.dashboard` using stable group keys (`repo:` / `ai:` / `kind:`) that survive e.g. repository renames; the flat Date mode is unchanged, and all groups are expanded by default.

## Wichtige Hinweise vor dem Update

- Es gibt keine besonderen Hinweise.

## Neuerungen

- Behoben: Der „N Todos"-Button auf den Aufgabenkacheln (Liste „Aktive Aufgaben" in Seitenleiste und Dashboard) wird bei Platzmangel nicht mehr abgeschnitten — die Symbol-/Buttonzeile bricht jetzt auf eine Folgezeile um, sodass der Button vollständig sichtbar und klickbar bleibt und alle vorgelagerten Symbole (Auftragsart, SCM-Plugin, KI-Plugin, Statussymbol) komplett sichtbar bleiben.
- Das Auftragsart-Badge auf den Aufgabenkacheln zeigt jetzt nur noch das Symbol — der Auftragsart-Volltext (z. B. „Issue-Aufbereitung") bleibt über den Tooltip des Badges lesbar.
- Behoben: Die Liste „Aktive Aufgaben" der Seitenleiste ist im eingeklappten 48-px-Zustand jetzt vollständig ausgeblendet und erscheint beim Aufklappen der Seitenleiste wieder.
- Die Gruppen in den gruppierten Modi (Repository, KI, Auftragsart) der Liste „Aktive Aufgaben" (Seitenleiste und Dashboard) lassen sich jetzt einzeln über einen Schalter im Gruppenkopf auf- und zuklappen, der Kopf zeigt „Name (Anzahl)"; der Zugeklappt-Zustand wird pro Ansicht und Modus über die `AppSetting`-Schlüssel `aktiveaufgaben.gruppen.zugeklappt` / `aktiveaufgaben.gruppen.zugeklappt.dashboard` mit stabilen Gruppenschlüsseln (`repo:` / `ai:` / `kind:`) persistiert, die z. B. Repository-Umbenennungen überstehen; der flache Datum-Modus bleibt unverändert, alle Gruppen sind standardmäßig aufgeklappt.
