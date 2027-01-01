# Umsetzungsplan: Schritt 2 — Serverseitige Ereignisbereitstellung ohne lautlosen Verlust

Stand: 2026-12-21, Branch `projekt-ereignisverarbeitung-schritt-2-server-ereignisbereitstellung`
Eingaben: `requirement.md`, `inventory.md` (+ `inventory/querschnitt.md`), Projektplan Schritt 2 mit AK1–AK10
Basisbranch: `projekt-ereignisverarbeitung`

---

## Scope-Klärung

**Verarbeitungseinheit:** SCM-Arbeitsauftrag (`ScmWorkOrder`) je (Ereignis × Consumer-Art); Rohbeleg `GitHubWebhookDelivery`.
**Auslösende Ereignisse:** Webhook-Eingang, Token-Registrierung/-Änderung, periodische Hintergrunddienste, Admin-Aktionen, MCP-Aufruf.
**Wirkung:** Nachgerüstete abholbare Aufträge; ausdrückliche Token-Art; sichtbare Dauerfehler; maschinell auslösbares Update.
**Umgang mit noch nicht vorhandenen Objekten:** Verpasste Ereignisse werden aus den durable gespeicherten Rohbelegen (`GitHubWebhookDeliveries`) durch denselben Transformer rekonstruiert (wiederverwendet, nicht neu erzeugt); payload-geleerte Belege (Retention > 30 Tage) können nicht rekonstruiert werden und werden als erkannte, gezählte Grenze übersprungen (liegen per Horizontlogik praktisch immer vor dem Watermark).

### Scope-Ausschlüsse

| # | Ausschluss | Status |
|---|-----------|--------|
| 1 | Keine Client-Änderungen (WPF) — Schritt 2 ist rein serverseitig; clientseitige #586-Mängel sind Schritt 3. | bestätigt (Projektplan) |
| 2 | Nachrüstung payload-geleerter Rohbelege (Retention > 30 Tage) ist technisch unmöglich — wird als dokumentierte Grenze akzeptiert, nicht als Verstoß: Der Horizont (Bereitstellungszeitpunkt) liegt definitionsgemäß nie mehr als die eigene Laufzeit des neuen Stands zurück; die 30-Tage-Payload-Frist greift erst danach. | bestätigt durch Horizont-Logik (Detail im Lifecycle) |
| 3 | Manuelles Löschen/Bereinigen einzelner Failed-Aufträge über die Admin-UI ist nicht Teil dieses Schritts — die Aufträge bleiben persistent sichtbar. | offen → siehe unten |
| 4 | Push-Benachrichtigung (SignalR) an Clients bei nachgerüsteten Aufträgen — Clients pollen ohnehin minütlich; kein neuer Push-Kanal. | bestätigt (Bestandsarchitektur) |

Hinweis zu 3: als reine Komfortfrage ohne Projektplan-Bezug wird sie als Lifecycle-Detail entschieden: **kein Löschweg** — die Sichtbarkeit ist der Zweck; ein Löschweg würde den Endverlust durch die Hintertür wieder einführen. Damit entfällt die Anwender-Bestätigungspflicht (kein Ausschluss gegenüber einer naheliegenden Nutzererwartung, sondern Erfüllung der verlangten Sichtbarkeit).

## Offene Punkte

