# Umsetzungsplan – Schritt 19 (Isolationsbruch / Wiederanlauf)

Erstellt am: 2026-12-26. Basisbranch: `projekt-ereignisverarbeitung-schritt-19-isolationsbruch`.

## Architektur-Entscheidungen

1. **AK-1 über Erkennung + durable Meldung + Abhilfe** (ausdrücklich zulässige Erfüllungsvariante):
   Vollständige Registry-Virtualisierung ist im Desktop-Prozessmodell nicht ohne Sandbox-Technik
   erreichbar; ein unterstützter Devin-Schalter gegen Auto-Update/PATH-Registrierung existiert nicht
   belegt (externe Eskalation). Das Produkt erkennt die Verschmutzung zuverlässig und führt den
   Anwender zur sicheren manuellen Reparatur — es schreibt selbst niemals die Benutzer-Registry um.
2. **Filterung nur automatischer PATH-Kandidaten**: Explizite Konfiguration (Parameter, Plugin-
   Einstellung, Umgebungsvariable) bleibt strikt ungefiltert und fail-closed.
3. **Eskalation über strukturierte Fakten**: Backend liefert Eskalationszähler + Verschmutzungsbefund
   als Fakten im Runtime-Snapshot; das ViewModel lokalisiert die sichtbare Meldung über UiStrings
   (de/en) — dem etablierten Muster der Quarantänetexte folgend.
4. **Selbstheilung bleibt möglich**: Nach der Eskalation wird der Neustart nicht abgebrochen
   (kein terminaler Circuit-Breaker mit manuellem Reset), sondern der Takt verlängert sich
   eskalierend (5min → 15min → 60min Kappe). Bereinigt der Anwender die Ursache, heilt die
   Orchestrierung ohne weiteren Eingriff — das Kernversprechen des Wiederanlaufs bleibt intakt.

## Umsetzungsschritte

### A. `OrchestrationUserEnvironmentInspector` (neu, Infrastructure/Orchestration)

- `IReadOnlyList<string> FindSessionInternalEntries(string? pathValue)` — reine, testbare Funktion:
  PATH-Wert in Einträge zerlegen; Einträge mit Pfadsegment `orchestration-sessions` gelten als
  session-intern (OrdinalIgnoreCase, Segment-Vergleich statt Substring, damit z. B.
  `C:\tools\orchestration-sessions-backup` nicht fälschlich trifft).
- `IReadOnlyList<string> InspectPersistedUserPath()` — liest unter Windows
  `Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User)` (HKCU\Environment)
  und filtert session-interne Einträge; auf Nicht-Windows oder bei Lesefehlern leer/nicht-werfend.
- `OrchestrationPathPollutionReport Inspect()` — kombinierter Befund: persistierte Einträge +
  prozesserbte Einträge (Prozess-PATH), je als Liste; `IsPolluted` wenn eine Liste nicht leer.

### B. Resolver-Härtung (`DevinNativeExecutableResolver`)

- Neuer statischer Prüfer `IsSessionInternalPath(path)`: vollqualifizierter Pfad enthält das
  Verzeichnissegment `orchestration-sessions`.
- In `Resolve`: Kandidaten aus der **automatischen PATH-Suche** (Quelle `PATH` und bare-configured
  PATH-Suche) mit session-internem Pfad werden nicht in `natives` aufgenommen, sondern in die neue
  Liste `SessionInternalCandidates` des Auflösungsergebnisses (Diagnose). Explizite Wege
  (Parameter/Einstellung/Umgebungsvariable) bleiben unverändert strikt.
- `DevinNativeExecutableResolution` erhält das Feld `SessionInternalCandidates` (Default leer).
- Fehlermeldung bei echter Mehrdeutigkeit nennt zusätzlich die Abhilfe: explizite Konfiguration
  über den Einstellungsschlüssel `Softwareschmiede.Devin.ExecutablePath`.
- Wenn nach der Filterung genau ein nativer Kandidaten verbleibt: Auflösung erfolgreich — auch wenn
  session-interne Kopien im PATH liegen (AK-2 Hauptrichtung).

### C. Eskalation identischer Dauerfehler (`ProjectOrchestrationSessionHost`)

