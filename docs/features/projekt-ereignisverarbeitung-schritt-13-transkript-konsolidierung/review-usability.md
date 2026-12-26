# Usability-Review

Status: Keine Befunde

## Scope

Die sichtbare Oberfläche wurde nur minimal erweitert: Der Session-Verlauf kennt den neuen Beitragstyp **Ereignis**, verwendet dafür die vorhandene Ereignisfarbe der Timeline und erhält deutsch/englisch lokalisierte Typbeschriftungen. Es wurden keine neuen Dialoge, Schaltflächen, Eingabefelder oder Navigationsflüsse eingeführt.

## Geprüfte sichtbare Ergebnisse

Grundlage sind die realen FlaUI-Abnahme-Screenshots in `acceptance/`, insbesondere:

1. `orch-02-session-history.png` — initialer Verlauf mit Agenten- und kuratierter Ereigniszeile,
2. `orch-03-intermediate-prompt.png` — Anwenderbeitrag und anschließende Agentenantwort,
3. `orch-04-project-prompt.png` — Zwischenprompt-Verlauf und projektbezogener Prompt,
4. `orch-06-resumed-batch.png` — zwei kuratierte Ereigniszeilen desselben fortgesetzten Batches,
5. `orch-07-audit-filter.png` — unveränderte Audit-/Filterbedienung im selben Fluss.

Bewertung:

- Die Ereigniszeilen sind verständlich und handlungsorientiert („Issue erstellt", Quelle, Repository, Zeit, Auslöser). Technische Boundary-Marker, JSON-Payloads und Host-Promptbestandteile erscheinen nicht.
- Die Typbezeichnung **Ereignis** ist kurz, eindeutig und von **Agent**, **Anwender** und **System** unterscheidbar.
- Die bestehende Timeline-Hierarchie bleibt erhalten: Badge, Zeit, optionale Batch-Kennung und vollständig umbrechender Text. In den Screenshots ist kein horizontales Abschneiden und keine Überlagerung erkennbar.
- Die farbliche Zuordnung ist konsistent zur bisherigen Ereignisbatch-Kategorie; zugleich bleibt die Zeile als eigenes Ereignis erkennbar. Anwenderbeiträge behalten ihre flächige Hervorhebung.
- Die beiden Ereignisse eines fortgesetzten Batches sind als zwei getrennte, jeweils lesbare Karten sichtbar. Das ist verständlicher als ein technischer Gesamtprompt und verliert die Batch-Korrelation nicht, weil die gekürzte Batch-Kennung weiterhin in der Kopfzeile steht.
- Die nicht direkt betroffenen Bereiche (Zwischenprompt-Eingabe, Bytezähler, projektbezogener Prompt, Pause, Auditfilter) wirken unverändert; keine neue Modaliät oder Bedienreihenfolge entsteht.

## Text- und Lokalisierungsprüfung

- `TranscriptKindEvent` ist in `UiStrings.resx` als „Ereignis" und in `UiStrings.en.resx` als „Event" eingetragen.
- Die kuratierten Ereignistexte enthalten keine Steueranweisungen an den Agenten und keine internen Prompt-Grenzen. Fachliche Titel aus dem Ereignis bleiben sichtbar, weil sie für die Anwenderin den eigentlichen Erkennungswert tragen; Steuerzeichen werden entfernt.
- Die neutralen Legacy-Ersatztexte erklären ehrlich, dass ältere technische Aufzeichnungen nicht als Chat-Text dargestellt werden, statt eine nicht vorhandene Rekonstruktion vorzutäuschen.

## Nicht anwendbare Prüfpunkte

- Keine `RaiseUiActionRequested`-/Blazor-Handler-Prüfung erforderlich, weil keine UI-Aktion ergänzt wurde.
- Keine Mehrsprachen-Screenshotprüfung erforderlich: Die sichtbare Änderung ist ein einzelnes Typ-Label mit vorhandener Ressourceninfrastruktur; die deutsche reale Abnahme ist gesichtet.

Befunde: keine.
