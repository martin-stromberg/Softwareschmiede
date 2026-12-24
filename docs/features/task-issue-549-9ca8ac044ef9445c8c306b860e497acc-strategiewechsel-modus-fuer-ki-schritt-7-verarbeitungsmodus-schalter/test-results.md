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

Ergebnis: **3429 erfolgreich, 0 fehlgeschlagen, 3 übersprungen** (Korrekturrunde 1; zuvor 3424/0/3).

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

### Korrekturrunde 1 (Abnahme `acceptance-schritt-7.1.md`)

Beide Abweichungen der unabhängigen Abnahme wurden codebasiert behoben und testbelegt:

**Abweichung 1 — versteckter Monitoringschalter steuerte den smarten Pull still mit:**
Der frühe Rücksprung auf `GetScmMonitoringEnabledAsync` wurde aus `ScmSmartWorkOrderPullService.RunOnceAsync` entfernt; der Verarbeitungsmodus ist jetzt tatsächlich die alleinige Steuerung des smarten Consumer-Pulls (damit trifft der bestehende ViewModel-Kommentar zu `IsClassicExecutionOptionsVisible` jetzt zu — die Korrektur besteht in der Angleichung des Verhaltens an die dokumentierte Zusage). Testbeleg: `SmartWorkOrderPullServiceTests.RunOnceAsync_ShouldPull_WhenClassicMonitoringSwitchIsDisabled` — bei deaktiviertem klassischem Monitoringschalter wird dennoch gezogen, verarbeitet und `Completed` gemeldet.

**Abweichung 2 — fehlender Neuverarbeitungsschutz für den klassischen Work-Order-Eingang:**
`ScmWorkOrderEventIngestionService.IngestAsync` prüft jetzt vor jeder klassischen Verarbeitung die exakte Ereignisidentität gegen die deduplizierende Persistenz der smarten Orchestrierung (`ProjectOrchestrationEvents`): (a) EventKey-Gleichheit — für die drei klassischen Textkombinationen ist der serverseitig normalisierte EventKey vertraglich exakt der pull-kompatible Schlüssel, den der klassische Pfad berechnet — und (b) Gleichheit der Webhook-Zustellungs-Id (`X-GitHub-Delivery`), soweit der klassische Auftrag ein normalisiertes Ereignis trägt. Ein positiver Abgleich endet als abgeschlossene Dedup-Entscheidung (`Offered` ohne Kernereignis und ohne Fehlerdiagnose), der serverseitige Auftrag wird damit `Completed` gemeldet, ohne dass Aufgabe, Kernereignis oder Referenzauflösung erneut entstehen. Bewusst KEINE reine Sequenzbereichs-Unterdrückung unterhalb der Stream-Watermark: Ereignisse, die smart nicht verarbeitet hat (Absender-Policy-Verwerfung, damals nicht vorhandenes Projekt, Fehler vor dem durablen Commit), stehen nicht im projektbezogenen Speicher und dürfen nach dem Rückwechsel nicht unterdrückt werden — eine monotone Bereichssperre würde genau diese Lücken fälschlich mit sperren. Die Prüfung hängt wie die bestehende Kern-Deduplizierung nicht von der Providerverfügbarkeit ab. Testbelege:
- `IngestAsync_ShouldNotReprocess_WhenEventWasSmartIngested` (Überlappungsfall: Reconciliation-Auftrag für während der smarten Phase verarbeitetes Ereignis — kein Kernereignis, keine Aufgabe, keine erneute Auflösung),
- `IngestAsync_ShouldNotReprocess_WhenDeliveryIdMatchesSmartIngestedEvent` (Zustellungs-Id als eigenständige exakte Marke, selbst bei abweichendem transportiertem EventKey),
- `IngestAsync_ShouldProcessNormally_WhenEventWasNotSmartIngested` (keine Unterdrückung nicht verarbeiteter Ereignisse: nur ANDERE smart verarbeitete Ereignisse im Speicher — Aufgabe entsteht normal).

Die stabile Lane wurde nach beiden Korrekturen vollständig erneut ausgeführt (siehe oben, 3429/0/3).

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
