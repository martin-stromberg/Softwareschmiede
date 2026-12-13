# Testergebnisse — Schritt 7: Verarbeitungsmodus-Schalter

## Ausgeführte Nachweise

### Build

- Vollständiger Build der Projektmappe vor den Testläufen: **bestanden** (0 Fehler; nur die bereits bekannten NU1902/NU1903-Paket-Hinweise).
- Abschlusskontrolle nach den Dokumentations-/Lifecycle-Ergänzungen mit `dotnet build Softwareschmiede.slnx --no-restore`: **bestanden** in 12 s, **0 Fehler**, 7 bekannte NU1902/NU1903-Warnungen.
- Nach den hier dokumentierten Code-Änderungen wurden keine produktiven Codeänderungen mehr vorgenommen; die späteren Änderungen betreffen Dokumentation und Lifecycle-Artefakte.

### Stabile reguläre Testlane

Kommando:

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis: **3424 erfolgreich, 0 fehlgeschlagen, 3 übersprungen**.

Abgedeckt sind dabei insbesondere:

- klassischer Default und explizite Migration des Moduswerts (`AppSettingServiceProcessingModeTests`, Migrationstest in `ScmProcessingModeServiceTests`),
- Legacy-Kompatibilität des internen Schalters nur ohne expliziten produktiven Modus,
- erfolgreiche und verweigerte smarte Aktivierung inklusive aller Gating-Gründe,
- harte Ausschlüsse in `ScmEventMonitoringService` und `ScmWorkOrderPullService`,
- smarte Pull-Aktivierung und Runtime-Statusmeldung,
- monotone Stream-Watermark-Fortschreibung inklusive idempotentem Duplikat,
- Resume-Watermark-Floor für Content-/Inbox-/Enumerationspfade,
- Drain-/Recovery-Verhalten mit `RedeliveryUncertaintyMarker`,
- 64-KiB-UTF-8-Promptvalidierung,
- Settings-ViewModel-Sichtbarkeit, Teilpersistenzvermeidung und Anzeigetext „Abschluss findet statt“.

### Konsolidierter FlaUI-E2E-Test

Test: `Settings_ProcessingMode_GatingSmartViewAndClassicReturn_E2E` in `src/Softwareschmiede.Tests/E2E/E2E_SettingsProcessingModeTests.cs`.

Ergebnis: **bestanden** (Laufzeit ca. 25 s).

Der Test durchläuft in einem konsolidierten App-Lebenszyklus:

1. klassische Ausgangssicht inklusive Sichtbarkeit klassischer Optionen und Screenshot `settings-mode-classic.png`,
2. Auswahl „Smarte Orchestrierung“, sofortige smarte Sicht, fail-closed Verweigerung ohne wirksame Modusänderung und Screenshot `settings-mode-smart-denied.png`,
3. wirksamen smarten Zustand über direkt persistierten Modus und anschließenden App-Neustart inklusive Screenshot `settings-mode-smart.png`,
4. Rückwechsel nach „Klassische Überwachung“ über die UI, erneute klassische Sicht und Assertion des numerischen Resume-Watermarks im erwarteten Zeitfenster.

Der Test enthält zusätzlich Bounding-Box-Assertions: Die für die Abnahme relevanten Elemente müssen positive Größe haben und innerhalb der Fenstergrenzen bleiben.

## Sichtprüfung der Abnahme-Screenshots

Alle drei Screenshots aus dem finalen grünen Lauf wurden **einzeln geöffnet und visuell geprüft**:

| Screenshot | Ergebnis | Feststellung |
|---|---|---|
| `screenshots/settings-mode-classic.png` | **Bestanden** | Klassische Überwachung ist ausgewählt; klassische Felder wie Kontomodus, Trigger-Keyword, Verzögerungs-Keyword und parallele Ausführungen sind sichtbar. Texte bleiben im Inhaltsbereich, keine abgeschnittenen Eingabefelder oder überlappende Controls erkennbar. |
| `screenshots/settings-mode-smart-denied.png` | **Bestanden** | Die rote Fehlerbanner-Meldung bricht vollständig im Fenster um; beide Gate-Gründe sind lesbar. Der smarte Bereich zeigt Plugin-Auswahl, Voraussetzungs-/Gate-Text und globalen Prompt-Bereich ohne horizontales Herauslaufen. Die zuvor gefundene Banner-Überbreite ist behoben. |
| `screenshots/settings-mode-smart.png` | **Bestanden** | Der wirksame smarte Zustand zeigt „aktiviert (smart)“, zertifiziertes Copilot-Plugin, Warnhinweis ohne Fallback, offenen Laufzeitfehler und globalen Prompt inklusive Bytezähler. Inhalte bleiben innerhalb des Fensters und sind lesbar; keine Layoutüberlappung erkennbar. |

## Formatierung

Kommando:

```bash
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Ergebnis: **bestanden** (Exit-Code 0).

## Manuelle/echte Abnahmebewertung

Die UI-Abnahme erfolgte durch den realen FlaUI-gesteuerten Anwendungslauf gegen die echte WPF-Oberfläche; sie umfasst den Happy Path der sichtbaren Modusanzeige, den verweigerten Aktivierungsversuch, den wirksamen smarten Zustand nach Neustart und den Rückwechsel in den klassischen Modus. Eine zusätzliche manuelle Abnahme ist nicht erforderlich, weil die Abnahmeschritte real gegen die laufende Anwendung ausgeführt und durch Screenshots sowie geometrische Assertions nachgewiesen wurden.

## Gesamtergebnis

**Bestanden.** Keine offenen testseitigen Blocker.
