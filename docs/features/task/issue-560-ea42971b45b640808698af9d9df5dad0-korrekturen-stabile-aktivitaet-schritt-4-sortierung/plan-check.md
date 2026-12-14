# Plan-Prüfung: Stabile Aktivitätssortierung im Datums-Modus

**Status: Plan vollständig**

## Prüfung gegen die Anforderung

| Anforderung | Im Plan abgedeckt |
|-------------|-------------------|
| SortTimestamp desc → Priority asc → Title asc → Id asc im Datums-Modus | Schritt 1 (Deskriptoren) + Unit-Test Schritt 6 |
| SortTimestamp aus LastActivityUtc, Fallback CreatedAt; LastCliStartUtc nur Diagnose | Schritte 2–4 inkl. Datenquelle |
| Datenquelle GetActiveWorkItemsAsync gleiche Sortierung | Schritt 4 + SQLite-Integrationstest |
| Statuswechsel-/Prozessende-/Antwort-Stabilität | E2E-Block Schritt 7 + Unit-Nachweise |
| Gruppierte Modi unverändert | Expliziter Scope-Ausschluss, keine Änderung, Bestandstests assertieren weiterhin die alte Staffel |
| Dokumentationskonsistenz inkl. enger Aktivitätsgrenze (Konsolen-Ausnahme) | Schritte 1, 3, 4, 5 (XML + Tooltips), Schritt 8 (Hilfe/README/Release Notes) |
| Testarten exakt wie Projektplan | Sortdeskriptor-Unit-Tests, Mapping-Test beider Zweige, Datenquellen-Tests (InMemory + SQLite), konsolidierter E2E ohne neue Einzelmethoden, Screenshot-Nachweis |

## Geprüfte Risiken

- Zeitstempel-Gleichstand durch ms-Persistenz: Tie-Break-Test mit identischem Zeitstempel gefordert und vorhanden.
- E2E-Determinismus: Sekunden-Spreizung der geseedeten Zeitlinie; Polling statt Einmalaufnahme wegen 5-s-Refresh.
- Die Prioritätsumkehr muss sichtbar bewiesen werden (laufende Aufgabe mit alter Aktivität hinter bereiter Aufgabe mit neuer Aktivität): im E2E-Seed bewusst verdrahtet.

Keine Lücken festgestellt.
