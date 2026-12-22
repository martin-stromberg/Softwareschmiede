# Planprüfung (5b): Redesign der Orchestrierungs-Oberflächen

Stand: 2026-12-22, geprüft vom Lifecycle-Agenten (keine Subagenten verfügbar — dokumentierte Abweichung; die unabhängige Abnahme organisiert die Haupt-Session)

## Status: Plan vollständig

## Prüfung gegen Anforderung (requirement.md AK 1–7)

| AK | Abdeckung im Plan | Befund |
|---|---|---|
| AK-1 Stitch-Entwürfe konsistent/deutsch/keine Extras | `design/` — 5 Screens in Richtung B (screen1b/1c Timeline light+dark, screen2 Ereignisse, screen3 Settings), ein Designsystem (`Developer Light` bzw. Dark-Variante), deutsche Texte, Entgleisungen dokumentiert und ausgeschlossen | abgedeckt |
| AK-2 Gate | Alle vier Entscheidungen vom Anwender getroffen und in plan.md verankert (Richtung B ohne Mischform, A1–A3 bestätigt, resx vollumfänglich, Zeitdarstellung) | abgedeckt |
| AK-3 Umsetzung ohne Feature-Umbau | plan.md 4.1/4.2: reine View/ViewModel-Präsentation, Datenquelle unverändert | abgedeckt |
| AK-4 resx de/en, Themes/Styles, Guard-Tests | Nachtrag Punkt 2: Infrastruktur-Neuaufbau + Migration berührter Bereiche; Nachtrag Punkt 3: Guard-Test-Umschreibung | abgedeckt |
| AK-5 FlaUI-E2E angepasst + voller Lauf grün | plan.md 4.2 Schritt 6 + 4.4 Verifikation (inkl. AutomationId-Erhalt) | abgedeckt |
| AK-6 Dark/Light geprüft | Beide Theme-Varianten als Stitch-Referenz vorhanden; semantische Brushes in beiden Themes (plan.md 4.2 Schritt 1); Sichtprüfung beider Themes in 4.4 | abgedeckt |
| AK-7 Verlauf vollständig/umbrechend/typenunterscheidbar/Zeit gliedernd | Kern des typisierten Anzeigemodells + Timeline-Darstellung; BoundingBox-Assertions in 4.4 | abgedeckt |

## Testbedarf-Prüfung

- Unit-/Guard-Tests für das neue Mapping (Gruppierung, Zeitformat, Datumstrenner, Art-Zuordnung) — im Plan als Testanpassung enthalten; ergänzend neue reine Mapping-Tests möglich (statische Fabrik). ✔
- E2E: bestehender `E2E_ProjectOrchestration` adressiert AutomationIds — Erhalt oder angepasste Konsolidierung ist verankert. ✔
- Reale End-to-End-Abnahme mit Screenshots beider Themes + Sichtprüfung ist verankert. ✔

## Verbleibende Risiken (keine Lücken)

- Umfang der SettingsView-Migration ist groß — als Arbeitsrisiko akzeptiert, keine Planlücke.
- E2E-Laufzeit in dieser Sandbox (FlaUI braucht interaktive Session) — wird im Testschritt bewertet, ggf. Anwender-Einbindung bei Nicht-Durchführbarkeit.
