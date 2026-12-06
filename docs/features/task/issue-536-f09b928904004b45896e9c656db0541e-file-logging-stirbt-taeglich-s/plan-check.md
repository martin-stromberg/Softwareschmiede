# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Über mindestens ein Datei-Größenlimit hinaus laufende Instanz schreibt weiter; nach dem Limit entsteht eine rollierte Datei statt eines stillen Logstopps | `rollOnFileSizeLimit: true` + `fileSizeLimitBytes: 100 MiB` in neuer Fabrik `AppLoggingConfiguration` (Designentscheidungen, Programmablauf „Größenbedingte Rollierung", Umsetzungsschritte 1–2) | `FileSink_WithSmallSizeLimit_RollsMultipleTimesAndAppliesRetention` — prüft Fortschreiben eindeutiger später Marker in der neuesten sequenznummerierten Datei (Umsetzungsschritt 3, Akzeptanzszenario 1) | Abgedeckt |
| Verhalten mit kleinem, testweise gesetztem Größenlimit reproduzierbar und durch automatisierten oder dokumentierten manuellen Test nachgewiesen | Interne, optional übersteuerbare Größen-/Retentionsparameter an `CreateLoggerConfiguration` (Designentscheidung „Interne Testbarkeit der Grenzwerte") | Derselbe automatisierte Kleine-Limits-Test mit temporären Verzeichnissen und wenigen Kilobyte Limit | Abgedeckt |
| EF-Core-`Executed DbCommand`-Meldungen erscheinen im Standard-Log nicht mehr auf `Information`-Level | Enger `MinimumLevel.Override` für `Microsoft.EntityFrameworkCore.Database.Command` auf `Warning` (Designentscheidung, Programmablauf „EF-Core-Command-Filterung", Umsetzungsschritte 1, 4) | `EfCoreCommandOverride_DefaultFiltersInformationButDiagnosticActivationAllowsIt` — Abwesenheit der EF-`Information` im Standardfall (Umsetzungsschritt 4, Akzeptanzszenario 3) | Abgedeckt |
| EF-Core-Warnungen und -Fehler bleiben weiterhin sichtbar | Override-Level `Warning` lässt `Warning`/`Error` passieren (Programmablauf „EF-Core-Command-Filterung") | Explizite Assertion für EF-`Warning` **und** EF-`Error` im selben Test; zusätzlich Sichtbarkeit einer anwendungseigenen `Information` als Negativ-Kontrolle | Abgedeckt |
| `logs`-Verzeichnis wächst nicht unbegrenzt; Retention auch bei mehreren Rollierungen pro Tag nachvollziehbar | Beibehaltung `retainedFileCountLimit: 14` mit harter Obergrenze ca. 1,4 GiB; quelltextseitig verifiziertes Serilog-7.0.0-Verhalten (Sequenzdateien zählen einzeln); transparente Doku der Konsequenz bei Lastspitzen (Designentscheidung, Programmablauf Schritt 4–5, Scope-Ausschluss 1, Umsetzungsschritt 6) | Kleiner Test-Retentionwert im Rollierungs-/Retentionstest; implementierungsbegleitende Verifizierung gegen die tatsächlich eingesetzte Paketversion (Akzeptanzszenario 2) | Abgedeckt |
| Dokumentation oder Konfiguration beschreibt, wie detaillierte EF-Core-Command-Logs temporär aktiviert werden können | Umgebungsvariable `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING` (nur exakt `1` aktiviert), dokumentiert in `docs/help/stabilitaet/troubleshooting.md` (Designentscheidung, Programmablauf „Temporäre Aktivierung", Umsetzungsschritte 1, 6) | `IsEfCoreCommandLoggingEnabled_OnlyExactValueOneActivates` (inkl. Verdrahtung Variable → Fabrikparameter) plus Positivteil des Override-Tests; dokumentierte manuelle Anleitung (Akzeptanzszenario 4) | Abgedeckt |

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Alle Akzeptanzkriterien (systemseitiges Logging-Verhalten, keine UI) | Keine neuen FlaUI-/WPF-E2E-Tests | Nicht erforderlich mit Begründung — die Anforderung betrifft keinen über UI oder Nutzeraktion erreichbaren Benutzerfluss; es gibt ausdrücklich keine UI-Änderung. Der Ablauf beginnt beim Prozessstart im Serilog-File-Sink; der Nachweis erfolgt über reale Datei-Sink-Tests gegen temporäre Verzeichnisse mit derselben produktiven Konfigurationsfabrik. Die Begründung ist nachvollziehbar und im Plan explizit dokumentiert (Abschnitt „E2E-Tests (primärer Funktionsnachweis)"). |
| Startup-Logdiagnose der E2E-Infrastruktur nach Größenrollierung (`AppStartupLogInspector`) | `GetNewEntries_WithSizeRolledSequenceFile_SelectsNewestFile` in `AppStartupLogInspectorTests` | Abgedeckt (Regressionstest auf Hilfsklassen-Ebene, siehe Akzeptanzszenario 5) |
| Temporäre EF-Diagnose durch Supporter (menschlicher Auslöser ohne UI) | Kein UI-E2E möglich/nötig — Auslöser ist eine Prozess-Umgebungsvariable, kein UI-Element | Nicht erforderlich mit Begründung — der Auslöser liegt außerhalb der UI; Verdrahtung und Wirkung sind automatisiert auf Konfigurationsebene nachgewiesen, die Anwendung durch den Anwender in der Hilfe dokumentiert |

## Hinweise

- **Console-Sink-Nebenwirkung:** Der loggerweite `MinimumLevel.Override` entfernt EF-Command-`Information`-Meldungen auch aus dem Console-Sink. Das ist in den Seiteneffekten transparent benannt und begründet und steht nicht im Widerspruch zum Scope-Ausschluss „kein Eingriff in andere Sinks", da der Ausschluss sich auf strukturelle Änderungen bezieht und die Anforderung selbst einen `MinimumLevel.Override` fordert (der in Serilog zwangsläufig loggerweit wirkt). Bei der Umsetzung kann dieser Punkt dem Auftraggeber dennoch kurz zur Kenntnisnahme vorgelegt werden.
- **Produktiv-Defaults:** Die neuen Tests nutzen bewusst kleine Testparameter. Eine kleine ergänzende Assertion, dass die produktiven Konstanten tatsächlich `100 MiB` / `14` betragen bzw. der parameterlose Fabrikaufruf diese verwendet, würde die Verdrahtung Produktivpfad ↔ Testpfad zusätzlich absichern — ist aber keine Lücke, da die Konstanten untrennbar Teil derselben Fabrik sind.
- **Offene Frage „weitere gesprächige Kategorien"** aus der requirement.md wird im Plan nicht explizit beantwortet. Da sie kein Akzeptanzkriterium ist und die Anforderung den engen Override ausdrücklich bevorzugt, ist das nicht blockierend; eine kurze Stichprobe des Logaufkommens während der Umsetzung (z. B. anhand der vorhandenen produktiven Logdatei) wäre eine sinnvolle Optionalprüfung.
- **Schrittnummerierung 4a** ist kosmetisch unüblich, aber inhaltlich eindeutig und nicht lückenhaft.
- Die offene Frage zum Datum des Beobachtungsfalls (`01.12.2025` vs. `01.12.2026`) wird im Plan explizit als nicht blockierender historischer Kontext behandelt — angemessen.

## Geprüfte Planbestandteile (Stichproben der Vollständigkeitsprüfung)

- **Scope-Klärung:** vollständig gefüllt (Verarbeitungseinheit, auslösende Ereignisse, erwartete Wirkung, Umgang mit fehlenden Objekten — inkl. fehlendem `logs`-Verzeichnis, fehlender Logdatei und ungültiger Umgebungsvariable).
- **Scope-Ausschluss 1** (keine Kalendertage-Garantie): trägt Status „bestätigt" und eine nachvollziehbare Begründung inkl. Verweis auf die dokumentierte Konsequenz.
- **Akzeptanzszenarien:** 6 Szenarien vorhanden; Szenario 1 ist ein vollständiger Happy Path vom Systemauslöser bis zur sichtbaren Wirkung; Ausgangszustände benennen auch den Fall fehlender/noch nicht existierender Objekte (Szenarien 1, 2, 6).
- **Querschnitt:** `inventory/querschnitt.md` existiert nicht (in inventory.md begründet: zentrale Konfiguration an genau einer Stelle) — keine Querschnittsliste erforderlich.
- **Betroffene bestehende Tests:** vollständig geprüft und begründet als „keine" (`AppTests` nutzen eigenen In-Memory-Sink; `AppStartupLogInspectorTests` werden erweitert statt angepasst) — deckt sich mit der Bestandsaufnahme.
- **Fixtures/Hilfsmethoden:** `CreateTempLogDirectory`, `WriteMicrosoftLoggerEvents`, `ReadAllLogFiles` benannt; `InternalsVisibleTo` für `Softwareschmiede.Tests` als bereits vorhanden verifiziert (kein versteckter Nachrüstschritt).
- **Negative/Edge-Cases:** ungültige Umgebungsvariablenwerte (`0`, `true`, `2`, leer), fehlendes Verzeichnis, Retention-Löschung ältester Dateien, Prozessweitheit der Umgebungsvariable (serielle Ausführung, `finally`-Wiederherstellung) — alle adressiert.
- **Wartesituationen/Asynchrones:** nicht relevant (keine asynchronen Nutzerflüsse; Sink-interne Rollierung ist synchrones Systemverhalten und im Programmablauf beschrieben).
- **Berechtigungs-/Sichtbarkeitsregeln:** nicht Gegenstand der Anforderung.
- **Seiteneffekte/Risiken:** Diagnoseweg-Verlust, Retention-Zeitraum bei Lastspitzen, `_NNN`-Dateinamen, Console-Sink, Testlaufzeit, bekannter instabiler Test (`PseudoConsoleSessionTests.RebuildBufferFromReplay_SetsBufferstateReStore`), keine neue Drittanbieter-Abhängigkeit — vollständig benannt.
