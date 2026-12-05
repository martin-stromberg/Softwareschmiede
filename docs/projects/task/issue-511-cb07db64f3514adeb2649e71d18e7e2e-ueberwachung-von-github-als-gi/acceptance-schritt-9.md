# Abnahmeprüfung – Entwicklungsschritt 9

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- [x] Keine Abweichungen festgestellt.

## Hinweise

### Prüfnachweise je Akzeptanzkriterium

1. **Einmal-Bearbeitung bei Beobachtung über beide Wege (konsistente Ereignisidentifikation, nachweisbar im Test):**
   `ScmEventStoreCoexistenceTests` (src/Softwareschmiede.Tests/Application/Services/ScmEventStoreCoexistenceTests.cs) beweist beide Einfügereihenfolgen (Push zuerst / Pull zuerst — je genau 1 Kernereignis), kein falsches Dedup bei verschiedenen Inhalten sowie die Schlüsselkonsistenz der schlüsseltragenden Felder beider Erzeuger (`EventKey_WebhookAndPullConstruction_ShouldBeIdentical_ForSameCreationEvent`). Eindeutiger Index auf `ScmIncomingEvent.EventKey` als authoritative Grenze; beide Wege laufen durch dieselbe `AcceptBatchCoreAsync`-Dedup-Prüfung (src/Softwareschmiede/Application/Services/ScmEventStore.cs). Kriterium erfüllt.

2. **Modusauswahl in den Einstellungen, persistent, wirksam auf die Beobachtungswege:**
   Persistenz als int-Enum über `AppSettingService` (`scm.observation.mode`, Standard `InboxPull`, ungültige Werte fallen konservativ auf `InboxPull` zurück; src/Softwareschmiede/Application/Services/AppSettingService.cs). ComboBox in Einstellungen → Automatisierung → Remote-Übersicht (src/Softwareschmiede.App/Views/SettingsView.xaml, `ScmObservationMode`), Laden/Speichern in `SettingsViewModel` verdrahtet. Wirksamkeit: `ScmEventMonitoringService.RunOnceAsync` wertet `IsInboxPullReplacedAsync` pro Plugin und pro Zyklus live aus und überspringt für GitHub dann alle drei Beobachtungswege (verknüpfte Referenzen, repository-weite Enumeration, Notifications-Inbox). E2E-Persistenznachweis über Speichern + Neuöffnen in beide Richtungen in `E2E_RemoteStatusSettings` (OsInterface-Lane, laut test-results.md grün; gehört nicht zur regulären Lane). Kriterium erfüllt.

3. **Abschaltung nur bei bestätigter Einrichtung, sonst Hinweis:**
   `ScmObservationModeService.IsInboxPullReplacedAsync` (src/Softwareschmiede/Application/Services/ScmObservationModeService.cs) liefert nur dann `true`, wenn (a) Provider-Präfix exakt `Softwareschmiede.GitHub`, (b) Modus `GitHubApp` gewählt und (c) `IGitHubAppAdminService.GetStatusAsync` erfolgreich `IsComplete` bestätigt — also genau die Planvorgabe (Status-Endpunkt aus Schritt 1, abrufbar wie in Schritt 2). Die Bestätigung ist global/serverweit (nicht pro App-Instanz) — das entspricht der Planformulierung „vollständige Anbindungsdaten laut Status-Endpunkt"; eine instanz- oder repositorybezogene Bestätigung fordert der Plan nicht. Alle Negativfälle durch `ScmObservationModeServiceTests` belegt (unvollständig, keine Anbindung, Server nicht erreichbar, InboxPull-Modus, anderer Provider). UI warnt laienverständlich („noch nicht bestätigt … bleibt … aktiv", ErrorBrush-Markierung) statt blind abzuschalten. Kriterium erfüllt.

4. **Kein Ereignisverlust im neuen Modus — am Code durchgespielt:**
   - *Umschalten während laufender Instanz:* Die Entscheidung ist zyklisch (kein Start-Cache); der nächste Überwachungszyklus greift die neue Persistenz auf. Bis zur ersten bestätigten Abschaltung läuft der Pull weiter; der Push-Weg (`ScmWorkOrderPullService`) läuft seit Schritt 7 modusunabhängig parallel — es gibt zu keinem Zeitpunkt eine Lücke, in der keiner der beiden Wege aktiv ist.
   - *App-Start mit Modus „GitHub-App", Server nicht erreichbar:* `GetStatusAsync` liefert Fehler-Resultat → konservativ `false` → Pull bleibt aktiv; zugleich kann der Push-Weg ohne erreichbaren Server ohnehin nichts abholen, der Pull trägt allein. Sobald der Server wieder erreichbar und die Einrichtung vollständig ist, ruht der Pull von selbst; bei nachträglich entfernter Einrichtung oder Serverausfall reaktiviert er sich ebenfalls selbst. Kein Szenario ohne mindestens einen aktiven oder selbst reaktivierenden Weg gefunden.
   Kriterium erfüllt.

