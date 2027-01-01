# Planprüfung – Schritt 9

**Status:** Plan vollständig

(Hinweis: In dieser Ausführungsumgebung können technisch keine Subagenten gestartet werden; die Prüfung erfolgte durch den Hauptagenten mit frischer Lektüre von Anforderung und Bestandsaufnahme — dokumentierte Abweichung vom Lifecycle.)

## Prüfung der Akzeptanzkriterien gegen den Plan

1. **Genau eine Bearbeitung bei Doppelbeobachtung** — abgedeckt durch Schritt 4 (Dedup-Nachweis beide Reihenfolgen auf Kernebene; der Kern ist die einzige Aufnahme, eindeutiger EventKey-Index als Grenze). ✔
2. **Modusauswahl persistent + wirksam** — abgedeckt durch Schritte 1 (Persistenz), 2 (Wirksamkeit auf Beobachtungswege), 3 (UI), E2E-Persistenznachweis. ✔
3. **Abschaltung nur bei bestätigter Einrichtung, sonst Hinweis** — abgedeckt durch `ScmObservationModeService` (Bestätigung über den Status-Endpunkt aus Schritt 1/2, `IGitHubAppAdminService.GetStatusAsync`/`IsComplete`) und den warnenden Hinweistext; Fehler/nicht abfragbar = konservativ nicht abgeschaltet. ✔
4. **Kein Ereignisverlust im neuen Modus** — Push-Weg läuft unabhängig weiter; bei nicht bestätigter/nicht abfragbarer Einrichtung bleibt der Pull aktiv; Serverausfall reaktiviert den Pull automatisch. ✔
5. **Keyword-Auslösung unverändert in beiden Modi** — kein Eingriff in die Validierung; der Modus wirkt ausschließlich auf die Beobachtungsquelle. Bestehende Tests bleiben grün. ✔
6. **Dokumentierte Übergangs-/Führungsregel** — Schritt 7. ✔

## Testbedarf

- Unit: Settings-Roundtrip, Moduslogik (alle vier Quadranten + Fehlerfall), Dedup-Kern (beide Reihenfolgen, Schlüsselkonsistenz, kein falsches Dedup). ✔
- E2E: genau ein konsolidierter FlaUI-Test des exakten Benutzerflusses inkl. Persistenz, Hinweistext und geometrischer Assertion. ✔
- Reale End-to-End-Abnahme: Die Einstellungs-UI ist über den FlaUI-E2E real abnehmbar; die serverübergreifende Koexistenz mit echtem GitHub ist in dieser Umgebung nicht durchführbar — dokumentiert in test-results.md.

## Vollständigkeitsaspekte

- Rückwärtskompatibilität: Standard `InboxPull` = bisheriges Verhalten. ✔
- Provider-Scope: nur GitHub betroffen, BitBucket unverändert; dokumentierter, bestätigter Scope-Ausschluss. ✔
- UI-Texte laienverständlich, Labels einzige Quelle (`ScmObservationModeText`). ✔
