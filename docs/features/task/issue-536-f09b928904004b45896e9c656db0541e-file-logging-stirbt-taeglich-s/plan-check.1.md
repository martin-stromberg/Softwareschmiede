# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan lückenhaft

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Logging läuft über das Datei-Größenlimit hinaus weiter; rollierte Datei statt stiller Logstopp | `rollOnFileSizeLimit: true` + `fileSizeLimitBytes: 100 MiB` in `AppLoggingConfiguration` (Designentscheidungen, Programmablauf „Größenbedingte Rollierung", Umsetzungsschritte 1–2) | `FileSink_WithSmallSizeLimit_RollsMultipleTimesAndAppliesRetention` mit kleinem Test-Limit; Akzeptanzszenario 1 | Abgedeckt |
| Verhalten mit kleinem, testweise gesetztem Größenlimit reproduzierbar und durch automatisierten oder dokumentierten manuellen Test nachgewiesen | Interne übersteuerbare Größen-/Retentionsparameter der Fabrik (Designentscheidung „Interne Testbarkeit der Grenzwerte") | Derselbe Test mit kleinem `fileSizeLimitBytes` in temporärem Verzeichnis | Abgedeckt |
| EF-Core-`Executed DbCommand`-Meldungen erscheinen im Standard-Log nicht mehr auf `Information` | Enger `MinimumLevel.Override` für `Microsoft.EntityFrameworkCore.Database.Command` auf `Warning` | Negativteil von `EfCoreCommandOverride_DefaultFiltersInformationButDiagnosticActivationAllowsIt`; Akzeptanzszenario 3 | Abgedeckt |
| EF-Core-Warnungen und -Fehler bleiben sichtbar | Override lässt ab `Warning` passieren | Test prüft explizit `Warning`-Sichtbarkeit; `Error` liegt oberhalb von `Warning` und ist damit implizit mitabgedeckt (siehe Hinweise) | Abgedeckt |
| `logs`-Verzeichnis wächst nicht unbegrenzt; Retention auch bei mehreren Rollierungen pro Tag nachvollziehbar | `retainedFileCountLimit: 14` beibehalten; Serilog-7.0.0-Retentionsverhalten quelltextseitig verifiziert; harte Obergrenze ca. 1,4 GiB | Retentionsanteil des Rollierungstests mit testweisem Retentionwert und mehreren Sequenzdateien desselben Tages; Akzeptanzszenario 2 | Abgedeckt |
| Dokumentation oder Konfiguration beschreibt, wie detaillierte EF-Core-Command-Logs temporär aktiviert werden können | Umgebungsvariable `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1`; Dokumentation in `docs/help/stabilitaet/troubleshooting.md` (Umsetzungsschritt 6) | Positivteil des Override-Tests — jedoch nur über den internen Fabrikparameter, **nicht** über die tatsächliche Auswertung der Umgebungsvariablen (siehe Lücke unten) | Lücke |

## Fehlende oder unvollständige Testanforderungen

- [ ] Kein Test für `AppLoggingConfiguration.IsEfCoreCommandLoggingEnabled()`: Die Auswertung der Umgebungsvariablen `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING` (nur exakt `1` aktiviert; nicht gesetzt, leer oder andere Werte = deaktiviert) ist der einzige nutzerseitige Aktivierungsmechanismus für die EF-Command-Diagnose (Akzeptanzkriterium „Dokumentation/Konfiguration zur temporären Aktivierung", Akzeptanzszenario 4, Validierungsregel in `plan.md`). Die geplanten Tests prüfen ausschließlich den internen Fabrikparameter; die Verdrahtung Umgebungsvariable → Fabrikparameter bleibt ungetestet. Ein einfacher Test, der die Variable prozessweit setzt/löscht und das Ergebnis der Auswertung bzw. die resultierende Konfiguration prüft, fehlt in der Testtabelle.

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Kein UI-Benutzerfluss — reine System-/Infrastrukturänderung am File-Sink ohne jede UI- oder Nutzerinteraktion in der Anwendung | Keine neuen FlaUI-/WPF-E2E-Tests; Begründung im Plan-Abschnitt „E2E-Tests": kein über UI erreichbarer Fluss, sichtbares Fenster würde Rollierung/Retention nicht zusätzlich beweisen; primärer Nachweis über reale Datei-Sink-Tests mit der produktiven Fabrik, ergänzt durch Regressionstest der E2E-Hilfsklasse | Nicht erforderlich mit nachvollziehbarer Begründung |
| Startup-Logdiagnose der bestehenden E2E-Infrastruktur bei sequenznummerierten Dateien | `GetNewEntries_WithSizeRolledSequenceFile_SelectsNewestFile` in `AppStartupLogInspectorTests` | Abgedeckt |

## Fehlende oder unvollständige Planbestandteile

- [ ] Der Abschnitt `Scope-Ausschlüsse` erklärt pauschal „Keine Scope-Ausschlüsse", obwohl der Plan die bisher dokumentierte und damit naheliegende Nutzererwartung „täglich rollierend, 14 Tage Aufbewahrung" (so in `docs/help/stabilitaet/architektur.md` und `troubleshooting.md` dokumentiert) faktisch einschränkt: Da `retainedFileCountLimit` einzelne Dateien statt Tage zählt, können bei hoher Last alle 14 Dateien an ein bis zwei Tagen entstehen — der kalenderzeitliche Rückblick kann dann deutlich kürzer als 14 Tage ausfallen. Der Plan benennt dies zwar als Risiko mit Begründung, führt es aber nicht als Scope-Ausschluss mit Status (`offen`/`bestätigt`). Die Einschränkung samt Status und Begründung ist in den Scope-Ausschlüssen zu dokumentieren.

## Hinweise

- Der EF-Override-Test prüft explizit nur die Sichtbarkeit von `Warning`; eine zusätzliche `Error`-Assertion wäre angesichts des wörtlichen Akzeptanzkriteriums „Warnungen und Fehler" eine billige, lohnende Ergänzung, ist aber wegen der Level-Hierarchie (`Error` > `Warning`) nicht als Lücke gewertet.
- Akzeptanzszenario 4 beschreibt den manuellen End-to-End-Weg (Variable setzen → starten → entfernen → neu starten); der automatisierte Nachweis beschränkt sich auf den Fabrikparameter. Nach Ergänzung des oben genannten Umgebungsvariablen-Tests ist diese Aufteilung ausreichend.
- Die behauptete Voraussetzung `InternalsVisibleTo` für `Softwareschmiede.Tests` in `Softwareschmiede.App.csproj` sollte bei Umsetzungsbeginn kurz verifiziert werden; falls sie fehlt, ist sie als eigener Mini-Schritt nachzuziehen.
- Scope-Klärung (Verarbeitungseinheit, auslösende Ereignisse, erwartete Wirkung, Umgang mit fehlenden Objekten) ist vollständig gefüllt; Akzeptanzszenarien enthalten einen vollständigen Happy Path (Szenario 1) und benennen Ausgangszustände inklusive fehlender Verzeichnisse/Dateien. `inventory/querschnitt.md` existiert nicht, daher keine Querschnittsliste erforderlich. Betroffene bestehende Tests („keine") sind plausibel begründet.
