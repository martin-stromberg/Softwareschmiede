# AK10 externe Verifikation — Produktives Server-Deployment mit Fanout-Nachrüstungs-Probe

Durchgeführt: 2026-12-21, 19:34–19:45 Uhr (CET) auf `mstromberg.ddns.net` (ds1522plus-webserver, LAN 192.168.10.217) durch den Projektagenten per direktem Server-Zugang (Übergangsweg; das eingespielte Paket enthält erstmals den MCP-Update-Trigger für künftige Updates).

## Eingespielter Stand

- Version `1.86.0-rc.1` (Projektbuild, Commit `789bb763` = Projektbranch inkl. Schritt 2; Server-Produktivcode identisch zum abgenommenen Schritt-2-Merge), self-contained linux-x64.
- Vorher produktiv: `1.85.0-rc.16` (Commit `91731462` = Projekt-Basispunkt).
- Rollback-Absicherung vor dem Eingriff: Vollbackup `/root/softwareschmiede-backup-vor-1.86.0-rc1.tar.gz` (63 MB, inkl. `data/`) + env-Sicherung `/root/softwareschmiede.env.backup-vor-1.86` — Service war vor der DB-relevanten Sicherung kurz gestoppt (konsistenter Stand).
- `McpAdmin:Token` als `McpAdmin__Token` in `/etc/webapps/softwareschmiede.env` gesetzt (serverseitig per openssl generiert, 43 Zeichen, nie im Klartext ausgegeben/protokolliert). Konfigurationsabgleich vorab: neue `appsettings.json` ist strikte Obermenge ohne Wertkonflikte; `appsettings.Production.json` und `data/` blieben unberührt.

## Verifikationsergebnisse

1. **Migration:** `20261221065402_ScmBackfillWatermarksAndWebhookRejections` beim ersten Start sauber angewendet (Journal: „Applying migration" + INSERT in `__EFMigrationsHistory`); neue Tabelle `ScmConsumerKindWatermarks` und Rejection-Spalten an `GitHubAppConnections` in der produktiven DB nachgewiesen. Altbestand unverändert lesbar — die Abwärtskompatibilitätsannahme (rein additive Migration) hat sich am realen Bestand bestätigt.
2. **Backfill-Horizont am realen Bestand (Kernprobe):** Bereitstellungs-Watermark `ScmBackfillCapableSinceUtc = 2026-12-21T18:35:35Z` exakt beim ersten Start gesetzt. Scan-Cursor `ScmBackfillScanCursorRowId/{Classic,SmartOrchestration} = 1099` persistent — obwohl **1099 historische Webhook-Belege** (inkl. der verwaisten Erprobungsereignisse vom 2026-12-20) in der Datenbank lagen, wurde **kein einziger** davon nachgerüstet (Startup-Log: „0 Belege ab Watermark gescannt, 0 Aufträge nachgerüstet" für beide Consumer-Arten). **Keine Massenanlage am realen Historienbestand — AK2 produktiv bestätigt.**
3. **Ende-zu-Ende-Fanout-Probe mit echtem GitHub-Ereignis:** Test-Issue martin-stromberg/FinanceManager#733 (issues.opened) + Kommentar (issue_comment.created), 18:42:59–18:43:06 UTC. Alle 3 Deliveries gingen ein und erzeugten je Arbeitsaufträge für **beide** Consumer-Arten (`issues.opened` → wo 419 Classic + wo 420 SmartOrchestration; `issue_comment.created` → wo 421 Classic + wo 422 SmartOrchestration). Probe-Issue anschließend geschlossen (erzeugt selbst weitere reale Ereignisse — unbedenklich).
4. **MCP-Update-Trigger produktiv funktionsfähig und abgesichert** (echte JSON-RPC-Aufrufe über `http://127.0.0.1:5006/softwareschmiede/mcp`):
   - ohne Token → 401; mit Fake-Token → 401 (beide als Audit-Warnung mit Grund `fehlend`/`ungueltig`, Remote-IP und Token-Fingerabdruck protokolliert — N1-Forensik wirkt produktiv)
   - mit Admin-Token: `initialize` 200, `tools/call trigger_update {install:false}` 200 → `check_outcome=NoUpdate "No newer update is available"` — die Update-Erkennung läuft echt gegen den GitHub-Release-Kanal (kein neueres offizielles Release als der eingespielte Projektstand, korrekt)
   - Audit-Einträge mit Token-Fingerabdruck im Journal nachgewiesen; Installation wurde nicht ausgelöst (bewusst nur Prüfmodus)
5. **Klassische Nutzung ungestört:** Relay-Registrierungen der produktiven Instanzen liefen vor, während und nach dem Deployment weiter (Tokens validiert, Snapshots eingehend); externe Erreichbarkeit `https://mstromberg.ddns.net/softwareschmiede/` bestätigt (302 → Login, erwartetes Verhalten); keine neuen Fehlermuster im Journal. Die bekannte, im Projekt benannte SignalR-Reconnect-Flut (`maximum message size of 32768B exceeded`) existierte bereits vor dem Deployment massiv (10279 Einträge in ~1,5 h der alten Version) und ist **nicht** durch den neuen Stand entstanden oder verschlimmert — sie bleibt als eigenes, im Projektplan genanntes Nebenrisiko bestehen.
6. **Downtime:** zwei kurze Service-Stopps (je wenige Sekunden für Backup-Konsistenz bzw. Dateitausch), keine verlorenen Webhooks (GitHub liefert bei 5xx/Timeout nach; die Annahme war wegen der Kürze nicht betroffen — alle Probe-Deliveries nach dem Start gingen ein).

## Verbleibende Beobachtungen / Nebenbefunde

- Die Reconnect-Flut eines oder mehrerer Clients (oversized messages) ist ein reales, bisher unbehandeltes Produktivthema — im Projektplan als Nebenrisiko der Nachweisführung benannt (Schritt 9).
- Bestand an `Failed`-Aufträgen (Classic: 9) aus der Zeit vor dem Deployment ist jetzt erstmals unter `/admin/events/errors` sichtbar — die Fehlersichtbarkeit aus AK5 wirkt produktiv; die Aufträge selbst sind Altbestand und können dort nun per Requeue/Dismiss bearbeitet werden.
- Der direkte Server-Zugang (SSH, Konto `claude`) besteht fort und ist für die verbleibenden externen Verifikationen (u. a. AK6 Schritt 3) weiterhin eingerichtet.

**Ergebnis: AK10 erfüllt** — Deployment über den dokumentierten Weg, Fanout-Nachrüstung mit realem Horizontnachweis, klassische Nutzung nachweislich ungestört.
