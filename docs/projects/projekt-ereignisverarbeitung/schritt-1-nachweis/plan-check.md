# Plan-Gegenprüfung

Geprüft: `requirement.md`, `inventory.md` inkl. Detaildokumente, `plan.md`. Hinweis: Wegen fehlender Subagenten-Fähigkeit der Umgebung erfolgte diese Prüfung durch denselben Ausführer mit bewusst kritischem Abgleich gegen die Prüfliste (dokumentierte Abweichung).

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| 1. Pro Projekt aktivier-/deaktivierbar; bei deaktiviertem Projekt kein Ereignis orchestriert, keine Aufgabe gestartet — nachvollziehbar ausgewiesen, keine Endlosschleife | Ingestion-Filter (`SmartOrchestrationIngestionService`) mit Audit-Vermerk (`ingestion_project_disabled`, in der Audit-Einsicht sichtbar) + `Completed`-Transportende nach `PolicyRejected`-Präzedenz; UI-Umschalter in der Projekt-Detailansicht | Integrationstest 1 (Ablehnung+Audit, keine Aufnahme), Pull-Integrationstest 3 (Completed-Endmeldung an Server, keine Session-Benachrichtigung), E2E-Schalter-Szenario | Abgedeckt |
| 2. Bestands- und Neuprojekte starten deaktiviert; sicherer Default umgesetzt und dokumentiert; Opt-in je Projekt; Wechsel wirkt ohne App-Neustart | Migrations-`defaultValue: false` + CLR-Default + kein Setzen in `CreateAsync`; XML-Doku am Feld; UI-Schalter; Ingestion liest Flag pro Ereignis ohne Cache | Integrationstest 1 (Default `false` beim unverändert geseedeten Projekt), Test 2b (`IngestAsync_ShouldFollowFlagChanges_WithoutRestart`), Test 4 (Persistenz/Default), E2E-DB-Nachweis nach `CreateAndOpenProject` | Abgedeckt |
| 3. Schalter greift unabhängig vom globalen Smart-Modus-Zustand: bei aktiviertem Smart-Modus wird ein deaktiviertes Projekt niemals verarbeitet | Filter sitzt in der Ingestion, die nur im Smart-Modus überhaupt läuft — die Konstellation „Smart-Modus global an, Projekt aus" ist genau der geprüfte Pfad | Pull-Integrationstest 3 (Fixture aktiviert Smart-Modus explizit) | Abgedeckt |

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Schalter sehen, verstehen, umschalten, Zustands- und Persistenzwirkung erkennen (AK 1+2, UI-Teil) | Integration in die konsolidierte Methode `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`: Default-Nachweis, Umschalten in beiden Richtungen, Erfolgsmeldung, DB-Persistenz, `AssertWithinWindow`-Geometrie, Screenshot inkl. Sichtprüfung | Abgedeckt |
| Filterwirkung an der Ingestion | Kein UI-Fluss (systemseitige Verarbeitung) — Abdeckung über Integrationstests 1/2b/3, keine E2E-Pflicht | Nicht erforderlich mit Begründung |

## Prüflisten-Abgleich (Einzelpunkte)

- **Scope-Klärung vollständig** (Verarbeitungseinheit, Auslöser, Wirkung, fehlende Objekte): vorhanden und konsistent mit `requirement.md`. ✔
- **Scope-Ausschlüsse mit Status und Begründung:** drei Ausschlüsse, alle mit Status `bestätigt` und Begründung. Anmerkung: Zwei der Bestätigungen beruhen auf der delegierten konservativen Entscheidungsregel statt auf direkter Anwenderbestätigung — das ist in diesem Auftrag ausdrücklich so vorgegeben (Abschlussbericht stellt sie zur Nachbestätigung). Keine Plan-Lücke. ✔
- **Vollständiger Happy Path** vom Nutzer-Auslöser bis zur sichtbaren Wirkung: Akzeptanzszenario 1 vorhanden, inkl. Audit-Sichtbarkeit und Transportende. ✔
- **Ausgangszustände mit fehlenden Objekten:** Akzeptanzszenario 2 (Bestandsdaten ohne Spalte → Migration) und Neuanlage-Default abgedeckt. ✔
- **Warte-/Async-Situationen:** Der Pull-/Lease-Mechanismus ist adressiert (Completed statt Retry; Lease-Ablauf-Semantik unverändert). ✔
- **Aktionswirksamkeit:** Der Umschalt-Button ist an `IsOrchestrationSectionVisible` gekoppelt und ruft einen verdrahteten Command mit Persistenz und Erfolgsmeldung — keine wirkungslose Aktion; Fehlerfall als verständliche Meldung. ✔
- **Eingabe interner Kennungen:** entfällt — reine Umschaltaktion am bereits geöffneten Projekt, keine Auswahl/Identifikation durch den Anwender. ✔
- **Betroffene bestehende Tests vollständig benannt:** 10 Tests in `SmartOrchestrationIngestionServiceTests`, Fixture von `SmartWorkOrderPullServiceTests`, E2E-Seed in `E2E_ProjectOrchestration.cs` — alle drei Fixtures im Plan als Opt-in-Anpassung genannt. Negativnachweis: `grep -l "SmartOrchestrationIngestionService\|SmartIngestionResult"` über `src/Softwareschmiede.Tests` und `src/Softwareschmiede.IntegrationTests` ergab genau diese zwei Testdateien; E2E-Seeds betreffen nur `E2E_ProjectOrchestration.cs` (`grep SeedOrchestrationFixture`). ✔
- **Testdaten/Fixtures:** vorhandene Fixture-Infrastruktur reicht; keine neuen externen Hilfsmittel nötig. ✔
- **Geometrische Assertions für neue UI-Blöcke:** im E2E-Szenario explizit gefordert. ✔
- **Externe Schnittstellen:** Der `SmartIngestionResult`-Record ist intern; keine MCP-/API-Vertragsänderung. Die Server-Endmeldung verwendet den bestehenden `Completed`-Vertrag — keine strengere clientseitige Validierung. ✔
- **Enum-Änderungen:** keine neuen Enum-Mitglieder; `EnumCoverageTests` existiert in diesem Projekt nicht (inventarisiert). ✔
- **resx-Regel:** nicht anwendbar — App besitzt keine resx-Infrastruktur; Plan folgt dem bestehenden Muster (inventarisiert). ✔
- **Backup-Vollständigkeit:** nicht anwendbar — kein Benutzer-Backup-Mechanismus im Projekt (inventarisiert). ✔
- **Konventions-/Querschnittsänderung:** liegt nicht vor; keine `querschnitt.md`. ✔

## Hinweise

- Die Platzierung des Filters hinter dem Verifikations-Fallback ist im Plan begründet (Erhalt der `NotApplicable`-Semantik) und wurde bei der Prüfung gegen die Ingestion-Reihenfolge verifiziert: Die Alias-Kandidatenprüfung erfolgt vor der Provider-Verifikation; eine projektbedingte Ablehnung vor der Verifikation könnte eine eigentliche Nichtzuständigkeit als Ablehnung statt als Freigabe abschließen — der Plan vermeidet das korrekt.
- Die Aufgaben-Tabelle (`projekt-ereignisverarbeitung-schritt-1-projekt-schalter-tasks.md`) enthält alle Einzelaufgaben inkl. des nachträglich ergänzten Tests 2b (Zeile 17).
