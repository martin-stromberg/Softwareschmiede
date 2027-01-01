# Code-Review (Schritt 9): Redesign der Orchestrierungs-Oberflächen

Geprüft am 2026-12-22 durch den Lifecycle-Agenten (Selbstprüfung ohne separaten Review-Subagenten —
dokumentierte Abweichung). Umfang: alle geänderten/neuen Dateien des Schritts.

## Befunde und Behandlung

### Architektur und Schichten
- **`OrchestrationDisplayItems.cs`** liegt korrekt im App-Projekt (Präsentationsschicht): Die
  Timeline-Projektion ist reine Darstellungslogik, die Domänenentities bleiben unangetastet;
  `BuildList`/`FromDomain` sind statisch und rein — direkt unit-testbar ohne UI. ✔
- Die Zeitgruppierung ist deterministisch (bündige 5-Minuten-Fenster, Tageswechsel über
  `DateOnly`-Vergleich der lokalen Zeit) und reproduziert die bestehende
  `ToLocalTime()`-Konvention der Vorgängerimplementierung. ✔
- **`DisplayListSync`** bewahrt exakt die Semantik des bisherigen `SyncLines` (append-only-Präfix,
  gezielte Ersetzung bei gleicher Länge, vollständiger Austausch nur bei struktureller Änderung) —
  generisch über `EqualityComparer<T>`; Records vergleichen per Wert, womit Positionsersatz bei
  Statusfortschreibung (z. B. Zwischenprompt „vorgehalten" → „zugestellt") weiterhin ohne
  Scrollsprung funktioniert. Die Portierung der 9 SyncLines-Tests auf `SyncItems` belegt das. ✔

### Korrektheit im Detail
- `OrchestrationTranscriptEntryItem.IsError` leitet aus dem stabilen Domänenwert `error` ab —
  dieselbe Quelle steuert den DataTrigger; Anzeige und Betonung können nicht auseinanderlaufen. ✔
- `StatusTone` im `ScmEventQueueItem` ist eine berechnete Eigenschaft aus dem verbindlichen
  Status-Konstantenwert (nicht aus dem Anzeigetext) — die Farblogik ist damit sprachunabhängig
  und robust gegenüber Übersetzungsänderungen. Positiv: kein Konstruktorparameter, daher keine
  Auswirkung auf die Record-Identität/Gleichheit. ✔
- Audit-`IsFailure`-Heuristik (fail/error/fehl-Substring) ist bewusst konservativ und deckt die
  übersetzten wie rohen Ergebniswerte ab; `IsSuccess` verlangt ausdrücklich „success" und schließt
  Fehlschläge vorrangig aus (`!isFailure &&`). Kein falscher Grünzustand möglich. ✔
- Lokalisierte Formatstrings (`string.Format` mit `{0}`/`{1}`) sind in beiden resx-Dateien
  platzhaltertreu gepflegt. ✔
- `LocExtension` fällt bei fehlenden Schlüsseln auf den Schlüsselnamen selbst zurück — Fehlverweise
  werden in der UI sichtbar statt still leer. Bewusst einmalige Auflösung (kein Laufzeit-Kulturwechsel),
  dokumentiert im XML-Kommentar. ✔

### Ressourcen und XAML
- resx-Dateien: vollständiges Standard-Header-Schema, `xml:space="preserve"`, UTF-8 — von der
  Build-Pipeline als Satellitenassembly (en) und neutrale Ressource (de) verarbeitet. ✔
- XAML-DataTemplates sind typgebunden (`DataType` ohne `x:Key` — implizites Template-Mapping);
  die Trigger binden gegen den Kleinbuchstaben-Domänenwert (`user`, `error`, …) — stringbasiert,
  kein Enum-Parsing-Risiko. ✔
- Alle `AutomationProperties.AutomationId`/`Name`-Werte der drei Views sind unverändert —
  E2E-Selektoren bleiben stabil. ✔ (bewusste Ausnahme: sichtbarer Text, der zugleich UIA-Name ist,
  bleibt in der deutschen Fallback-Kultur zeichenidentisch, daher keine UIA-Brüche)
- `Scm_CliSessionPrefix` ersetzt die frühere `StringFormat`-Lösung durch Run-Komposition —
  lokalisierbar ohne Zeichenformat-Hacks. ✔

### Tests
- Formatierungstests prüfen jetzt das typisierte Modell direkt (stärkere Aussagen als die alten
  String-Split-Prüfungen: `EntryKind`, `IsError`, Header-Typen). Keine Coverage gelöscht —
  die Batch-Kürzungs-/Korrelationszusagen sind vollständig erhalten. ✔
- Guard-Tests prüfen resx-Bestand und loc-Bindung in den Views — die verbindlichen
  Anwenderaussagen bleiben gegen Verlust abgesichert. ✔

### Verbleibende, bewusst akzeptierte Punkte
- `UiStrings` löst statisch auf; ein Laufzeit-Sprachwechsel erfordert einen Anwendungsneustart —
  im XML-Kommentar dokumentiert und für eine Desktop-Anwendung mit Startsprache angemessen.
- Die beiden Header-Typen tragen keine eigenen Farbtokens (bewusst neutral, `SecondaryTextBrush`) —
  entspricht der flachen Ästhetik der Richtung B.

**Ergebnis: Keine offenen Code-Review-Mängel; die Implementierung ist in sich konsistent,
schichtsauber und von den Tests abgesichert.**