Keine — alle produktrelevanten Entscheidungen sind durch den Projektplan verbindlich vorgegeben (Horizont, Erprobungsereignisse, MCP-Trigger zwingend). Rein technische Detailfreiheiten („Detail im Lifecycle") werden hier getroffen und dokumentiert:

1. **Bestands-Token-Umgang (AK4):** Nachträgliche **Änderbarkeit** der Consumer-Art (statt nur geführter Neuanlage) — mit Pflichtbestätigung und Warnhinweis, weil die Änderung die Stream-Zuordnung des Tokens sofort umhängt. Widerruf+Neuanlage bleibt parallel möglich.
2. **Watermark-Generation:** Die Erstregistrierungs-Watermark je Consumer-Art wird persistent in einer neuen Tabelle `ScmConsumerKindWatermarks` geführt. Registriert wird sie, wenn ein Token einer Art entsteht/umgehängt wird, für die **kein weiteres aktives Token** existiert (Generationsbeginn). Widerruft der letzte Token einer Art und wird später ein neuer registriert, beginnt eine neue Generation (Watermark = neue Registrierung) — Ereignisse der tokenlosen Zwischenzeit sind nicht nachrüstungswürdig, weil die Art in dieser Zeit nicht aktiviert war.
3. **Bereitstellungs-Watermark:** `ServerSettings`-Schlüssel `ScmBackfillCapableSinceUtc`, einmalig beim ersten Start des nachrüstungsfähigen Stands durch `StatusServerDatabaseInitializer` gesetzt (nicht überschreibend). Effektiver Horizont je Art = max(Erstregistrierung, Bereitstellung).
4. **Failed-Sichtbarkeit:** Retention löscht nur noch `Completed`; `Failed`-Endstatus bleibt persistent und wird in einer neuen Admin-Ansicht „Ereignis-Fehlerzustände" (`/admin/events/errors`) gelistet — dieselbe Ansicht zeigt die Webhook-Ablehnungszähler je Anbindung.

## Architektur / Umsetzungsschritte

### A. Backfill-Horizont-Infrastruktur (AK1, AK2)

1. **Neue Entität `ScmConsumerKindWatermark`** (`Data/`): `ConsumerKind` (string, PK), `FirstRegisteredUtc`. EF-Migration (additiv).
2. **`ServerSettings`-Schlüssel `ScmBackfillCapableSinceUtc`** — Initializer setzt ihn einmalig beim Start.
3. **`RelayTokenService`**: Bei `CreateAsync` und neuem `ChangeConsumerKindAsync` Watermark-Generationslogik (s. Detail 2) in derselben Transaktion.
4. **`GitHubWebhookBackfillService`** (scoped, `GitHub/`):
   - `BackfillConsumerKindAsync(kind, ct)`: effektiven Watermark bestimmen; ohne Watermark-Zeile = keine Nachrüstung (Art noch nie registriert).
   - Scannt `GitHubWebhookDeliveries` mit `ReceivedUtc >= watermark` und nicht-leerem `RawPayload`, seitenweise in `ReceivedUtc`-Reihenfolge; transformiert über den vorhandenen `GitHubWebhookEventTransformer` mit synthetischem Source-Delivery-Key (`backfill/{deliveryId}`), ruft `TryAddPendingIfAbsentAsync` **nur für diese eine Consumer-Art**.
   - Harte Filterbedingung zusätzlich im Code (Defense-in-Depth): Belege mit `ReceivedUtc < watermark` werden nie verarbeitet — auch nicht bei Aufruferfehlern.
   - Ergebnis: gezählte Statistik (gescannt, nachgerüstet, übersprungen-unterstützt/nicht-rekonstruierbar).
5. **`ScmBackfillBackgroundService`** (hosted): Startlauf nach 60 s, dann alle 15 min; iteriert die aktivierten Consumer-Arten (`ListEnabledConsumerKindsAsync`) und ruft je Art die Nachrüstung. Trigger-Kanal (Singleton `ScmBackfillRequestSignal`, Semaphore/Channel): Token-Anlage/-Umhängung signalisiert einen Sofortlauf. Fehler einer Art isolieren den Lauf nicht für andere.
6. **Reconciliation-Härtung:** `GitHubWorkOrderReconciliationService` — zweifach:
   - **Initial-Baseline-Floor:** Der Fallback `LastScanUtc ?? RepositoryLinkedUtc` wird zu `LastScanUtc ?? max(RepositoryLinkedUtc, BereitstellungsWatermark)` — ein Erstscan startet niemals vor der Bereitstellung (die `RepositoryLinkedUtc`-Massenanlage-Falle). Bestehende fortschreitende Checkpoints (`LastScanUtc` vorhanden) laufen unverändert weiter — sie sind per Konstruktion massenanlagesicher (5-min-Überlappungsfenster) und verhindern einen Rückschritt der klassischen Aufholjagd bei kurzen Ausfällen.
   - **Kandidaten-Watermark-Filter (gleiche Watermark-Logik):** Beim Fanout eines Reconciliation-Kandidaten wird je Consumer-Art geprüft, ob `candidate.CreatedAtUtc >= effektiverWatermark(kind)` gilt — Aufträge für Ereignisse vor dem Art-Watermark entstehen auch innerhalb des Scanfensters nicht.
   - **Effektiver Watermark je Art:** `max(BereitstellungsWatermark, Erstregistrierung falls Watermark-Zeile existiert)`; fehlende Watermark-Zeile bei aktivierten Bestands-Tokens (vor der Migration angelegt) ⇒ allein der Bereitstellungs-Watermark.

### B. Token-Verwaltung (AK4)

7. `AdminEndpoints.PostToken`: fehlende **und** ungültige Consumer-Art → Validierungsfehler mit Kontext-Rendering; kein Silent-Default mehr. `AdminPagesComposer.AppendTokenCreateForm`: leere Platzhalteroption „— bitte ausdrücklich wählen —" ohne Vorauswahl + Erklärtext der beiden Arten.
8. **Nachträgliche Änderbarkeit:** `GET /admin/tokens/{id}/consumer-kind` (Bestätigungsseite mit Warnung: sofortige Stream-Umhängung, bestehende Pulls des bisherigen Streams werden fail-closed abgelehnt) + `POST` mit Pflichtbestätigung; `RelayTokenService.ChangeConsumerKindAsync`. Nur für nicht widerrufene Tokens.
9. Token-Liste: Consumer-Art ist bereits sichtbar (Spalte „Consumer"); ergänzt wird die Ändern-Aktion je gültigem Token.

### C. Fehlerzustands-Sichtbarkeit (AK5)

10. `ScmWorkOrderStore.CleanupRetainedAsync`: nur `Completed` werden nach 30 Tagen gelöscht; `Failed` bleibt persistent (Kommentar + Test).
11. `GitHubAppConnection`: neue Spalten `RejectedWebhookDeliveryCount` (long, Default 0) und `LastRejectedWebhookUtc` (nullable) — additive Migration. `GitHubAppConnectionService.RecordWebhookRejectionAsync` (best-effort, atomares Increment).
12. `GitHubWebhookEndpoints`: im 401-Pfad zusätzlich Zähler erhöhen — Antwortverhalten, Logging und Statuscode unverändert; Zählfehler dürfen die Antwort nicht verändern (best-effort try/catch).
13. **Neue Admin-Ansicht** `/admin/events/errors` (AdminOnly): listet (a) endgültig fehlgeschlagene Aufträge (`Status = Failed` und `AttemptCount >= MaxAttempts`) mit Repository, Ereignistyp, letztem Fehler, Versuchszahl — neueste zuerst, begrenzt (z. B. 200); (b) alle Anbindungen mit `RejectedWebhookDeliveryCount > 0` inkl. Zähler und Letzte-Ablehnung-Zeitpunkt; (c) erkennbare Signalisierung (Fehlerzustand visuell hervorgehoben). Navigations-Eintrag in `PageShell`-Admin-Navigation.

### D. Update-Trigger MCP-Endpunkt (AK6, AK7)

14. NuGet `ModelContextProtocol.AspNetCore` (2.5.0, MIT) zum Server-Projekt; `AddMcpServer().WithHttpTransport(stateless).WithTools<StatusServerUpdateTools>()`; `app.MapMcp("/mcp")`.
15. **Absicherung:** `UseWhen`-Middleware für `/mcp`-Pfad: Bearer-Relay-Token über `RelayTokenValidator` zwingend (gleiches Verfahren wie die bestehende maschinelle Admin-API `/api/admin/github-apps` = Anbindung an die bestehende Admin-Auth der Maschinenzugriffe); kein Query-Token; `WWW-Authenticate: Bearer` bei 401. Zusätzlich akzeptierte Alternative: Cookie-Admin-Session (Browser) wird nicht gebraucht und nicht unterstützt — dokumentiert.
16. **`StatusServerUpdateTools`** (`Update/`): MCP-Tool `trigger_update` — Parameter `install` (bool, default false) und `confirmDowntime` (bool, default false). Führt `CheckAndDownloadAsync` aus; bei `install && confirmDowntime` zusätzlich `StartInstallAsync(confirmDowntime: true)`. Rückgabe: strukturierter Ergebnistext (Outcome, Version, Status). Scoped-Dienstzugriff über `IServiceScopeFactory` pro Aufruf.
17. **Bedrohungsbetrachtung** als eigenes Dokument `docs/projects/projekt-ereignisverarbeitung/schritt-2-bedrohungsbetrachtung-update-trigger.md` (AK7): wer darf auslösen (Inhaber eines gültigen Relay-Tokens = bestehende Maschinen-Admin-Berechtigung), Angriffsfläche (internetexponierter Codeaustausch), Mitigationen (256-bit-Zufallstoken, Hash-Speicherung, TLS-Terminierung am Reverse Proxy, kein Query-Token, Downtime-Bestätigungsparameter, Update-Paket-Integrität durch msTools.Updater SHA-256-Manifest), Restrisiken.
18. **Auto-Update-Kanal Klärung:** `StatusServerUpdateChannel` prüfen — Pre-Release-Kanal existiert bereits; README dokumentiert die Konfiguration (Kanal `Prerelease` in den Server-Einstellungen); Produktivvorgabe dokumentiert, kein Code-Default-Eingriff (Kanalwahl bleibt Admin-Hoheit).

### E. Migrationssicherheit (AK8)

19. Neue Migration strikt additiv (neue Tabelle, neue Spalten mit Defaults/nullable). Test `MigrationAdditiveGuardTests`: reflektiert die `MigrationBuilder`-Operationen der neuen Migration und lehnt destruktive Operationen (Drop/Alter) ab.
20. Backup/Restore-Nachweis: dokumentiertes Verfahren (SQLite-Datei-Sicherung bei gestopptem bzw. WAL-konsistentem Server) + Test, der eine voll migrierte DB erzeugt, kopiert und aus der Kopie liest (Schemaversion + Bestandsdaten intakt). Abwärtskompatibilitäts-/Rollback-Betrachtung in `server/README.md` bzw. Deployment-Doku: Rollback auf alte Version mit migrierter DB ist sicher, weil ausschließlich additive Schemaänderungen (alte Version kennt neue Spalten/Tabelle nicht, ignoriert sie; SQLite erzwingt keine unbekannten Objekte).

### F. Dokumentation der Erprobungsereignis-Entscheidung (AK3)

21. `docs/projects/projekt-ereignisverarbeitung/schritt-2-entscheidungen.md`: verwaiste Erprobungsereignisse vom 2026-12-20 bleiben unverarbeitet (Erprobung manuell abgeschlossen); Horizont-Definition; Generationslogik; pending-verification-Registrierung des direkten Server-Zugangs (AK6-Übergang).

## Tests (Server-Testsuite, xunit v3 + WebApplicationFactory)

Akzeptanzszenarien (Happy Path jeweils vom Auslöser bis zur sichtbaren Wirkung):

- **T1 (AK1):** Webhook-Eingang ohne Smart-Token → danach Smart-Token registriert → zweites Ereignis geht verloren simuliert (direkt als Delivery ohne Smart-Auftrag geseeded bzw. Fanout-Lücke durch Reihenfolge) → Backfill-Lauf → Smart-Auftrag existiert und ist über `GET /pending` mit Smart-Deklaration abholbar.
- **T2 (AK2):** Historischer Datenbestand: Deliveries mit `ReceivedUtc` weit vor Watermark (z. B. Tage vorher) + vereinzelte nach dem Watermark → Backfill erzeugt **ausschließlich** Aufträge für die Nach-Watermark-Belege (exakte Zählung); kein einziger Auftrag für Altdaten.
- **T3 (AK2):** Reconciliation: Checkpoint `LastScanUtc = null`, `RepositoryLinkedUtc` weit in der Vergangenheit → Scanfenster-Since liegt nicht vor dem Bereitstellungs-Watermark (Mock-API-Client protokolliert `since`).
- **T4 (AK3):** Verhaltensnachweis = T2 (Ereignisse vor Watermark, also auch die Erprobungsereignisse vom 2026-12-20, werden nie nachgerüstet) + Doku-Artefakt.
- **T5 (AK4):** POST `/admin/tokens` ohne `consumerKind` → Fehlerseite, kein Token angelegt; mit ungültigem Wert → Fehler; mit explizitem `SmartOrchestration` → Token mit dieser Art. Änderungspfad: Bestätigungsseite + POST ändert die Art; ohne Bestätig-Checkbox keine Änderung.
- **T6 (AK5):** Auftrag in `Failed`-Endstatus mit `UpdatedUtc` älter als 30 Tage → Retention-Lauf löscht ihn nicht (Completed-Kontrolle wird gelöscht).
- **T7 (AK5):** Webhook mit falscher Signatur → 401 (unverändert) + Zähler der Anbindung erhöht + `LastRejectedWebhookUtc` gesetzt; Admin-Seite `/admin/events/errors` zeigt Zähler und fehlgeschlagene Aufträge (HTML-Assertion).
- **T8 (AK6/AK7):** `/mcp` ohne Token → 401; mit ungültigem Token → 401; mit gültigem Relay-Token → MCP `initialize` + `tools/list` zeigt `trigger_update`; `tools/call` mit hermetischem Update-Subsystem liefert Ergebnis ohne Exception. Echter Protokollaufruf per JSON-RPC/HTTP (Streamable HTTP) — keine reinen Unit-Tests des Tools.
- **T9 (AK8):** Migrations-Guard (keine destruktiven Operationen) + Backup/Restore-Kopitest.
- **T10 (AK9):** gesamte bestehende Suite unverändert grün.

## Reale End-to-End-Abnahme

Die Serveranwendung wird real als Prozess gestartet (oder via WebApplicationFactory-gehostetem Testserver mit realem HTTP — die Factory fährt die Anwendung vollständig inkl. Migrationen, Hintergrunddienste sind hermetisch) und die Szenarien T1/T7/T8 über echte HTTP-Aufrufe durchgespielt: Webhook POST mit HMAC-Signatur → Token-Anlage über echte Admin-Session → MCP-Aufruf über echtes Protokoll. Die Admin-Seiten werden als HTML ausgeliefert und auf die Fehlerzustands-Anzeige geprüft. Screenshots: server-gerenderte HTML-Seiten werden als HTML/Text verifiziert (kein Browser-UI-Framework im Server); falls die Umgebung keinen Browser-Render zulässt, gilt die HTML-Strukturprüfung als Abnahme der Ansicht — dokumentiert.

## Querschnittsliste

Siehe `inventory/querschnitt.md` — alle Verwendungsstellen der geänderten Muster sind dort erfasst; insbesondere wird der fail-closed-Pfad `ScmWorkOrderEndpoints` bewusst **nicht** verändert (AK9).

## Deployment-/Externe-Verifikation (AK10-Vorbereitung, nicht Teil der lokalen Umsetzung)

- Update-Weg: neue Server-Version als Pre-Release auf GitHub; produktiver Server bezieht über `msTools.Updater` — der MCP-Trigger stößt den Abruf bedarfsausgelöst an.
- `pending-verification.md` des Projekts wird um die externen Nachweise ergänzt (AK6-Extern, AK10) — der direkte Server-Zugang des Projektagenten wird als zeitweilig ausstehender Verifikationsweg registriert.