- Neue Felder: `_lastErrorSignature` (string), `_consecutiveIdenticalFailures` (int).
- Signatur = der redigierte Fehlertext selbst (bereits geheimnisbereinigt; deterministisch
  identische Konfigurationsfehler erzeugen identische Texte).
- Im Fehlerpfad: Signatur vergleichen — gleich ⇒ Zähler++, sonst Zähler=1 und Signatur neu.
- **Eskalationsschwelle 3**: Ab dem dritten identischen Fehlschlag in Folge:
  - `_lastUnhandledError` erhält eine eskalierende deutsche Kernmeldung mit Angabe der
    Fehlerwiederholungen und der Abhilfe (wie bisher Backend-Text; die UI ergänzt den lokalisierten
    Eskalationsrahmen über die strukturierten Fakten).
  - Befund des `OrchestrationUserEnvironmentInspector` wird einmalig pro Eskalation in die
    Meldung eingearbeitet (konkrete verschmutzte Einträge).
  - Backoff-Kappe eskaliert: identische Zähler 3–5 ⇒ 15 min, ab 6 ⇒ 60 min (statt fixer 5 min).
  - Das Transkript erhält die eskalierende Meldung nur beim Eskalationsübergang, nicht bei jedem
    weiteren identischen Fehlschlag (Reduktion des Transkript-Spams).
- `MarkDeliverySucceeded` setzt auch Signatur/Identisch-Zähler zurück.
- Snapshot/Insight erhalten `IdenticalFailureEscalationCount` (0 = keine Eskalation) und
  `SessionPathPollutionEntries` (gefilterte persistierte Einträge des letzten Befunds; null/leer
  wenn sauber).

### D. UI-Sichtbarkeit (`ProjectDetailViewModel` + UiStrings de/en)

- `BuildOpenOrchestrationErrorText`: Bei `IdenticalFailureEscalationCount >= 3` wird dem
  Sessionfehler ein lokalisierter Eskalationsblock vorangestellt:
  `Orch_EscalationHeaderFormat` (Anzahl identischer Fehlversuche), `Orch_EscalationRemediation`
  (Abhilfe: Ursache beheben — hier benannt: PATH-Verschmutzung bereinigen bzw. Executable explizit
  konfigurieren; danach heilt die Orchestrierung selbst).
- Bei vorhandenen `SessionPathPollutionEntries`: lokalisierter Verschmutzungsblock
  `Orch_PathPollutionFormat` (Eintragsliste) + `Orch_PathPollutionRemediation` (Schritt-für-Schritt:
  HKCU\Environment\Path sichern, nur Einträge unterhalb von `orchestration-sessions` entfernen,
  Anwendung vollständig neu starten, optional Executable explizit konfigurieren).
- Neue Schlüssel in `UiStrings.resx` (de) und `UiStrings.en.resx` (en) — AK-5.

### E. Proaktive Erkennung beim Sessionstart

- Beim Hoststart (einmalig je Host-Instanz, nicht im Loop-Takt): `Inspect()` ausführen; bei Befund
  Warnung ins Log + Audit-Eintrag (`session-path-pollution-detected`). Der Befund fließt in die
  Eskalationsmeldung ein, sobald Fehler auftreten — die Projektansicht bleibt die zentrale
  Sichtbarkeitsstelle.

## Akzeptanzszenarien (überprüfbar)

**Szenario 1 (AK-2, Happy Path):** PATH enthält eine produktive native devin.exe und zusätzlich
eine native Kopie unterhalb eines `orchestration-sessions`-Verzeichnisses (Verschmutzungslage der
Produktivinstallation). → `Resolve()` liefert die produktive Executable ohne Ausnahme; die
session-interne Kopie erscheint in `SessionInternalCandidates`. *Unit-Test.*

**Szenario 2 (AK-2, fail-closed bleibt):** PATH enthält zwei unterschiedliche produktive native
devin.exe (keine session-interne). → `Resolve()` wirft weiterhin fail-closed mit Abhilfehinweis
auf die explizite Konfiguration. *Unit-Test.*