5. **Keyword-basierte Auslösung in beiden Modi unverändert:**
   Das Gating sitzt ausschließlich an der Beobachtungsquelle (Plugin-Schleife des Monitors); Trigger-/Verzögerungskeyword-Validierung im Ereigniskern (`ScmEventValidationService`) ist unangetastet — im Diff kein Eingriff in den Triggerpfad. Volle Regression der regulären Lane grün. Kriterium erfüllt.

6. **Dokumentierte Übergangs-/Führungsregel:**
   `docs/help/plugins/github-ereignisse/ablauf-technisch.md` (neuer Abschnitt 1a: „zuerst gewinnt", kein Führungsweg, Unique-Index als Grenze, Zeilenenden-Entscheidung, Moduslogik), `ablauf-anwender.md`, `docs/help/einstellungen/remote-uebersicht.md`, README, RELEASE_NOTES, changes.log sowie die Schritt-Dokumentation unter `docs/features/task/...-schritt-9-koexistenz-modusauswahl/documentation.md`. Kriterium erfüllt.

### Vertiefte Prüfpunkte

- **Nur GitHub betroffen:** Der Präfixvergleich ist die erste Bedingung vor allen weiteren; `IsInboxPullReplacedAsync_OtherProvider_NeverReplaces` belegt, dass BitBucket u. a. auch bei gewähltem GitHub-App-Modus nie ersetzt werden. Im Monitor wird das Gating pro Plugin ausgewertet, nicht global.
- **Rennfall „zuerst gewinnt":** SQLite-Fehler 19 wird in `AcceptPushedObservationAsync` über die gesamte InnerException-Kette erkannt; anschließend wird der ChangeTracker geleert und fachlich geprüft, ob der eigene `EventKey` tatsächlich vorhanden ist — nur dann gilt dedupliziert, sonst wird rethrow geworfen (kein verschluckter Fehler; Fehlercode 19 deckt zwar breiter auch FK/CHECK ab, die Nachprüfung verhindert Fehlklassifikation). Da SQLite Schreibzugriffe serialisiert, ist die Gewinner-Zeile bei einer Unique-Verletzung zwingend bereits sichtbar — die Auflösung ist korrekt. Test `Coexistence_ConcurrentPushSameEventKey_ShouldNeverDuplicateNorFail` (10 Rennlauf-Iterationen auf getrennten Kontexten, echte Datei-Datenbank): nie Duplikat, nie Fehler, Verlierer erhält die bestehende Id. Beide Reihenfolgen zusätzlich sequenziell belegt. Kein Datenverlust erkennbar.
- **Zeilenenden-Entscheidung:** Fachlich korrekt begründet — beide Wege hashen denselben bei GitHub einmal gespeicherten Text durch dieselbe Funktion (`ScmEventObservation.BodyHash`, SHA-256/UTF-8); GitHub serialisiert auf Webhook- und API-Kanal denselben Rohtext. Das dokumentierte Restrisiko (abweichende Kanal-Serialisierung → höchstens ein zweites fachlich gleiches Ereignis, kein Verlust) ist konservativ und akzeptabel; als Entscheidung im Test `BodyHash_DifferingLineEndings_ShouldDiffer_DocumentedDecision` festgehalten.
- **MakeTopmost-Testinfrastruktur:** Wirkt ausschließlich auf das Hauptfenster des testeigenen App-Prozesses (`WpfTestBase.WaitOnRealMainwindow`, src/Softwareschmiede.Tests/E2E/ProcessWindowEnumeration.cs) und endet mit dem Schließen der Testanwendung am Testende. Echte Fehler werden nicht maskiert: Die Z-Order-Anhebung betrifft nur die Konkurrenz mit *fremden* Desktop-Fenstern (in der realen Nutzung kann der Anwender das Fenster selbst in den Vordergrund holen — der Test kann das wegen der Foreground-Sperre nicht); innerhalb des Testfensters bleiben FlaUI-Sichtbarkeits- und Klickprüfungen unverändert wirksam, verdeckte oder überlappende Elemente desselben Fensters würden weiterhin fehlschlagen.
- **Scope:** Alle 36 geänderten Dateien gehören zu Schritt 9 (Moduslogik, Gating, Dedup-Härtung, Settings-UI, Tests, Testinfrastruktur-Robustheit, Doku); kein Scope-Überschuss. StatusServer unverändert (plangemäß nur Nutzung des Status-Endpunkts).

### Testnachweise (selbst ausgeführt, synchron)

- `dotnet build Softwareschmiede.slnx`: erfolgreich, **0 Warnungen, 0 Fehler**.
- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` (volle reguläre Lane): **Bestanden — 3210 erfolgreich, 0 fehlgeschlagen, 3 übersprungen (gesamt 3213), Dauer 3 m 52 s**. Deckt sich exakt mit den in `test-results.md` dokumentierten Zahlen.
- E2E-/OsInterface-Lane (u. a. `E2E_RemoteStatusSettings` mit Modusauswahl-Persistenz und Warnhinweis) nicht erneut ausgeführt — gehört nicht zur regulären Lane; Nachweis in `test-results.md` dokumentiert (grün, inkl. Screenshot-Artefakt).
