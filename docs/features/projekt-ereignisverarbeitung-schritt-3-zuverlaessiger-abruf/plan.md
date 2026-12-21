# Umsetzungsplan — Schritt 3: Zuverlässiger Abruf und ehrliche Aktivierung

Erstellt: 2026-12-22. Eingaben: `requirement.md`, `inventory.md` + Detaildokumente, Projektplan Schritt 3, Issue #586.

## Scope-Klärung

**Verarbeitungseinheit:** Clientseitig (WPF, `src/Softwareschmiede`). Keine Serveränderung — die Fehlersemantik des gemergten Schritts 2 ist die verbindliche Grundlage.

**Auslösende Ereignisse und Wirkung:**
1. Aktivierung/Moduswechsel → Gate prüft jetzt auch die End-to-End-Abholfähigkeit (Probe-Abruf) → Verweigerung mit konkretem, behebbarem Grund statt falscher Erfolgsmeldung.
2. Periodischer Pull-Takt (60 s) → permanente Ablehnungen werden klassifiziert, mit Ursache + Handlungsanleitung gemeldet und in eskalierten Abständen statt im Minutentakt wiederholt; transiente Fehler bleiben im Minutentakt mit ehrlicher „nicht erreichbar"-Meldung.
3. Erfolgreicher Pull nach Störung → Fehlerzustand heilt sichtbar, Eskalation wird zurückgesetzt.

**Umgang mit noch nicht vorhandenen Objekten:** Keine neuen persistierten Entitäten/Felder — der Laufzeitstatus ist bewusst flüchtig, die Eskalation ein flüchtiger Prozesszustand (ein App-Neustart beginnt die Eskalation von vorn; der erste Takt liefert sofort die erneute Diagnose). Keine Backup-/Migrationswirkung.

### Scope-Ausschlüsse

| Ausschluss | Begründung | Status |
|------------|-----------|--------|
| Klassischer Pull-Dienst (`ScmWorkOrderPullService`) behält die pauschale Klassifizierung | Anforderung betrifft ausschließlich den smarten Pfad; wird als auftragsfremder Befund gemeldet | bestätigt durch Auftragsvorgabe des Hauptagenten 2026-12-22 (Schritt-3-Scope „clientseitig, smarter Pfad") |
| Keine Zwei-Token-Cliententwicklung und keine Selbstprovisionierung in diesem Lauf | AK4-Produktentscheidungen werden eskaliert (siehe Offene Punkte); implementiert wird der unter allen Optionen gültige Kern | bestätigt durch Auftragsvorgabe des Hauptagenten 2026-12-22 |
| Keine Warnungs-Modus-UI (Gate kennt nur Erlaubt/Verweigert) | Ein warnendes „Aktivierung trotz ungeprüfter Abholfähigkeit" erforderte UI-Erweiterung; die ehrliche Verweigerung mit späterer Wiederholung erfüllt AK1 vollständig | bestätigt durch Auftragsvorgabe (AK1: „fehlschlagen **oder** warnen") |
| Externe Verifikation (AK6) | Produktive Testinstallation/Server — außerhalb dieser Sandbox; Registrierung in `pending-verification.md` | bestätigt durch Auftragsvorgabe 2026-12-22 |

## Offene Punkte

Die folgenden **Produktentscheidungen (AK4)** sind im Issue #586 ausdrücklich offen und im Projektplan nicht vorab entschieden. Sie werden gemäß Auftragsvorgabe **nicht eigenmächtig entschieden**, sondern im Abschlussbericht mit konkreten Optionen (Analyse in `inventory/token-fakten-ak4.md`) an den Anwender eskaliert:

