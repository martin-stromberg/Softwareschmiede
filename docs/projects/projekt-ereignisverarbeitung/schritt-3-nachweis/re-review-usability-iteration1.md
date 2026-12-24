# Re-Review Usability — Iteration 1 zu Schritt 3 „Zuverlässiger Abruf"

Prüfer: unabhängig, nicht an der Implementierung oder der Korrekturiteration beteiligt.
Geprüft am realen XAML-/C#-Markup (kein Build, keine Änderungen), Stand Branch
`projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf` (HEAD `e2956317`).
Grundlage: die 6 Befunde B1–B6 aus `review-unabhaengig-usability.md`.

Geprüfte Stellen: `src/Softwareschmiede.App/Views/SettingsView.xaml` (Z. 924–1022),
`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (Z. 570–609),
`src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs` (Z. 94–282),
`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs` (Z. 204–501),
`src/Softwareschmiede/Application/Services/SmartOrchestrationPullProbe.cs` (Z. 64–127).

## Ergebnis je Befund

### B1 — Abschnittsname „Remote-Übersicht" in allen Handlungsanleitungen: BEHOBEN

Vollständigkeitsprüfung per grep über `src/`: **kein einziger** verbleibender Treffer für
„Remote-Status-Einstellungen". Alle Handlungsanleitungen — auch die langen Gate-Texte —
verwenden jetzt wörtlich den sichtbaren Abschnittsnamen:

- `ScmProcessingModeService.cs` Z. 206: „im Abschnitt „Remote-Übersicht" der Einstellungen",
  Z. 214 (nummerierter Schritt 3): „in den Einstellungen im Abschnitt „Remote-Übersicht" im
  Feld „Token für die smarte Orchestrierung"".
- `ScmSmartWorkOrderPullService.cs` Z. 226, 235, 472, 474, 476, 478: durchgehend „im
  Abschnitt „Remote-Übersicht" der Einstellungen".
- `SmartOrchestrationPullProbe.cs` Z. 83, 108: ebenfalls korrekt.
- `SettingsViewModel.cs` Z. 585/586 (Voraussetzungsliste): „im Abschnitt „Remote-Übersicht"".

Der Abschnitt heißt in der UI „Remote-Übersicht" (`SettingsView.xaml` Z. 931) — die
wörtliche Auffindbarkeit ist damit überall gegeben.

Randbeobachtung (kein Befund): `ScmProcessingModeService.cs` Z. 107 und
`SmartOrchestrationPullProbe.cs` Z. 78 sprechen von der „Remote-Status-Verbindung". Das
benennt die Verbindung selbst, nicht einen UI-Abschnitt, und die zugehörige Gate-Meldung
(Z. 204–206) verweist unmittelbar danach korrekt auf den Abschnitt „Remote-Übersicht" —
kein Orientierungsproblem, allenfalls eine erwähnenswerte Begriffsnähe.

### B2 — Smart-Token in der Vorab-Voraussetzungsliste: BEHOBEN

`SettingsViewModel.cs` Z. 585/586 nennt jetzt explizit: „ein im Abschnitt
„Remote-Übersicht" hinterlegtes Token für die smarte Orchestrierung mit gelingendem
Probe-Abruf" — in beiden Plugin-Varianten (Devin CLI / GitHub Copilot CLI). Der Anwender
erfährt die Voraussetzung vor dem Speichern, inklusive des richtigen Abschnitts. Satz ist
grammatikalisch sauber, die Aufzählung bleibt trotz des eingefügten Glieds lesbar.

### B3 — Konsistente Token-Benennung: BEHOBEN

Das Feld heißt „Relay-Token" (`SettingsView.xaml` Z. 985); alle anwendersichtbaren Gate-
und Laufzeittexte sprechen jetzt ebenfalls vom „Relay-Token" („Ihr Relay-Token (Push und
klassischer Abruf) bleibt davon unberührt.", `ScmSmartWorkOrderPullService.cs` Z. 226,
472–478; `ScmProcessingModeService.cs` Z. 216). „Haupt-Relay-Token" existiert nur noch in
Code-Kommentaren und Testnamen — nicht anwendersichtbar. Zusätzlich abgesichert durch den
Test `ScmProcessingModeServicePullProbeGateTests.cs` Z. 172, der das Wiederauftauchen von
„Haupt-Relay-Token" in Gate-Gründen per Assertion verbietet.

### B4 — „Consumer-Art" laienverständlich: BEHOBEN (mit Mini-Rest)

Der Begriff wird jetzt an allen zentralen Stellen inline erklärt:

- `SmartOrchestrationPullProbe.cs` Z. 83 und `ScmSmartWorkOrderPullService.cs` Z. 226:
  „— das ist die Zweck-Kennzeichnung des Tokens in der Server-Administration —".
- `ScmSmartWorkOrderPullService.cs` Z. 472: „die „Consumer-Art" ist die
  Zweck-Kennzeichnung eines Tokens in der Administration des Status-Servers".
- `ScmProcessingModeService.cs` Z. 213 (Gate-Schritt 2): „Seine „Consumer-Art" — das ist
  die Zweck-Kennzeichnung des Tokens in der Server-Administration — muss „Smarte
  Orchestrierung" sein".

Die Eindeutschung „Zweck-Kennzeichnung" ist laienverständlich und beantwortet die
ursprüngliche Frage „Art wovon?". Mini-Rest (nicht befundwürdig): Der Erklärtext am
Einstellungsfeld selbst (`SettingsView.xaml` Z. 1019) verwendet „Consumer-Art" weiterhin
ohne Glosse — dort allerdings im direkten Handlungskontext („wird in der Admin-UI des
Status-Servers unter „Tokens" mit der Consumer-Art … erzeugt"), was schon im
Ursprungsreview als am besten kontextualisierte Stelle galt. Zwei Glossen-Varianten
(„Server-Administration" vs. „Administration des Status-Servers") sind trivial
wortvariationen, beide verständlich.

### B5 — Beruhigende Einordnung in allen Laufzeitmeldungen: BEHOBEN

Alle drei im Ursprungsreview benannten Meldungen tragen jetzt die Einordnung:

- Kein Token hinterlegt (`ScmSmartWorkOrderPullService.cs` Z. 226): „Ihr Relay-Token
  (Push und klassischer Abruf) bleibt davon unberührt."
- Server nicht erreichbar (Z. 276): „Der übrige Betrieb der Anwendung bleibt davon
  unberührt." (plus weiterhin die Retry-Angabe „automatisch im Minutentakt wiederholt").
- Token abgelehnt/widerrufen (Z. 474) sowie die übrigen permanenten Anleitungen
  (Z. 472, 476, 478): jeweils „Ihr Relay-Token (Push und klassischer Abruf) bleibt davon
  unberührt."

Die unterschiedliche Ausprägung (token-spezifisch bei Token-/Konfigurationsfehlern,
allgemein beim transienten Verbindungsfehler) ist sachlich passend: Bei einem
Netzwerkfehler ist die Token-Frage nicht die drängende. Randbeobachtung (kein Befund):
Die Protokollversion-Meldung (Z. 292) und die einzelauftragsbezogenen Meldungen
(Z. 356, 388, 428) tragen die Einordnung nicht — bei den Letzteren vertretbar
(Kleinfehler mit Lease-/Idempotenz-Erklärung), bei der Protokollversion-Meldung wäre sie
denkbar, aber sie benennt ohnehin klar Ursache und Heilungspfad (Update).

### B6 — Strukturierte Gate-Meldung: BEHOBEN

`ScmProcessingModeService.cs` Z. 209–216 ist jetzt nummeriert strukturiert:

```
Handlungsempfehlung:
1. Öffnen Sie die Administration des Status-Servers.
2. Prüfen Sie dort die Registrierung … Consumer-Art … umstellen oder neu erstellen.
3. Hinterlegen Sie das Token in den Einstellungen im Abschnitt „Remote-Übersicht" im Feld …
4. Aktivieren Sie die smarte Orchestrierung anschließend erneut.
Ihr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.
```

Die Reihenfolge der Teilschritte ist typografisch sichtbar, der Fließtext-Wand-Befund
entfällt. Schritt 2 ist der längste, aber ein einzelner kohärenter Arbeitsschritt.

## Prüfung auf neue Inkonsistenzen durch die Korrekturen

- **Terminologie-Mischung:** keine Neue. „Remote-Übersicht", „Relay-Token", „Token für die
  smarte Orchestrierung", „Consumer-Art"/„Zweck-Kennzeichnung" sind jetzt jeweils
  einheitlich. Die beiden leicht variierenden Glossen-Formulierungen (siehe B4) sind
  vernachlässigbar.
- **Grammatik der eingefügten Gedankenstrich-Glossen:** überall intakt. Z. 213: „Seine
  „Consumer-Art" — das ist die Zweck-Kennzeichnung … — muss „Smarte Orchestrierung" sein"
  ist korrekt verschachtelt. Eine stilistische Enge gibt es in Z. 83/Z. 226: Auf den
  schließenden Gedankenstrich folgt unmittelbar die Klammer-Alternative „— (oder stellen
  Sie einen vorhandenen Token auf diese Art um)" — Gedankenstrich-Einschub und Klammer
  direkt hintereinander wirken gedrängt. Der Hauptsatz bleibt grammatikalisch korrekt
  (ohne Einschub gelesen: „Erstellen Sie … einen Token mit der Consumer-Art X (oder …)
  und hinterlegen Sie ihn"); es ist eine reine Lesbarkeitswarte, kein Bruch.
- **Doppelte Halbsätze:** keine gefunden; die Glossen wiederholen sich zwar textidentisch
  in Probe und Pull-Dienst, das ist aber beabsichtigt, weil jede Meldung einzeln im
  UI-Kontext stehen kann.
- **Kleine inhaltliche Unschärfe (Beobachtung, kein Befund):** Gate-Schritt 3 „Hinterlegen
  Sie das Token …" referenziert nach der Alternative „umstellen oder neu erstellen" nicht
  eindeutig eines der beiden — praktisch irrelevant, da die Hinterlegung in beiden Fällen
  identisch ist.

## Gesamturteil

**Alle sechs Befunde (B1–B6) sind behoben; keine neuen befundwürdigen Inkonsistenzen
eingeführt.** Die Korrekturen sind vollständig (grep-verifiziert über den gesamten
`src/`-Baum, inklusive der langen Gate-Texte), anwendersichtbar konsistent und teils
zusätzlich testabgesichert (Verbot von „Haupt-Relay-Token" in Gate-Gründen). Verbliebene
Beobachtungen (Gedrängtheit der Gedankenstrich-plus-Klammer-Konstruktion, fehlende Glosse
im Feld-Erklärtext, fehlende Einordnung in der Protokollversion-Meldung,
Begriffsnähe „Remote-Status-Verbindung") sind allesamt unterhalb der Befundschwelle des
Ursprungsreviews und beeinträchtigen die Handlungsleitung nicht. Aus Usability-Sicht
besteht gegen die Iteration kein Einwand.
