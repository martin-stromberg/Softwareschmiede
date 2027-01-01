# Umsetzungsplan — Schritt 9

## Zielbild

Das Gesamtsystem wird ohne neue fachliche Steuerfunktion gehärtet: Retention wird automatisch erzwungen, bleibt mit Neuverarbeitungsschutz und Recovery konsistent, und die bereits in Schritten 1–8 gebauten Recovery-/Mischstandsmechanismen werden test- und dokumentationsseitig als Gesamtmatrix abgenommen.

## Akzeptanzszenarien

### 1. App-seitige Retention

**Ausgang:** Ein Projekt enthält abgeschlossene Orchestrierungsereignisse mit Rohpayloads, offene Ereignisse und Audit-Einträge unterschiedlichen Alters.

**Ablauf:** Der automatische App-Retentiondienst läuft.

**Wirkung:**
- Abgeschlossene Ereignisse mit `CompletedUtc` älter als 30 Tage werden mitsamt normalisierter und roher Payload physikalisch entfernt.
- Offene (`Pending`/`Delivered`/`Processing`) und jüngere abgeschlossene Ereignisse bleiben unverändert.
- Audit-Einträge mit `TimestampUtc` älter als 90 Tage werden entfernt; jüngere bleiben erhalten.
- Die Verarbeitungsmarken der entfernten Ereignisse bleiben als minimale inhaltsfreie Dedup-Daten erhalten.

### 2. Retentionfester Neuverarbeitungsschutz

**Ausgang:** Ein smart verarbeitetes Ereignis wurde per Retention physikalisch entfernt; später erzeugt ein langer Serverrückstau/Reconciliation nach Rückwechsel einen klassischen Auftrag mit demselben EventKey oder derselben DeliveryId.

**Ablauf:** Der klassische Work-Order-Eingang verarbeitet den Auftrag.

**Wirkung:** Es entsteht kein zweites Kernereignis, keine Aufgabe und keine Doppelaktion; der Auftrag wird als bereits verarbeitete, abgeschlossene Dedup-Entscheidung behandelt. Ein davon verschiedenes, smart nie verarbeitetes Ereignis wird weiterhin klassisch normal verarbeitet. Im umgekehrten smarten Pfad wird ein bereits markiertes Ereignis idempotent transportseitig abgeschlossen statt erneut durable inhaltlich aufgenommen und zugestellt zu werden.

### 3. Serverseitige Webhook-Rohpayload-Retention

**Ausgang:** `GitHubWebhookDeliveries` mit `ReceivedUtc` älter bzw. jünger als 30 Tage.

**Ablauf:** Der automatische Server-Retentiondienst läuft.

**Wirkung:** Bei alten Webhook-Eingangsbelegen wird der gespeicherte `RawPayload`-Inhalt nach 30 Tagen entfernt; die inhaltsfreie Delivery-Zeile mit Delivery-ID, technischen Metadaten, SHA-256 und Trunkierungsflag bleibt als Deduplizierungs- und Wiederholungsschutz erhalten. Jüngere Rohpayloads bleiben unverändert. Offene Transportaufträge bleiben von jeder Retention unberührt.

### 4. COPILOT_HOME-Retention

**Ausgang:** Ein kontrolliertes Orchestrierungs-Session-Ende oder ein verwaistes Sessionverzeichnis ohne zugehörige aktive Session.

**Ablauf:** Kontrollierter Abschluss bzw. App-Retentionlauf.

**Wirkung:** Beim kontrollierten Ende wird das Sessionverzeichnis erst entfernt, nachdem Teardown und der durable Abschluss des Übergangs erfolgt sind. Verwaiste Verzeichnisse werden frühestens nach 7 Tagen seit letzter Änderung entfernt. Aktive Hosts und Verzeichnisse mit persistierter SessionId werden nie entfernt.

### 5. Recovery-/Mischstandsmatrix

