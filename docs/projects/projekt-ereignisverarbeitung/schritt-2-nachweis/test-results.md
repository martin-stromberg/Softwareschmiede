# Testergebnisse — Schritt 2

## Testlane

`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests` (nach vollständigem Build, synchron/foreground):

**Bestanden! — Fehler: 0, erfolgreich: 607, übersprungen: 4, gesamt: 611** (Stand nach der Befundkorrektur B1/B2 der unabhängigen Abnahme, Runde 1)

Die 4 Übersprungenen sind die bekannten Live-Protokolltests (`GitHubDiscoveryLiveProtocolTests`, benötigen echte GitHub-Credentials — vorbestandenes, gewolltes Skip-Verhalten).

Vollständiger Solution-Build (`dotnet build Softwareschmiede.slnx`): **0 Warnungen, 0 Fehler**.
Format-Gate (`dotnet format Softwareschmiede.slnx --verify-no-changes`): **sauber**.

## Abdeckung der Akzeptanzszenarien

| Test | Nachweis | Ergebnis |
|------|----------|----------|
| T1 (AK1) Backfill holt verpasste Aufträge nach | `GitHubWebhookBackfillServiceTests.BackfillNeverCrossesWatermarkAndIsIdempotent` (+ Abholbarkeit durch die bestehenden Pull-Endpoint-Tests über denselben Store) | ✅ |
| T2 (AK2) Nur Nach-Watermark-Belege, exakte Zählung | `BackfillNeverCrossesWatermarkAndIsIdempotent` — 3 Belege (vor Bereitstellung / vor Erstregistrierung / danach), genau 1 Auftrag | ✅ |
| T3 (AK2) Reconciliation-Scanfenster nicht vor Bereitstellung; keine Massenanlage | `GitHubWorkOrderReconciliationServiceTests`: `InitialScanWithoutCheckpointFloorsAtDeploymentWatermarkAndPreventsMassBackfill` (historischer Bestand mit 25 Alt-Ereignissen; assertiert den an die API gesendeten since-Wert 12:40 = Watermark minus Überlappung statt 11:55 = RepositoryLinkedUtc minus Überlappung; exakt 2 Aufträge, alle >= Watermark, keine Massenanlage), `ExistingCheckpointOverlapIsStillFilteredByDeploymentWatermark` (alter Checkpoint vor dem Watermark — das Fenster reicht nachweislich zurück (5 Kandidaten gesehen), der harte Kandidatenfilter lässt trotzdem nur die 2 Nach-Watermark-Kandidaten einstellen), `CandidateWatermarkFilterIsSharpPerConsumerKind` (consumer-art-scharf: Ereignis nach Classic-, aber vor Smart-Horizont wird nur für Classic eingestellt, nach beiden für beide, vor beiden für keine) | ✅ |
| T4 (AK3) Erprobungsereignisse 2026-12-20 nie nachgerüstet | explizit in `BackfillNeverCrossesWatermarkAndIsIdempotent` als Beleg `delivery-alt-erprobung` vom 2026-12-20 | ✅ |
| T5 (AK4) Token-Validierung ohne stillen Default + Änderungspfad | `AdminTokenTests` — fehlende/ungültige Art → Fehlerseite ohne Anlage; Bestätigungsseite, Checkbox-Pflicht, erfolgreiche Umhängung, widerrufene Tokens nicht änderbar | ✅ |
| T6 (AK5) Failed-Aufträge nie gelöscht | `ScmWorkOrderStoreTests.CleanupRetainedRemovesOnlyTerminalOrdersOlderThanThirtyDays` — erweitert: Failed über 30+100 Tage hinaus erhalten, Completed-Kontrolle gelöscht | ✅ |
| T7 (AK5) 401-Zähler + Fehlersicht | `GitHubWebhookEndpointTests` — Zähler=3 nach drei 401 (404 zählt nicht), `LastRejectedWebhookUtc` gesetzt; `EventErrorStatesPageSurfacesRejectionsAndFailedOrders` — HTML-Assertionen der Admin-Seite inkl. Anbindungsname und Auftrag | ✅ |
| T8 (AK6/AK7) MCP-Protokoll Ende-zu-Ende | `McpEndpointTests` — 401 ohne/mit ungültigem Token + WWW-Authenticate, Query-Token abgelehnt; mit dem konfigurierten Admin-Maschinentoken: initialize/tools/list (`trigger_update`)/tools/call über echtes JSON-RPC/Streamable-HTTP, install-Ablehnung ohne Downtime-Bestätigung | ✅ |
| T9 (AK8) Migration zerstörungsfrei | `ScmBackfillWatermarksMigrationTests` — Altbestand erhalten, Defaults 0/null, generiertes Skript ohne DROP-Operationen, Watermark-Service auf migrierter DB wirksam; zusätzlich `RepositoryIssueStatisticsMigrationTests` (repariert: Altbestand-Seeding jetzt schema-korrekt per RoSQL) | ✅ |
| T10 (AK9) Bestandssuite grün | gesamte Suite ohne Ausnahme grün | ✅ |

