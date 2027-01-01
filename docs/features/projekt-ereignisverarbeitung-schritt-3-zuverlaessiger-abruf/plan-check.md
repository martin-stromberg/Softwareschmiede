# Plan-Kreuzverhör — Schritt 3

Geprüft: 2026-12-22 gegen `requirement.md`, `inventory.md` + Detaildokumente und `plan.md`.
Hinweis: Diese Prüfung wurde vom Lifecycle-Orchestrator selbst durchgeführt (dokumentierte Abweichung — keine Subagenten-Startfähigkeit in dieser Umgebung); die unabhängige Nachprüfung erfolgt durch die vom Hauptagenten orchestrierten Reviews.

**Status: Plan vollständig** (mit zwei im Kreuzverhör gefundenen und im Plan bereits korrigierten/präzisierten Punkten)

## Prüffragen und Befunde

### 1. Deckt der Plan jedes Akzeptanzkriterium ab?

- AK1 → AP2+AP3, Szenarien AS1–AS3. **Gedeckt.** Zusatzprüfung: Der Gate-Ergebnistyp hat keinen Warnungskanal — der Plan entscheidet fail-closed und dokumentiert das als Scope-Ausschluss; AK1 erlaubt beide Varianten („fehlschlagen **oder** warnen"). Zulässig.
- AK2 → AP1+AP4, AS4/AS5. **Gedeckt.** Die Unterscheidung transient/permanent ist an der serverseitigen Antwortmatrix verifiziert (400/401/403 vs. Netzwerk/5xx); die konkrete Ursache steht im Server-Fehlerdetail, das der Client bereits in die Exception-Message übernimmt.
- AK3 → AP4-Eskalation, AS4/AS6. **Gedeckt.** Nachweisbar über HTTP-Aufrufzählung im Test-Harness + FakeTimeProvider.
- AK4 → bewusst **nicht implementierbar ohne Anwenderentscheidung**; der Plan dokumentiert die Eskalation, die Faktenanalyse (inkl. der neu verifizierten Schritt-2-Änderungen: Consumer-Art nachträglich änderbar, kein stiller Classic-Default mehr) und das unter allen Optionen gültige Interimsverhalten. Dies entspricht der ausdrücklichen Auftragsvorgabe des Hauptagenten. Die Vollständigkeit von AK4 hängt an der Eskalation — ehrlich und im Abschlussbericht als offen zu führen.
- AK5 → AP5, AS7: entscheidungsunabhängiger Kernnachweis; die Abhängigkeit des Vollnachweises von der Token-Entscheidung ist dokumentiert.
- AK6 → extern, `pending-verification.md`-Registrierung im Plan verankert. **Gedeckt** (soweit in diesem Lauf möglich).

### 2. Sind die Akzeptanzszenarien vollständig (Happy Path, Ausgangszustände, Wiederaufnahme)?

- Happy Path AS1 vorhanden (Aktivierung mit funktionierendem Pull).
- Ausgangszustand „fehlende/ungültige Konfiguration" ist über den `NotConfigured`-Ausgang der Probe abgedeckt (AP2) — er wird in den AS nicht explizit benannt, ist aber im Gate-Testplan enthalten. Hinreichend, da der bestehende Gate bereits konfigurationsbezogene Gründe sammelt und der Probe-Dienst denselben Auflösungspfad wie der Pull-Dienst nutzt.
- Wiederaufnahme bei Warte-/Async-Situationen: Eskalations-Reset nach Neustart + sofortige Neudiagnose ist in den Szenarien (unter „Wiederaufnahmewege") explizit beschrieben; Heilungspfad AS6 vollständig.

### 3. Technische Fallstricke — im Kreuzverhör geprüft

- **Probe-Seiteneffekte:** `GET /pending` reserviert nichts (kein Lease) — verifiziert an `ScmWorkOrderEndpoints` (Reservierung ausschließlich via `POST /claims`). Die Probe ist gefahrlos wiederholbar.
- **Gate-Reihenfolge:** Die Probe steht nach den billigen Vorprüfungen, vor der bis zu dreiminütigen Pluginprobe — korrekt, weil sie selbst billig ist, aber nicht umsonst; bei bereits verweigernden Vorprüfungen entfällt sie (kein nutzloser Netzaufruf).
- **Regressionsrisiko Modus-unverändert-Speichern:** `ChangeModeAsync` ruft das Gate bei unverändertem smartem Modus nicht erneut auf (`requiresGate`, Zeilen 273-294) — ein vorübergehender Serverausfall blockiert weiterhin nicht das Speichern unabhängiger Einstellungen. Kein Konflikt mit der neuen Probe.
- **CredentialStore optional:** `ScmProcessingModeService` erhält den Store als optionalen Parameter — die Probe muss den `null`-Fall fail-closed als nicht prüfbar behandeln. Im Plan implizit über `NotConfigured` abgedeckt; bei der Implementierung darauf achten.
- **Backoff-Korrektheit:** Die Eskalation sperrt nur Server-Aufrufe, nicht den Takt. Erste Sperre 2 min nach erstem permanenten Fehler — die 60-s-Takte dazwischen kehren ohne Netzaufruf zurück. Die im Test zählbaren HTTP-Aufrufe belegen das. Kein Busy-Wait, kein Threading-Problem (`RunOnceAsync` läuft seriell im `PeriodicBackgroundService`; Instanzfelder dennoch defensiv unter einfacher Sperre bzw. als volatile/fadensichere Nutzung, weil Tests direkt zugreifen).
- **Race zum Heilungszeitpunkt:** Erfolgreicher Pull setzt Eskalation + Fehlerzustand zurück — die vorhandene `runtimeStatus.Clear()`-Stelle (Zeile 120) ist dafür der richtige Anker.
- **Korrektur während der Prüfung:** Die ursprüngliche Planformulierung zur Meldungsdominanz bei transienten Zwischenfehlern war überkompliziert und wurde auf die einfache, ehrliche „aktuellster Fehler bestimmt den Text"-Semantik vereinfacht (plan.md AP4, bereits korrigiert).

### 4. Konventionen und Querschnitt

- Keine neuen persistierten Felder → keine Backup-/Migrationspflicht; keine neuen Enum-Mitglieder mit Resx-/Coverage-Pflichten im UI-Sinn (die Ergebnistypen der Probe sind interne Records/Klassifikationen — sollte die Implementierung ein öffentliches Enum wählen, ist es testseitig mit abzudecken).
- Keine resx-Pflicht: Der Client hat keine Ressourcendateien; hartkodierte deutsche Statustexte sind die Bestandskonvention (inventory Beleg 8).
- Querschnittsliste im Plan erfasst alle Verwendungsstellen des geänderten Musters inklusive der bewusst ausgenommenen klassischen Kopie (auftragsfremder Befund).
- Interne Links/Assets: nicht betroffen (keine Razor-/Web-UI).

### 5. Testbedarf

- Der Testplan benennt je Szenario den Nachweisweg (Harness-Aufrufzählung, FakeTimeProvider, Gate-Gründe-Assertions). E2E-FlaUI ist nicht erforderlich, weil kein neuer Benutzerfluss entsteht — die bestehende Statusanzeige ist bereits E2E-abgedeckt; diese Begründung ist im Plan festgehalten und nachvollziehbar.
- Die reale End-to-End-Abnahme (AK6) ist in dieser Umgebung nicht durchführbar — der Plan sieht die ehrliche `Nicht durchführbar`-Dokumentation plus `pending-verification.md` vor, statt sie still als erledigt zu werten.

## Ergebnis

Der Plan ist vollständig, codeverifiziert fundiert und in sich konsistent. Die einzige bewusste Lücke — die AK4-Produktentscheidungen — ist keine Planungslücke, sondern eine ausdrücklich eskalierte Anwenderentscheidung gemäß Auftragsvorgabe.