1. **Token-Doppelnutzung:** Soll das eine Bestands-Relay-Token auf `SmartOrchestration` umgehängt werden (Push läuft codeverifiziert weiter, aber der klassische Pull-Pfad wäre mit diesem Token tot — Fail-closed-Symmetrie), oder soll eine Zwei-Token-Konfiguration eingeführt werden?
2. **Koexistenz:** Soll der Client eine zweite Credential-Zielstelle (Smart-Pull-Token zusätzlich zum Classic-/Push-Token) erhalten — Optionen 1/2/3 in der Faktendatei?
3. **Provisionierung:** Manueller Pfad (Server-Administration) als verbindliche Einrichtung, oder perspektivisch Selbstprovisionierung per noch zu schaffender Admin-API (erfordert Serveränderung, außerhalb Schritt 3)?
4. **Bestandsinstallationen:** Genügt die automatische Laufzeitdiagnose (AK2/AK3 erfasst funktionslose Bestandsinstallationen ohne Zusatz), oder ist eine einmalige proaktive Migrationsführung beim Update gewünscht?

**Vorgehen:** Die Implementierung von AK1–AK3 und des entscheidungsunabhängigen AK5-Teilnachweises ist von diesen Entscheidungen unabhängig und wird jetzt durchgeführt; die Handlungsanleitungen beschreiben den unter allen Optionen gültigen manuellen Pfad (Consumer-Art des Tokens in der Server-Administration auf „Smarte Orchestrierung" umstellen — seit Schritt 2 nachträglich änderbar — oder neuen Token dieser Art erstellen und in den Einstellungen hinterlegen). Die Eskalation ist Teil des Abschlussberichts.

## Arbeitspakete

### AP1 — Zentrale Fehlerklassifizierung (AK2/AK3-Grundlage)

Neue interne statische Klassifizierung in `src/Softwareschmiede/Application/Services/` (z. B. `ScmWorkOrderPullErrorClassification`):

- **Permanent:** `ScmWorkOrderPullApiException` mit HTTP 400, 401 oder 403 — heilt niemals durch schnelle Wiederholung (Consumer-Art-Konflikt, ungültiges/widerrufenes Token, Client-Vertragsfehler).
- **Transient:** `HttpRequestException`, `TaskCanceledException` (nicht der eigene Abbruch), `ScmWorkOrderPullApiException` mit 5xx oder sonstigen Statuscodes.
- `HttpStatusCode.NotFound` bleibt wie bisher einzelauftragsbezogen vorab gefiltert und gelangt nicht in die Klassifizierung.

### AP2 — Probe-Abruf-Dienst (AK1)

Neuer Dienst `SmartOrchestrationPullProbe` (Application-Schicht, DI-registriert): löst dieselbe Verbindungskonfiguration wie der Pull-Dienst auf (Remote-Status aktiviert, URL, Relay-Token, `RemoteStatusUrlParser.TryCreateScmWorkOrderApiBaseUrl`) und führt `GetPendingAsync` mit `maxCount=1` und deklarierter Art `SmartOrchestration` aus. Ergebnis als typisiertes Result:

- `Success` — Abruf protokollkompatibel möglich (Protokollversion wird wie im Pull-Dienst geprüft; abweichende Version gilt als permanenter Befund mit eigener Ursache).
- `NotConfigured` — Verbindung nicht vollständig konfiguriert (kein Token, keine URL, deaktiviert, ungültige URL).
- `PermanentFailure` — klassifiziert permanente Ablehnung inkl. Server-Fehlerdetail (geheimnisfrei).
- `TransientFailure` — Server derzeit nicht erreichbar/5xx: Probe nicht schlüssig.

Der Probe-Abruf ist lesend und seitenefektfrei (kein Claim).

### AP3 — Gate-Integration (AK1)

`ScmProcessingModeService.ValidateSmartActivationAsync`: nach den billigen Vorprüfungen (GitHub-App, Migration, Mehrfachzuordnungen) und **vor** der teuren Pluginprobe den Probe-Abruf ausführen (schnelle Rückmeldung, einzelner HTTP-Aufruf):

- `Success` → kein Grund.
- `NotConfigured`/`PermanentFailure` → Verweigerungsgrund mit konkreter Ursache **und Handlungsanleitung** (manueller Pfad, siehe Offene Punkte).
- `TransientFailure` → Verweigerungsgrund mit ehrlicher Erläuterung: Die Abholfähigkeit kann derzeit nicht nachgewiesen werden, weil der Server nicht erreichbar ist — später erneut versuchen. **Designentscheidung (fail-closed):** Eine Aktivierung ohne nachgewiesene Abholfähigkeit wäre exakt die #586-Lücke; ein Warn-und-trotzdem-Pfad existiert im Gate-Ergebnistyp nicht (Scope-Ausschluss).

Wichtig: Die Probe läuft nur, wenn die billigen Vorprüfungen nicht bereits verweigern — sie steht vor der Pluginprobe, weil sie um Größenordnungen billiger ist. Der `gateCancellationToken`-Abbruch wird beachtet.

### AP4 — Pull-Dienst: Klassifizierung, konkrete Meldungen, Eskalation (AK2/AK3)

`ScmSmartWorkOrderPullService`:

- Alle `IsTransientCommunicationError`-Catch-Filter werden durch die AP1-Klassifizierung ersetzt. Permanente Ablehnungen erzeugen eine ** permanente Fehlermeldung mit konkreter Ursache** (Server-Fehlerdetail aus der Exception-Message, geheimnisfrei redacted) **und Handlungsanleitung**; transiente erzeugen die „nicht erreichbar"-Meldung (verfeinert: Netzwerk/Timeout vs. Server-Fehler 5xx).
- **Eskalation (AK3):** Nach einer permanenten Ablehnung werden weitere Server-Aufrufe für eine eskalierende Wartezeit ausgesetzt — implementiert als flüchtiger Zustand im Singleton-Dienst: `_permanentFailureCount` + `_suspendedUntilUtc`. Wartezeitstaffel: 2^(n) Minuten beginnend bei 2, gekappt bei 60 Minuten (2, 4, 8, 16, 32, 60, 60, …). `RunOnceAsync` kehrt ohne Server-Aufruf zurück, solange die Sperre läuft. Die Meldung nennt den eskalierten Wiederholungsrhythmus. Erfolgreicher Abruf (oder ein Lauf ohne permanente Ablehnung) setzt die Eskalation vollständig zurück; `runtimeStatus.Clear()` heilt den sichtbaren Zustand wie bisher.
- Transiente Fehler setzen die Eskalation **nicht** zurück und zählen nicht hoch. Für die Meldung gilt die bestehende einfache Semantik: Der jeweils aktuellste Fehler bestimmt den Statustext (während der Sperre finden ohnehin keine Server-Aufrufe statt; verfällt die Sperre und ist der Server dann vorübergehend unerreichbar, ist „nicht erreichbar" die ehrliche Momentdiagnose — die permanente Ursache wird beim nächsten erreichenden Versuch erneut sichtbar).
- Die eskalierte Sperre betrifft nur Abrufe gegen den Server; der 60-s-Takt selbst läuft weiter (frühzeitige Rückkehr ohne Netzaufruf — natürlicher Mechanismus des `PeriodicBackgroundService`).

### AP5 — Koexistenz-Nachweis, entscheidungsunabhängiger Teil (AK5)

Nachweis als automatisierter Test, dass mit einem einzelnen Smart-registrierten Token **beide** Kanäle gleichzeitig funktionieren:

1. Clientseitiger Vertragstest im Stil der bestehenden `ScmSmartWorkOrderPullServiceTests` mit HTTP-Harness: derselbe Token bedient den Smart-Pull erfolgreich, während die Push-Seite token-art-agnostisch ist.
2. Serverseitiger Test in `server/Softwareschmiede.StatusServer.Tests` (bestehende Infrastruktur nutzen): Der `StatusRelayHub`/die Tokenvalidierung akzeptiert ein Smart-registriertes Token für die Push-Verbindung (art-agnostisch), und `GET /pending` mit deklarierter Art `SmartOrchestration` liefert mit demselben Token Aufträge — der Beleg, dass die #586-Falle geschlossen ist, sobald das Token korrekt registriert ist.

Dokumentiert wird, dass der vollständige AK5-Nachweis „mit der gewählten Token-Lösung" erst nach der AK4-Entscheidung abschließend geführt werden kann (Teil der Eskalation); der entscheidungsunabhängige Kern (art-agnostischer Push + Smart-Pull mit demselben Token) ist dann bereits belegt.

### AP6 — Dokumentation der Entscheidungsgrundlagen (AK4, soweit ohne Anwenderentscheidung möglich)

- `docs/projects/projekt-ereignisverarbeitung/schritt-3-entscheidungen.md`: die codeverifizierten Fakten, die Optionsbewertung, das implementierte Interimsverhalten und die ausdrücklich offenen, eskalierten Produktentscheidungen — damit die Entscheidung nachgeholt werden kann, ohne die Analyse zu wiederholen.
- Aktualisierung von `docs/projects/projekt-ereignisverarbeitung/pending-verification.md`: Bezug der Schritt-3-Zeile auf diesen Branch/diese Umsetzung; AK6 bleibt offen (extern), ergänzt um die Abhängigkeit von der AK4-Anwenderentscheidung.
- Hilfe-Dokumentation unter `docs/help/` (bestehende Struktur: einstellungen/status-webseite) um das neue Diagnose-/Eskalationsverhalten und die Handlungsanleitung ergänzen; Release Notes `docs/RELEASE_NOTES.md`; README nur falls dort der Aktivierungspfad beschrieben ist.

## Akzeptanzszenarien (überprüfbar)

**AS1 (Happy Path Aktivierung, AK1):** Konfigurierte, korrekt Smart-registrierte Verbindung → `ValidateSmartActivationAsync` führt den Probe-Abruf erfolgreich → kein zusätzlicher Verweigerungsgrund → Aktivierung wie bisher möglich.

**AS2 (#586-Originalbefund bei Aktivierung, AK1):** Token ist Classic-registriert → Probe wird mit 400 + consumerKind-Text abgelehnt → Gate verweigert die Aktivierung mit Grund, der (a) die Ursache konkret benennt (Token nicht für smarte Orchestrierung registriert) und (b) die Handlungsanleitung enthält (Consumer-Art in der Server-Administration umstellen oder Smart-Token erstellen und hinterlegen). Es gibt kein „erfolgreich aktiviert".

**AS3 (Server nicht erreichbar bei Aktivierung, AK1):** Probe scheitert transient → Gate verweigert mit von AS2 unterscheidbarem Grund (Nachweis derzeit nicht möglich, später erneut versuchen).

**AS4 (Laufzeit: permanente Ablehnung, AK2+AK3):** Aktivierter smarter Modus, Server lehnt pending mit 400/consumerKind ab → Laufzeitstatus zeigt „dauerhaft abgelehnt" mit konkreter Server-Ursache und Handlungsanleitung; Server-Aufrufe erfolgen **nicht** im Minutentakt, sondern eskaliert (2→4→8→…→max. 60 min); die Meldung bleibt ohne Flattern stehen (Deduplikation).

**AS5 (Laufzeit: transiente Störung, AK2):** Netzwerkfehler/5xx → Laufzeitstatus meldet „Server nicht erreichbar" (transient), Wiederholung weiter im Minutentakt; nach erfolgreicher Erreichbarkeit heilt der Zustand sichtbar (Clear).

**AS6 (Heilung nach Eskalation, AK3):** Nach permanenter Ablehnung + eskalierter Sperre wird der Token serverseitig korrekt registriert → der nächste (eskaliertermaßen verzögerte) Abruf gelingt → Fehlerzustand gelöscht, Eskalation zurückgesetzt, normale Minuten-Takt-Verarbeitung läuft wieder.

**AS7 (Koexistenz, AK5):** Tests belegen: dasselbe Smart-registrierte Token bedient den Push-Pfad (art-agnostisch) und den Smart-Pull gleichzeitig.

**Wiederaufnahmewege:** App-Neustart setzt die flüchtige Eskalation zurück — der erste Pull-Takt stellt die Diagnose sofort wieder her (gewollt: nach Neustart ist ein sofortiger Probe-Versuch sinnvoll, z. B. weil der Anwender die Konfiguration zwischenzeitlich korrigiert haben kann). Warte-/Async-Situationen: Der Probe-Abruf im Gate respektiert das bestehende Gate-Abbruchtoken.

## Testplan

- **Unit/Integration (`src/Softwareschmiede.Tests`):**
  - `ScmSmartWorkOrderPullServiceTests` erweitern um AS4/AS5/AS6 (HTTP-Harness skriptiert 400-mit-consumerKind-Text, 401, 5xx, Netzwerkfehler; `FakeTimeProvider` für die Eskalationsstaffel; Zählen der tatsächlichen HTTP-Aufrufe im Harness als Nachweis „nicht im Minutentakt").
  - Neue Tests für `SmartOrchestrationPullProbe` (alle vier Ausgänge inkl. Protokollversion-Mismatch).
  - `ScmProcessingModeServiceTests` erweitern um AS1/AS2/AS3 (Probe-Double; Verweigerungsgründe enthalten Ursache + Handlungsanleitung bzw. transiente Variante; Probe startet nicht, wenn Vorprüfungen bereits verweigern).
  - Klassifizierungs-Unit-Tests (AP1) für die Statuscode-Matrix.
- **Server-Tests (`server/Softwareschmiede.StatusServer.Tests`):** Koexistenz-Test AS7 — soweit die dortige Infrastruktur einen Hub-/Token-Lebenszyklus-Test zulässt; alternativ Vertragstest auf `RelayTokenValidator`-Ebene plus dokumentierter Hub-Codebeleg.
- **E2E/UI:** Keine neue Oberfläche — der bestehende Anzeigepfad des Laufzeitstatus in den Einstellungen übernimmt die neuen Texte automatisch (kein neuer Benutzerfluss; die Texte sind im bestehenden, bereits E2E-abgedeckten Statuselement sichtbar). Eine reale End-to-End-Abnahme gegen den produktiven Server ist AK6 — extern, nicht in dieser Sandbox durchführbar, wird als `Nicht durchführbar` mit Begründung in `test-results.md` dokumentiert und über `pending-verification.md` nachgeführt.
- **Format/Build:** `dotnet format Softwareschmiede.slnx --verify-no-changes` sauber; voller Build vor den Tests; stabile Testlane `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` synchron; Server-Tests `dotnet test server/Softwareschmiede.StatusServer.Tests` (falls vorhanden/betroffen).

## Querschnittsliste (repoweite Verwendungsstellen des geänderten Musters)

- Alle `IsTransientCommunicationError`-Catch-Filter im smarten Dienst: `ScmSmartWorkOrderPullService.cs` Zeilen 99, 162, 186, 222 + Definition 234-235.
- Alle `ReportError`-Festtexte im smarten Dienst: Zeilen 56-59, 102-104, 112-114, 165-167, 191-193, 225-227.
- Gate-Aufrufer: `SettingsViewModel` (Zeile ~1760, `ChangeModeAsync`) — keine UI-Änderung, aber Verhalten: Aktivierung kann jetzt zusätzlich verweigert werden; die bestehende Gründe-Anzeige übernimmt die neuen Gründe automatisch.
- `ScmWorkOrderPullClient` wird zusätzlich vom Probe-Dienst verwendet — der Client selbst bleibt unverändert.
- Der klassische `ScmWorkOrderPullService` nutzt ein eigenes, gleichnamiges Klassifizierungsmuster (Zeilen 269-270) — absichtlich **nicht** geändert (Scope-Ausschluss, auftragsfremder Befund).

## Nachtrag 2026-12-22 — Anwenderentscheidungen zum Zwei-Token-Modell (AP7)

Die unter „Offene Punkte" eskalierten Produktentscheidungen wurden am 2026-12-22 durch den Anwender verbindlich getroffen:

1. **Token-Lösung: Zwei Tokens mit sauberer Trennung (Option 2).** Das Classic-/Haupttoken bedient Push und klassischen Pull; ein zusätzliches, eigenes Smart-Token dient ausschließlich dem Orchestrierungs-Pull (Aktivierungsprobe und Laufzeit-Abruf). Beide Modi müssen jederzeit verlustfrei wechselbar sein — ohne Umhängen der serverseitigen Token-Registrierung. Die Ein-Token-Fallback-Option 3 wurde ausdrücklich nicht gewählt: Es gibt keinen stillen Fallback auf das Haupttoken.
2. **Provisionierung: manuell über die Server-Administration** (bereits implementiert und dokumentiert) — es wird keine Selbstprovisionierungs-API gebaut.
3. **Bestandsinstallationen: die automatische Laufzeitdiagnose genügt** — keine proaktive Migrationsführung beim Update.

### AP7 — Zwei-Token-Auflösung, Einstellungs-UI und erweiterte Diagnose (umgesetzt 2026-12-22)

- **Zentrale Auflösungslogik:** `RelayTokenCredentialResolution` (Application-Schicht) ist die einzige Stelle der Zuordnung: `ResolveMainToken` (Push, klassischer Pull, Admin-API) vs. `ResolveSmartOrchestrationToken` (smarter Pull inkl. Probe). Neues Credential-Ziel `AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget`; alle produktiven Verbraucher beziehen ihr Token ausschließlich über diese Auflösung.
- **Probe und Laufzeit-Pull** verwenden das Smart-Token. Ein fehlendes Smart-Token ist eine eigene, von der Netzkonfiguration unterscheidbare ehrliche Diagnose mit dem manuellen Provisionierungspfad (Token der Consumer-Art „Smarte Orchestrierung" in der Server-Administration erzeugen/umstellen und im Einstellungsfeld hinterlegen) — sowohl in der Probe (`NotConfigured`) als auch im Laufzeitstatus. Die permanenten Diagnosen (400 consumerKind, 401/403) verweisen jetzt auf das Smart-Token-Feld und benennen die Unberührtheit des Haupttokens.
- **Aktivierung ohne Smart-Token:** wird ehrlich verweigert — die Probe meldet `NotConfigured` mit der fehlenden Hinterlegung als konkreter Ursache samt Handlungsanleitung; das Gate ergänzt den Einrichtungspfad. Kein Aktivieren auf Verdacht.
- **Einstellungs-UI:** Neues Feld „Token für die smarte Orchestrierung" im Remote-Übersichts-Abschnitt — exakt nach dem Persistenzmuster des Haupttokens (PasswordBox, nie wieder angezeigt, „bereits hinterlegt"-Indikator, leer = entfernen, Neueingabe = ersetzen, CredentialStore). Deutsche Literale inline entsprechend der UI-Konvention dieses WPF-Projekts (kein resx in `Softwareschmiede.App`).
- **Backup:** Das Projekt kennt keinen Benutzer-Backup-/Exportmechanismus für Einstellungen; Tokens liegen ausschließlich im maschinengebundenen Windows Credential Store — das Smart-Token folgt damit eins zu eins der Behandlung des Haupttokens. Es gibt nichts in ein Backup aufzunehmen; dokumentiert in `schritt-3-entscheidungen.md`.

### Erweiterte Akzeptanzszenarien (AP7)

**AS8 (Auflösungstrennung):** Bei hinterlegten beiden Tokens übertragen Probe und Laufzeit-Pull das Smart-Token als Bearer-Token — niemals das Haupttoken; Push und klassischer Pull verwenden unverändert das Haupttoken. Kein stiller Fallback in keine Richtung.

**AS9 (Aktivierung ohne Smart-Token):** Vollständig konfigurierte Verbindung inkl. Haupttoken, aber ohne Smart-Token → Aktivierung wird verweigert; der Grund benennt die fehlende Smart-Token-Hinterlegung und den manuellen Einrichtungspfad.

**AS10 (Laufzeit ohne Smart-Token):** Aktiver smarter Modus ohne Smart-Token → der Laufzeitstatus meldet die fehlende Hinterlegung ehrlich mit Handlungsanleitung; es findet kein Netzaufruf mit dem Haupttoken statt.

**AS11 (UI-Persistenz):** Das Smart-Token kann in den Einstellungen hinterlegt, ersetzt und entfernt werden — unabhängig vom Haupttoken in beiden Richtungen; der „bereits hinterlegt"-Indikator erscheint ohne Klartextanzeige (konsolidiert im bestehenden E2E `Settings_RemoteStatusSection_TogglesAndPersists_E2E` belegt, kein eigener Testprozess).
