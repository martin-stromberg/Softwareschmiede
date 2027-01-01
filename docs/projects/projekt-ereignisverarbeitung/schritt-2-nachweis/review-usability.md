# Usability-Review — Admin-Oberflächen Schritt 2

Selbstreview (Prozessabweichung: keine Subagenten verfügbar). Betroffene UI: Token-Anlageformular, Consumer-Art-Änderungsseite, Fehlersicht `/admin/events/errors`, Admin-Navigation.

## Prüfpunkte

1. **Token-Anlage ohne stillen Default** — Die Consumer-Art ist ein Pflichtwahl-Feld mit leerer Platzhalteroption „— bitte ausdrücklich wählen —". Fehlende/ungültige Wahl erzeugt eine verständliche Fehlermeldung („Bitte wählen Sie die Consumer-Art ausdrücklich aus — es gibt keinen stillen Standard.") mit Kontext-Rendering (Label-Eingabe und Formularzustand bleiben erhalten). ✅ Durch HTML-Assertionen in `AdminTokenTests` belegt.
2. **Consumer-Art-Änderung** — Bestätigungsseite im bestehenden Danger-Card-Muster (wie Widerruf): nennt die bisherige Art, warnt vor der sofortigen Stream-Umhängung (HTTP 400 für die bisherige Art, fail-closed) und verlangt eine aktive Checkbox-Bestätigung plus ausdrückliche Neuwahl. Abbruch-Link führt zurück zur Liste. ✅ HTML-Assertionen im Test.
3. **Fehlersicht** — Aufbau in der bestehenden Admin-Seitensprache: Count-Chips als Signal, erklärender Einleitungstext („verschwinden niemals lautlos"), je Abschnitt fachliche Erklärung der Bedeutung (401-Ablehnungen = endgültiger Verlust wegen fehlender GitHub-Wiederholung; Failed-Aufträge erfordern fachliche Klärung). Leerzustand wird positiv ausgewiesen („keine Fehlerzustände"). ✅ HTML-Assertionen im Endpoint-Test.
4. **Konsistenz** — Keine neuen CSS-Klassen außerhalb des Bestandsinventars; `danger-card`/`pill err`/`kv-grid`/`counts` werden wie in den bestehenden Admin-Seiten verwendet; PRG-Muster (Redirect mit festen `msg`/`err`-Schlüsseln) unverändert. ✅
5. **Mehrsprachigkeit** — Der Server ist einsprachig Deutsch (Bestandskonvention), keine resx-Pflicht wie im WPF/Blazor-Client. ✅

## Befund

Keine Usability-Mängel festgestellt. Die Pflichtbestätigung bei der Consumer-Art-Umhängung verhindert versehentliche Stream-Unterbrechungen; die Fehlersicht macht dauerhafte Fehler ohne Log-Lektüre auffindbar — genau die geforderte Wirkung.