**Ausgang:** Die in Schritten 1–8 eingeführten durable Speicher, Pull-Verträge, Consumer-Trennung und Host-Recovery bestehen.

**Ablauf:** Ausführung der fokussierten Unit-/Integrationstests plus stabiler Lane.

**Wirkung:** Matrix ordnet jedem Schritt-9-Recoveryszenario und jeder Mischstandsanforderung konkrete grüne Testnachweisdateien zu; fehlende Umgebungsnachweise werden nicht grün geschönt, sondern als Blocker benannt.

### 6. Nicht-Ziel- und manuelle Regression

**Ablauf:** Repoweite Architektur-/Vertragstests und gezielte Tests bestehender manueller WorkItem-Pfade.

**Wirkung:** Nachweis, dass nur die eigene persistierte SessionId an `session/load` gelangt, kein MCP-Werkzeug fremde SessionIds akzeptiert, keine eigene Langzeitkomprimierung existiert, manuelles Beenden/Löschen von Aufgaben unverändert funktioniert und PR-Ablehnen nicht als neue App-Fähigkeit implementiert wurde.

### 7. FlaUI-Nachweis

**Ablauf:** Zunächst kurze Umgebungsprobe. Ist die Desktopsitzung eingabefähig, synchroner Lauf des konsolidierten E2E `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`.

**Wirkung:** Bei erfolgreichem Lauf werden Ergebnis und Screenshots/Sichtprüfung dokumentiert. Bei weiterhin gesperrter/nicht eingabefähiger Sitzung wird kein falscher Erfolg behauptet; der Blocker wird in `test-results.md` und an den Parent gemeldet.

## Arbeitspakete

1. **App-Retention implementieren**
   - Neues Entity `ProjectOrchestrationProcessedEventMarker` samt EF-Migration und eindeutigen Indizes.
   - Marker in `ProjectOrchestrationEventStore.IngestAsync` atomar mit der durable Aufnahme schreiben.
   - Neuer `OrchestrationRetentionService`/HostedService: Audit 90 Tage, abgeschlossene Events 30 Tage, verwaiste Sessionverzeichnisse 7 Tage.
   - Kontrolliertes Session-Ende löscht nach Teardown das Sessionverzeichnis.
   - Klassischer und smarter Eingang prüfen Marker als exakte Verarbeitungsidentität.

2. **Server-Retention implementieren**
   - Store-/Service-Logik zum Scrubben der `RawPayload`-Inhalte von `GitHubWebhookDeliveries` älter als 30 Tage unter Erhalt der inhaltsfreien Dedup-/Nachweisdaten.
   - Eigenen providerbezogenen Hintergrunddienst einhängen; Tests für Grenzalter, Payloadlöschung und Erhalt der Deduplizierungsmetadaten.

3. **Härtungs- und Vertragstests ergänzen**
   - Retention-, Mischstands-/Wire-, Nicht-Ziel-/Architektur- und manuelle Regressionstests konsolidiert ergänzen.
   - Keine künstliche Aufsplittung zeitintensiver FlaUI-Tests.

4. **Abnahmematrix und Dokumentation**
   - `docs/help` um Retention, Recovery, Mischstände, Sicherheitsmodell, GitHub-App-Migration und manuelle Eingriffe ergänzen/aktualisieren.
   - README, Release Notes und `changes.log` aktualisieren.
   - Vollständige Matrix den Issue-Kriterien zu konkreten Nachweisen zuordnen.

5. **Verifikation**
   - Vollbuild.
   - `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`.
   - Integrationstestprojekt und StatusServer-Tests synchron.
   - `dotnet format Softwareschmiede.slnx --verify-no-changes`.
   - FlaUI-Umgebungsprobe und ggf. konsolidierter E2E synchron, niemals im Hintergrund.

## Offene Punkte

Keine.

## Scope-Ausschlüsse

Alle Ausschlüsse aus `requirement.md` sind bereits durch Auftrag/Plan bestätigt.