## Zur Laufzeit reparierte Befunde (Iteration 1)

1. `RepositoryIssueStatisticsMigrationTests`: Seeding der Anbindung nutzte das *aktuelle* EF-Modell gegen das Pre-Feature-Schema → auf schema-korrektes RoSQL umgestellt (gleiche Bestandsmethode wie die übrigen Seeds).
2. Retention-Test-Erweiterung: zweiter Seed kollidierte über die ServerSequence desselben Stroms → eigener Installations-Strom.
3. E2E-HappyPath und AdminTokenTests posteten ohne `consumerKind` → auf ausdrückliche Wahl umgestellt (beabsichtigte Verhaltensänderung).
4. MCP-Protokolltest: `isError` ist im Erfolgsfall optional → robuste Auswertung.
5. Fehlersicht-Test: HTML-Entity-Kodierung von Umlauten im `<h1>` berücksichtigt.

## Abdeckung der Review-Konsolidierung (Iteration 2)

| Befund | Test | Ergebnis |
|--------|------|----------|
| K1 — Trigger nur mit Admin-Maschinentoken | `McpEndpointTests.McpEndpointRejectsConsumerRelayTokens` (beide Consumer-Arten → 401), `McpEndpointIsFailClosedWithoutConfiguredAdminToken` (ohne `McpAdmin:Token` jede Anfrage 401), `McpEndpointServesTriggerUpdateToolOverRealProtocol` (Admin-Token erhält Zugang, ganzes Protokoll) | ✅ |
| W2 — Audit-Trail des Triggers | indirekt über den Protokolltest (Tool-Pfad inkl. Fingerabdruck-Ermittlung aus dem HttpContext); Logzeilen im Tool-Code reviewfest verdrahtet | ✅ |
| W3 — persistentes Installations-Rate-Limit | `McpEndpointTests.McpTriggerUpdateEnforcesInstallRateLimit` (Endpunkt-Pfad) + `UpdateTriggerRateLimiterTests` (Höchstzahl 3/h, rollierendes Fenster, Persistenz über Prozess-Neuinstanz) | ✅ |
| W4 — Backfill-Scan-Fortschritt | `GitHubWebhookBackfillServiceTests` — Scan-Cursor je Consumer-Art: `BackfillScanCursorIsPerConsumerKind`, `BackfillCountsUnreconstructableDeliveriesOnlyOnce`; erneute Läufe scannen den Bestand nicht erneut | ✅ |
| W5/U2 — Requeue/Dismiss-Handlungspfad | `ScmWorkOrderRequeueDismissTests` (atomarer Reset, Entfernung, harte Failed-Bindung, Endgültigkeit der Quittierung) + `GitHubWebhookEndpointTests.EventErrorStatesRequeueAndDismissFlows` (Endpunkt-Ende-zu-Ende: PRG-Schlüssel, Bestätigungsseite, Checkbox-Pflicht) | ✅ |
| M1/M2 — Ablehnungszähler atomar + nur GitHub-Format | `GitHubWebhookEndpointTests.Webhook_RejectionCounterIgnoresNonGitHubDeliveryFormats` (Scanner-Traffic zählt nicht, GitHub-formatige 401 zählt) | ✅ |
| M3 — Token-Erstanlagen-Race | `RelayTokenServiceTests.ConcurrentFirstTokenCreationOfSameKindSucceeds` — zwei gleichzeitige Erstanlagen derselben Art in getrennten Scopes/Datei-DB gelingen beide, Watermark genau einmal | ✅ |
| U4 — No-Op-Umhängung ehrlich gemeldet | `AdminTokenTests` — Umhängung auf die bereits aktive Art → `token-consumer-kind-unchanged` mit ehrlicher Meldung statt Erfolgsbehauptung | ✅ |

