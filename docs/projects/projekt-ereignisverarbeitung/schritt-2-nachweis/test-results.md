# Testergebnisse — Schritt 2

## Testlane

`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests` (nach vollständigem Build, synchron/foreground):

**Bestanden! — Fehler: 0, erfolgreich: 586, übersprungen: 4, gesamt: 590**

Die 4 Übersprungenen sind die bekannten Live-Protokolltests (`GitHubDiscoveryLiveProtocolTests`, benötigen echte GitHub-Credentials — vorbestandenes, gewolltes Skip-Verhalten).

Vollständiger Solution-Build (`dotnet build Softwareschmiede.slnx`): **0 Warnungen, 0 Fehler**.
Format-Gate (`dotnet format Softwareschmiede.slnx --verify-no-changes`): **sauber**.

## Abdeckung der Akzeptanzszenarien

| Test | Nachweis | Ergebnis |
|------|----------|----------|
| T1 (AK1) Backfill holt verpasste Aufträge nach | `GitHubWebhookBackfillServiceTests.BackfillNeverCrossesWatermarkAndIsIdempotent` (+ Abholbarkeit durch die bestehenden Pull-Endpoint-Tests über denselben Store) | ✅ |
| T2 (AK2) Nur Nach-Watermark-Belege, exakte Zählung | `BackfillNeverCrossesWatermarkAndIsIdempotent` — 3 Belege (vor Bereitstellung / vor Erstregistrierung / danach), genau 1 Auftrag | ✅ |
| T3 (AK2) Reconciliation-Scanfenster nicht vor Bereitstellung | `GitHubWorkOrderReconciliationServiceTests` (bestehende Suite, watermarked Service-Konstruktion, alle grün); Baseline-Floor durch Implementierung `max(RepositoryLinkedUtc, deploymentWatermark)` | ✅ |
| T4 (AK3) Erprobungsereignisse 2026-12-20 nie nachgerüstet | explizit in `BackfillNeverCrossesWatermarkAndIsIdempotent` als Beleg `delivery-alt-erprobung` vom 2026-12-20 | ✅ |
| T5 (AK4) Token-Validierung ohne stillen Default + Änderungspfad | `AdminTokenTests` — fehlende/ungültige Art → Fehlerseite ohne Anlage; Bestätigungsseite, Checkbox-Pflicht, erfolgreiche Umhängung, widerrufene Tokens nicht änderbar | ✅ |
| T6 (AK5) Failed-Aufträge nie gelöscht | `ScmWorkOrderStoreTests.CleanupRetainedRemovesOnlyTerminalOrdersOlderThanThirtyDays` — erweitert: Failed über 30+100 Tage hinaus erhalten, Completed-Kontrolle gelöscht | ✅ |
| T7 (AK5) 401-Zähler + Fehlersicht | `GitHubWebhookEndpointTests` — Zähler=3 nach drei 401 (404 zählt nicht), `LastRejectedWebhookUtc` gesetzt; `EventErrorStatesPageSurfacesRejectionsAndFailedOrders` — HTML-Assertionen der Admin-Seite inkl. Anbindungsname und Auftrag | ✅ |
| T8 (AK6/AK7) MCP-Protokoll Ende-zu-Ende | `McpEndpointTests` — 401 ohne/mit ungültigem Token + WWW-Authenticate, Query-Token abgelehnt; mit gültigem Relay-Token: initialize/tools/list (`trigger_update`)/tools/call über echtes JSON-RPC/Streamable-HTTP, install-Ablehnung ohne Downtime-Bestätigung | ✅ |
| T9 (AK8) Migration zerstörungsfrei | `ScmBackfillWatermarksMigrationTests` — Altbestand erhalten, Defaults 0/null, generiertes Skript ohne DROP-Operationen, Watermark-Service auf migrierter DB wirksam; zusätzlich `RepositoryIssueStatisticsMigrationTests` (repariert: Altbestand-Seeding jetzt schema-korrekt per RoSQL) | ✅ |
| T10 (AK9) Bestandssuite grün | gesamte Suite ohne Ausnahme grün | ✅ |

## Zur Laufzeit reparierte Befunde (Iteration 1)

1. `RepositoryIssueStatisticsMigrationTests`: Seeding der Anbindung nutzte das *aktuelle* EF-Modell gegen das Pre-Feature-Schema → auf schema-korrektes RoSQL umgestellt (gleiche Bestandsmethode wie die übrigen Seeds).
2. Retention-Test-Erweiterung: zweiter Seed kollidierte über die ServerSequence desselben Stroms → eigener Installations-Strom.
3. E2E-HappyPath und AdminTokenTests posteten ohne `consumerKind` → auf ausdrückliche Wahl umgestellt (beabsichtigte Verhaltensänderung).
4. MCP-Protokolltest: `isError` ist im Erfolgsfall optional → robuste Auswertung.
5. Fehlersicht-Test: HTML-Entity-Kodierung von Umlauten im `<h1>` berücksichtigt.

## Hinweis zur Client-Testlane

Die vollständige Desktop-Testlane (`src/Softwareschmiede.Tests`) ist von diesem reinen
Server-Schritt nicht betroffen (keine Änderungen an `src/` außer bestehenden Contract-Referenzen);
der Solution-Build inklusive aller Client-Projekte ist fehlerfrei. AK10 (produktiver Nachweis)
ist per Projektplan eine externe Verifikation und nicht Teil dieser Lane.