**Szenario 3 (AK-2, explizite Striktheit):** Ein explizit konfigurierter Pfad, der zufällig unter
`orchestration-sessions` liegt, wird nicht still gefiltert — er wird wie bisher strikt behandelt
(native Prüfung, kein automatikbedingter Verwurf). *Unit-Test.*

**Szenario 4 (AK-1, Erkennung):** PATH-Wert mit gemischten Einträgen (produktiv, session-intern,
unbeteiligt). → `FindSessionInternalEntries` liefert genau die session-internen Einträge;
Segment- statt Substringvergleich (kein Treffer bei `orchestration-sessions-backup`). *Unit-Test.*

**Szenario 5 (AK-3, Eskalation):** Drei aufeinanderfolgende identische Fehlschläge des Hosts. →
Eskalation aktiv: `IdenticalFailureEscalationCount >= 3` im Snapshot, verlängerter Backoff
(≥ 15 min statt 5 min), `_lastUnhandledError` enthält Wiederholungsanzahl und Abhilfe; beim
vierten identischen Fehlschlag keine erneute identische Transkript-Flut. *Unit-/Host-Test.*

**Szenario 6 (AK-3, Reset):** Erfolgreiche Zustellung nach Eskalation. → Eskalationszähler und
Signatur zurückgesetzt, Fehleranzeige verschwindet (bestehender Reset-Pfad). *Unit-Test.*

**Szenario 7 (AK-5/UI):** Insight mit Eskalation + Verschmutzungsbefund. →
`BuildOpenOrchestrationErrorText` enthält lokalisierte Eskalations- und Abhilfetexte (de/en
Konsistenz der neuen resx-Schlüssel). *ViewModel-Test + resx-Konsistenzprüfung.*

**Szenario 8 (AK-4, extern):** Produktive Bereinigung durch den Anwender (repair-Skript),
vollständiger Anwendungsneustart, kontrollierter Orchestrierungs-Neustart im Sample-Calculator
gelingt. *Externe Verifikation — nicht Teil dieses Laufs; Issue bleibt deshalb offen (kein
Closing-Keyword).*

## Teststrategie

- Unit-Tests Resolver-Erweiterung: neue Testdatei bzw. Erweiterung
  `DevinNativeExecutableResolverTests_PathResolution`.
- Unit-Tests Inspector: neue Datei `OrchestrationUserEnvironmentInspectorTests`.
- Host-Eskalation: bestehende Host-Testinfrastruktur
  (`ProjectOrchestrationHostContinuityTests`/`OrchestrationSessionHarness`) prüfen und minimal
  erweitern; wo ein vollständiger Host-Test zu schwer wiegt, Eskalationsentscheidung als reine
  testbare Hilfsfunktion (`OrchestrationErrorEscalationPolicy`) herausziehen und gegen diese testen.
- ViewModel: bestehende ProjectDetailViewModel-Tests um Eskalationsfall erweitern (falls Harness
  vorhanden), sonst direkter Aufruf der statischen Textbausteine.
- E2E/UI-Nachweis: Der Fehlerbereich der Projektansicht ist bestehende, bereits E2E-abgedeckte
  Fläche; die Eskalation nutzt denselben Anzeigepfad (kein neues UI-Element, reine Textinhalte).
  FlaUI-E2E-Nachweis der Eskalationssichtbarkeit wird — sofern mit vertretbarem Aufwand in der
  bestehenden Orchestrierungs-E2E-Infrastruktur möglich — als Erweiterung eines bestehenden
  konsolidierten Tests umgesetzt, kein neuer Testmethoden-Wildwuchs.
- Volle Lanes: regulär `--filter "Category!=OsInterface"` und OS-Interface separat, jeweils mit
  `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, voller Build vorher, synchron (nie im Hintergrund).

## Bekannte Residuen (dokumentiert, nicht Teil des Schritts)

- Kein automatischer Registry-Eingriff; AK-4 externe Verifikation durch den Anwender.
- Hersteller-Eskalation Devin-Updater (Auto-Update/PATH-Registrierung in isolierten Kontexten)
  bleibt externer offener Punkt des Issues.
- Kind-PATH-Neuaufbau (Whitelist statt Erbe) bleibt bewusst ausgenommen (Funktionsrisiko der CLI).