### Zur Laufzeit reparierte Befunde (Iteration 2)

1. `WatermarkFollowsGenerationsNotIndividualTokens`: Die Watermark wird seit M3 per atomarem SQL-Upsert am EF-Change-Tracker vorbei geschrieben — die Testlesezugriffe lieferten die veraltete getrackte Entität. Auf `AsNoTracking()` umgestellt (Testartefakt, kein Produktivfehler; Produktivcode nutzt scope-frische Kontexte).
2. Veralteter Kommentar in `RelayTokenService.CreateAsync` (Watermark/Token „in demselben SaveChanges") korrigiert — die Transaktionswirklichkeit und Selbstheilung steht jetzt im Kommentar.

## Abdeckung der Re-Review-Nachzügler (Iteration 3)

| Befund | Test/Nachweis | Ergebnis |
|--------|---------------|----------|
| N1 — 401-Ablehnungen am `/mcp` audit-protokollieren | `McpEndpointTests.McpEndpointRejectsMissingInvalidAndQueryTokens` wurde um harte Log-Assertions über einen echten im Test-Host verdrahteten `RecordingLoggerProvider` erweitert: exakt drei Warnungen für drei Ablehnungen, Unterscheidung `fehlend`/`ungueltig`, Remote-IP-Feld, Fingerabdruck des ungültigen Tokens, kein Token-Klartext — weder in formatierter Nachricht noch in strukturierten Logwerten (weder das ungültige noch das gültige Query-Token) | ✅ |
| N2 — Rate-Limit im Gleichzeitigkeitsfall hart machen und Aussage präzisieren | `UpdateTriggerRateLimiterTests`: Reservierungs-Höchstzahl, Freigabe nicht gestarteter Anläufe, rollierendes Fenster, Altbestand der ersten CSV-Generation, Neustart-Persistenz sowie `ConcurrentReservationsNeverExceedRateLimit` (zwölf parallele Reservierungen über unabhängige SQLite-Datei-Verbindungen → exakt drei erfolgreich, keine vierte). Endpunktbeleg unverändert über `McpEndpointTests.McpTriggerUpdateEnforcesInstallRateLimit`; Bedrohungsbetrachtung §3/§4 und `server/README.md` formulieren die atomare Gleichzeitigkeitssemantik sowie den konservativen Ausnahme-Rest ehrlich | ✅ |

Technische Klarstellung zu N2: Die Korrektur beschränkt sich nicht auf die Dokumentation. Das Tool reserviert den Installationsplatz nun vor dem Installationsanlauf; Zählung und Einfügung laufen in einer einzigen atomaren SQLite-Anweisung (`INSERT … SELECT`) mit je eindeutigem Einstellungsschlüssel. Nur eindeutig nicht gestartete Anläufe geben die Reservierung wieder frei; bei unklarem Ausnahmezustand bleibt sie konservativ bestehen. Kurze SQLite-Schreib-Lock-Konkurrenz wird begrenzt wiederholt, ohne die atomare Anwendungsentscheidung aufzuspalten.

## Hinweis zur Client-Testlane

Die vollständige Desktop-Testlane (`src/Softwareschmiede.Tests`) ist von diesem reinen
Server-Schritt nicht betroffen (keine Änderungen an `src/` außer bestehenden Contract-Referenzen);
der Solution-Build inklusive aller Client-Projekte ist fehlerfrei. AK10 (produktiver Nachweis)
ist per Projektplan eine externe Verifikation und nicht Teil dieser Lane.
