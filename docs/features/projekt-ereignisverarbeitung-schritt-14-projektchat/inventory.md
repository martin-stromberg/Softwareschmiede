# Bestandsaufnahme

Datum: 2026-12-26. Detailnachweise: `inventory/chat-bestand.md`, `inventory/schritt10-artefakte.md`, `inventory/schritt9-erprobung.md`.

## Ausgangscode

1. **Aufgaben-Chat vorhanden, aber live-gekoppelt:** `AcpSessionControl` ist bereits die vom Anwender gewünschte Designreferenz. Die Verlaufslogik liegt jedoch in `AcpSessionViewModel` zusammen mit Live-Session-Zuständen; Strg+Enter hängt konkret an diesem ViewModel.
2. **Durable konsolidierte Datenquelle vorhanden:** Schritt 13 liefert `ProjectOrchestrationTranscriptEntries` mit konsolidierten Text-/Tool-Karten, kuratierten Ereigniszeilen, Turn-/Sequenz-/Korrelations- und Sessionmetadaten. `ProjectOrchestrationInsightService.ListTranscriptAsync` ist der zentrale Lesezugriff inklusive Altdaten-Kompatibilität.
3. **Timeline vorhanden und verbindlich zu ersetzen:** `ProjectDetailView.xaml` enthält eine eigene Timeline-`ListBox`; `OrchestrationDisplayItems.cs` bildet die Timeline-Projektion; `Transcript*` Theme- und resx-Artefakte existieren nur für diese Darstellung.
4. **FIFO-Fachlogik vorhanden:** `ProjectOrchestrationUserPromptService` validiert und speichert durable. Der bisherige UI-Pfad ist ein separates Eingabefeld in der Projektansicht, nicht das Aufgaben-Chat-Control.
5. **Refresh/Synchronisation vorhanden:** Die Projektdetailansicht aktualisiert die Orchestrierungsdaten periodisch; `DisplayListSync` verhindert einfache Resets, ist aber für Fortschreibung plus gleichzeitiges Anhängen nicht ausreichend minimalinvasiv.
6. **Lokalisierung teilweise vorhanden:** Die Orchestrierungsoberfläche besitzt de/en-resx. Einige sichtbare Texte des gemeinsamen Chat-Controls sind noch hartkodiert deutsch und müssen bei erweiterter Wiederverwendung vollständig lokalisiert werden.

## Architekturfolgerung

Die geringste verbindlich sichere Lösung ist keine zweite Chatimplementierung, sondern eine dreiteilige Trennung:

- **Renderingkern:** datenquellen-neutrale Aufbereitung normalisierter `AcpSessionEvent`s in `AcpSessionEntry`s.
- **Neutrale Control-Schnittstelle:** `AcpSessionControl` bindet nur einen kleinen Präsentationsvertrag und kennt weder Live-ACP noch Projektpersistenz.
- **Zwei Datenquellen-ViewModels:** `AcpSessionViewModel` für Live-Aufgaben-Sessions; `ProjectOrchestrationChatViewModel` für durable Projekt-Transkripte und FIFO-only-Eingabe.

## Testbestand

- Umfangreiche `AcpSessionViewModelTests` und `AcpSessionControlTests` sichern die Aufgaben-Chat-Regression.
- Orchestrierungs-E2E ist konsolidiert in `E2E_ProjectOrchestration.cs`; timelinebezogene Selektoren müssen auf den Projektchat umgestellt werden.
- Schritt-10-Timeline-Tests sind nach der verbindlichen Entfernung nicht mehr zielführend und werden gelöscht bzw. durch Chat-/Sync-Tests ersetzt.

## Offene Punkte

Keine fachlich offenen Scope-Fragen. Technische Umsetzungsrisiken sind in `inventory/chat-bestand.md` benannt und im Plan mit Negativtests abgedeckt.
