# Umsetzungs-Review gegen den Plan – Schritt 4

Durchgeführt im selben Agentenkontext (dokumentierte Abweichung: keine verschachtelten Subagenten in dieser Umgebung verfügbar).

## Umsetzung der Planabschnitte

| Planabschnitt | Umsetzung | Status |
|---|---|---|
| §1 Schema: `CanonicalAddress`/`UniquenessConflict` + gefilterter Unique-Index, Projekt-Felder, `OrchestrationPrompts`, `ProjectOrchestrationEvents`, `ProjectOrchestrationAuditEntries` | Migration `20261213053406_AddOrchestrationDataFoundations` per `dotnet ef migrations add`; alle Indizes/Felder wie geplant | erfüllt |
| §2 Eindeutigkeit + Backfill + Ingestion-Fix | `RepositoryCanonicalizer`/`RepositoryUniquenessService` (inkl. `EnsureDefaultHost`-Stabilisierung der Fallback-Endform), Start-Backfill in `App.xaml.cs`, Failed-Konfliktdiagnose statt `candidates[0]` | erfüllt |
| §3 Services: Prompts (64 KiB, keine AppSettings), Projekt-Orchestrierungsdaten, EventStore, Audit | `OrchestrationPromptValidator`/`OrchestrationPromptService`/`ProjectOrchestrationService`/`ProjectOrchestrationEventStore`/`ProjectOrchestrationAuditService` | erfüllt |
| §4 UI: verständliche Ablehnung, Konfliktsichtbarkeit, Auflösung | Fehlerbanner in Projektdetailansicht ergänzt (zuvor nicht vorhanden — Usability-Lücke), Konflikt-Kachel, „Zuordnung entfernen" mit Rückbestätigung und service-seitiger Neubewertung | erfüllt |
| §5 Tests: Unit/Service, Migration mit Altbeständen, E2E konsolidiert + Screenshots | 44 neue Service-/Unit-Tests, 12 Ingestion-Tests (inkl. 2 Konflikttests), 8 Migrationstests, 1 konsolidierter FlaUI-E2E-Lifecycle-Test (3 Phasen, ein Neustart) mit 4 Screenshots | erfüllt |

## Abweichungen vom Plan

- **Kanonisierungs-Stabilisierung (`EnsureDefaultHost`):** Im Lauf entdeckt und behoben — der generische Fallback ergänzte den Standardhost bei Kurzaliasen nicht, sodass Schlüssel von der Plugin-Verfügbarkeit abhingen. Die Korrektur verstärkt die Plananforderung „Fallback-Endform identisch zur Plugin-Kanonisierung", ändert den Plan nicht inhaltlich.
- **Fehlerbanner Projektdetailansicht:** Nicht explizit im Plan, aber notwendige Bedingung für das Akzeptanzkriterium „an der Oberfläche verständlich abgelehnt" — ohne Banner wäre jede Ablehnung unsichtbar gewesen.
- **Reviews im eigenen Kontext** statt durch separate Unteragenten (Umgebungsrestriktion, hier dokumentiert).

## Ergebnis

Alle Planabschnitte sind umgesetzt; keine offenen Lücken gegenüber den Akzeptanzkriterien des Projektplans.
