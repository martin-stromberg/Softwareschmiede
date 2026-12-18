# Testergebnisse – Schritt 4 (App-Datenhaltung/Integrität)

## Testlanes

| Lane | Ergebnis |
|---|---|
| Stabile Lane `dotnet test src/Softwareschmiede.Tests --filter "Category!=OsInterface"` (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, Sandbox-Bedingung) | **3289 erfolgreich / 0 fehlgeschlagen / 3 plattformbedingt übersprungen** |
| `dotnet test src/Softwareschmiede.IntegrationTests` | **472 erfolgreich / 0 fehlgeschlagen** |
| Vollständiger Build vor jeder Lane | erfolgreich, 0 Fehler |
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | sauber (Exit 0) |

## Neue Tests dieses Schritts

| Bereich | Tests | Inhalt |
|---|---|---|
| `RepositoryUniquenessTests` | 14 | Kanonisierung (HTTPS/SCP-SSH/Kurzalias/`.git`/Großschreibung, Plugin-Familien-Normalisierung, Fallback-Endform identisch zur Plugin-Form inkl. `EnsureDefaultHost`), Ablehnung bei Anlage/Import auch gegenüber archivierten Projekten und konfliktmarkierten Zeilen, Konfliktaufzählung/-auflösung |
| `OrchestrationPromptTests` | 12 | 64-KiB-Grenze bytegenau inkl. Multibyte, Ablehnung statt Trunkierung mit Werterhalt, globale Entität mit Hash/`UpdatedUtc` und Nachweis „nichts in `AppSetting`", 20.000-Zeichen-Prompt jenseits des AppSetting-Limits, Projekt-Prompt/SessionId/Pause-Roundtrip, 128-Zeichen-Kennungsgrenze |
| `ProjectOrchestrationEventStoreTests` | 11 | Neustartfestigkeit über zwei DbContext-Generationen, monotone lückenlose Sequenz je Projekt (eigener Sequenzraum), Dedup ohne Lücke, 256-KiB-Trunkierung mit Pre-Truncation-SHA-256 ohne zerrissene Multibyte-Zeichen, Batch-Lifecycle mit Sequenzreihenfolge und 32er-Obergrenze, Retention nur für Abgeschlossene |
| `ProjectOrchestrationAuditServiceTests` | 7 | Pflichtfelder inkl. normalisierter Repository-Korrelation, Kennungsgrenzen, Batch-/Projekt-Abfragen, FK-Scoping |
| `ScmWorkOrderEventIngestionServiceTests` (+2 neu) | 12 | Bestand unverändert grün plus: Mehrfachzuordnung → Failed-Konfliktdiagnose statt `candidates[0]`; konfliktmarkierter Einzelkandidat → „nicht eindeutig zugeordnet" |
| `ProjectOrchestrationDataMigrationTests` (IntegrationTests) | 8 | Migration scheitert nicht an Mehrfachzuordnungen; HTTPS/SSH/Kurzalias-Backfill einheitlich; Idempotenz; Konfliktauflösung hebt Markierung auf; gefilterter Index lehnt neue Duplikate ab und nimmt Konfliktzeilen aus; Schema-/Down-Test; Sequenz-/EventKey-Eindeutigkeit je Projekt |
| `E2E_RepositoryUniqueness` (FlaUI, OsInterface) | 1 konsolidierter Lifecycle (3 Phasen, 1 Neustart) | siehe unten |

## Konsolidierter E2E-Lauf mit Screenshots

Ein einziger FlaUI-Test (`E2E_RepositoryUniqueness.RepositoryUniqueness_Lifecycle`, 28 s) prüft ohne Reduzierung der Aspekte:

1. **Verständliche Ablehnung:** Doppelte Zuordnung zum zweiten Projekt wird am neuen Fehlerbanner der Projektdetailansicht abgelehnt; Meldung nennt beide Projekte — `evidence/01-doppelzuordnung-abgelehnt.png`.
2. **Altbestand-Backfill über echten App-Neustart:** Simulierter Altbestand (kanonische Schlüssel entfernt, Duplikat ergänzt) wird beim Neustart kanonisiert und beidseitig konfliktmarkiert (DB-verifiziert); die Konflikt-Kachel erklärt die Lage — `evidence/02-konflikt-sichtbar.png`; Auflösung über „Zuordnung entfernen" mit Rückbestätigung — `evidence/03-konflikt-aufgeloest.png`; die verbleibende Zeile ist danach DB-verifiziert konfliktfrei.
3. **Anhaltende Eindeutigkeit:** Erneute Doppelzuordnung nach der Auflösung wird weiterhin verständlich abgelehnt — `evidence/04-eindeutigkeit-nach-aufloesung.png`.

## Dokumentierte Sichtprüfung

Die vier Screenshots wurden manuell gesichtet (siehe `review-usability.md`): Banner vollständig lesbar, Konflikt-Kachel prominent mit Erklärung und Auflösungsweg, Rückbestätigung benennt den Erhalt des Repositories, Ablehnung nach Auflösung nennt das korrekte andere Projekt.

## Klassischer Modus

Unverändert: Die einzige Verhaltensänderung am klassischen Verarbeitungsweg ist die geforderte Konfliktdiagnose statt stiller `candidates[0]`-Willkür; alle übrigen Bestandstests laufen unverändert grün.
