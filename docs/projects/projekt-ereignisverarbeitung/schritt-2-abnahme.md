# Abnahme — Entwicklungsschritt 2: Serverseitige Ereignisbereitstellung

**Abnahmerunde:** 2 (erneute unabhängige Abnahme nach Befundkorrektur)  
**Prüfgegenstand:** Branch `projekt-ereignisverarbeitung-schritt-2-server-ereignisbereitstellung`, HEAD `8f141e93`  
**Prüfdatum:** 2026-12-21  
**Prüfart Runde 2:** erneuter vollständiger Solution-Build, eigener synchroner Server-Testlauf, kritische Nachprüfung der B1/B2-Korrekturen gegen Implementierung und Testwirklichkeit sowie erneutes Format-Gate. Grundlage ist zusätzlich die vollständige Runde-1-Prüfung aller AK.

## Gesamturteil

**Abgenommen.**

Die beiden Abnahmebefunde aus Runde 1 sind geschlossen:

- **B1 ist geschlossen:** Die Reconciliation-Watermark-Logik wird jetzt durch drei echte Verhaltenstests mit historischem Datenbestand, starken Zähl-/Zeitpunkt-Assertions und nachgewiesenem API-`since`-Wert abgedeckt. Die Tests sind keine Scheintests; sie würden bei Wegfall oder Verletzung des Initial-Floors beziehungsweise des consumer-art-scharfen Kandidatenfilters rot werden.
- **B2 ist geschlossen:** Entscheidung E3 und die Server-Dokumentation beschreiben die implementierte Classic-Fallback-Semantik jetzt eindeutig und deckungsgleich: Der Fallback greift nur im Null-Token-Fall.

Damit sind alle lokal abnehmbaren Akzeptanzkriterien AK1–AK9 erfüllt. **AK10 bleibt definitionsgemäß extern offen** und kann erst im produktiven Deployment auf `mstromberg.ddns.net` abgeschlossen werden; die lokale Vorbereitung ist vorhanden. Diese externe Restprobe steht der Abnahme der lokalen Schritt-2-Umsetzung nicht entgegen, weil AK10 von vornherein als externe Verifikation formuliert war.

Es wurden in dieser Abnahmerunde **keine neuen Produktivdefekte** festgestellt.

---

## 1. Eigenständig reproduzierter Build-, Format- und Teststand der Runde 2

Prüfstand ist der Befundkorrektur-Commit `8f141e93` („Abnahme-Befundkorrektur: Reconciliation-Watermark-Verhaltenstests und E3-Klärung (B1/B2)"). Der Commit ändert ausschließlich Tests und Dokumentation; es wurde kein Produktivcode verändert.

Eigenständig reproduziert:

- `dotnet build Softwareschmiede.slnx`: **0 Warnungen, 0 Fehler**.
- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` synchron nach vollständigem Build: **611 Tests gesamt, 607 erfolgreich, 0 fehlgeschlagen, 4 übersprungen**.
- Die vier Übersprungenen sind weiterhin die bekannten Live-Protokolltests mit echten GitHub-Credentials (`GitHubDiscoveryLiveProtocolTests`) und damit gewolltes vorbestandenes Skip-Verhalten.
- `dotnet format Softwareschmiede.slnx --verify-no-changes`: **sauber** (Exitcode 0, keine Abweichungen).

Die behaupteten Zahlen in `docs/projects/projekt-ereignisverarbeitung/schritt-2-nachweis/test-results.md:7-12` wurden damit nicht nur übernommen, sondern exakt reproduziert.

---

## 2. Nachprüfung der Runde-1-Befunde

### B1 — AK2-Reconciliation-Nachweis: geschlossen

#### Runde-1-Befund

In Runde 1 existierte die Produktivimplementierung bereits, aber kein Test aktivierte sie verhaltenswirksam. Insbesondere fehlte jeder Aufbau mit gesetztem Bereitstellungs-Watermark; `GetEffectiveWatermarkAsync` blieb in den damaligen Reconciliation-Tests daher `null`. Der Testbericht überhöhte diesen Zustand als Nachweis.

#### Jetzt vorhandene Verhaltenstests

Die Korrektur ergänzt drei substanzielle Tests in `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubWorkOrderReconciliationServiceTests.cs`:

1. **`InitialScanWithoutCheckpointFloorsAtDeploymentWatermarkAndPreventsMassBackfill`** (`:226`)
   - setzt den Bereitstellungs-Watermark real über `EnsureDeploymentWatermarkAsync` auf 12:45, nachdem die Repository-Verknüpfung auf 12:00 datiert ist (`:240-244`);
   - legt 25 zusätzliche Alt-Kommentare weit vor der Bereitstellung sowie gezielt Kandidaten vor und nach dem Watermark an (`:233-238`);
   - assertiert den an die API gesendeten `since`-Wert **12:40** — Watermark minus fünf Minuten Überlappung — und ausdrücklich nicht den Repository-Link-Floor **11:55** (`:249-254`);
   - assertiert exakt drei gesehene Kandidaten im Scanfenster, aber nur zwei erzeugte Aufträge, beide mit `EventTimestampUtc >= 12:45` und exakt den erwarteten Zeitpunkten 12:50 und 12:58 (`:256-270`).

2. **`ExistingCheckpointOverlapIsStillFilteredByDeploymentWatermark`** (`:279`)
   - setzt ebenfalls den realen Bereitstellungs-Watermark (`:288-290`);
   - schreibt einen alten Checkpoint 12:20, sodass das Scanfenster nach Überlappung bei 12:15 beginnt und nachweislich vor die Bereitstellung zurückreicht (`:292-300`);
   - assertiert fünf gesehene Kandidaten, aber nur zwei erzeugte Aufträge, beide nach dem Watermark (`:304-318`);
   - damit ist der harte Kandidatenfilter nicht nur implizit, sondern als alleinige Schutzgrenze in einem bewusst zu großen Scanfenster wirksam geprüft.

3. **`CandidateWatermarkFilterIsSharpPerConsumerKind`** (`:327`)
   - erzeugt reale Classic- und Smart-Tokens über den produktiven `RelayTokenService` mit unterschiedlichen Generationsbeginnen (`:336-346`);
   - prüft drei scharfe Fälle: vor beiden Horizonten keine Aufträge, nach dem Classic- aber vor dem Smart-Horizont nur Classic, nach beiden Horizonten beide Consumer-Arten (`:350-365`);
   - nutzt damit keine gemockte Watermark-Annahme, sondern dieselbe Generations-/Watermark-Persistenz wie der Produktivbetrieb.

#### Warum das echte Verhaltenstests sind

Die Tests verwenden weiterhin eine hermetische GitHub-API, aber keine gemockte Fachlogik: Auth-Fluss, API-Client, Transformer, SQLite-Arbeitsauftragsstore, Dedupe-Grenzen, Checkpoints, Token-Service und Watermark-Service sind produktiv verdrahtet. Die Assertions sind stark und mehrstufig:

- konkreter API-`since`-Parameter statt nur Ergebnisverhalten;
- exakte `CandidatesSeen`- und `OrdersCreated`-Zählung;
- exakte erwartete Ereigniszeitpunkte;
- exakte Consumer-Art-Verteilung;
- Datenbankzustand der tatsächlich persistierten Aufträge.

Ein Wegfall des Initial-Floors würde im ersten Test am `since`-Wert und am Kandidatenfenster scheitern. Ein Wegfall des harten Kandidatenfilters würde im zweiten Test zusätzliche Vor-Watermark-Aufträge erzeugen. Eine Verletzung der Consumer-Art-Schärfe würde im dritten Test die erwartete Classic/Smart-Verteilung verändern. Die Tests sind daher keine Assert-that-true- oder rein implementierungsbegleitenden Scheintests.

Fachlich ausreichend ist auch der historische Bestand: Konkret werden **25 zusätzliche Alt-Kommentare** plus vorhandene Vor-Watermark-Stammdaten verwendet. Die im Auftrag knapp erwähnte Formulierung „30+" ist damit nicht wörtlich erreicht; der Testbericht selbst nennt die Zahl jedoch ehrlich als 25 (`test-results.md:20`). Für den AK2-Nachweis ist das ausreichend, weil eine Massenanlage mit 25 Alt-Ereignissen bereits eindeutig sichtbar würde und zusätzlich die exakte Gesamtzahl der erzeugten Aufträge assertiert wird.

#### Testbericht jetzt ehrlich

`test-results.md:20` verweist jetzt auf die drei konkreten Tests und beschreibt zutreffend:

- den assertierten `since`-Wert 12:40 statt 11:55;
- den historischen Bestand mit 25 Alt-Ereignissen;
- exakt zwei Nach-Watermark-Aufträge;
- den alten Checkpoint mit fünf gesehenen, aber nur zwei eingestellten Kandidaten;
- die consumer-art-scharfe Semantik.

Die Runde-1-Formulierung, der Baseline-Floor sei „durch Implementierung" nachgewiesen, ist entfallen. Der Bericht behauptet nicht mehr mehr, als die Tests tatsächlich beweisen.

**B1 ist damit vollständig geschlossen.**

### B2 — Classic-Fallback-Semantik: geschlossen

`schritt-2-entscheidungen.md:45-77` beschreibt E3 jetzt eindeutig als Null-Token-Fallback:

- aktiviert sind die distincten Consumer-Arten mit mindestens einem aktiven Token;
- nur wenn **überhaupt kein aktives Token** existiert, gilt Classic als Kompatibilitätsfallback;
- bei einem rein Smart-tokenisierten Betrieb gibt es keinen zusätzlichen Classic-Zuschlag;
- die frühere „Classic immer"-Formulierung wird ausdrücklich als ungenau korrigiert.

Das ist deckungsgleich mit `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:205-216`: Die Methode liefert die Arten nicht widerrufener Tokens und fällt nur bei `kinds.Count == 0` auf `[Classic]` zurück.

Auch `server/README.md:463-476` wurde konsistent nachgezogen und beschreibt denselben Null-Token-Fallback einschließlich des reinen Smart-Betriebs ohne Classic-Zuschlag. Die Betriebsdoku ist damit nicht mehr widersprüchlich.

Die engere Semantik ist fachlich vertretbar: Ein reiner Smart-Betrieb ist seit AK4 eine ausdrückliche Betreiberentscheidung; der Fallback schützt nur vor dem lautlosen Totalverlust aller Tokens. Die produktive klassische Nutzung bleibt über vorhandene Classic-Tokens abgesichert.

**B2 ist damit vollständig geschlossen.**

---

## 3. Verdikte zu den Akzeptanzkriterien

### AK1 — Verpasste Ereignisse nach dem Horizont werden für Smart nachgerüstet und sind abholbar

**Erfüllt.**

- Die Fanout-Nachrüstung läuft startnah, alle 15 Minuten und auf Signal nach Token-Anlage/Umhängung.
- `GitHubWebhookBackfillService` transformiert persistierte Rohbelege über denselben `GitHubWebhookEventTransformer` wie der Webhook-Primärweg und erzeugt abholbare `Pending`-Aufträge im normalen Pull-Store.
- Der rowid-Scan-Cursor wird erst nach abgeschlossener Seite durable fortgeschrieben; Persistenzfehler werden nicht als nicht rekonstruierbar kaschiert.
- Für komplett verlorene Webhook-Zustellungen existiert zusätzlich die API-Reconciliation als eigenständiges Korrektiv.
- `BackfillNeverCrossesWatermarkAndIsIdempotent` seedet Belege vor Bereitstellung, vor Erstregistrierung und danach und assertiert exakt einen Smart-Auftrag für den Nach-Horizont-Beleg, Cursor-Idempotenz und Dedupe.

### AK2 — Kein Ereignis vor dem Start-Watermark; keine Massenanlage

**Erfüllt.**

- Der Bereitstellungs-Watermark wird einmalig und nicht überschreibend beim ersten Start gesetzt.
- Der effektive Horizont ist `max(Bereitstellung, Erstregistrierung der aktuellen Generation)`; ohne Bereitstellungs-Watermark wird nicht nachgerüstet.
- Die Fanout-Nachrüstung filtert hart und ist mit historischen Belegen stark testbelegt.
- Die Reconciliation begrenzt die Initial-Baseline produktiv auf `max(RepositoryLinkedUtc, BereitstellungsWatermark)` (`GitHubWorkOrderReconciliationService.cs:96-100`) und filtert Kandidaten je Consumer-Art hart (`:138-140`).
- Diese Reconciliation-Logik ist seit der B1-Korrektur durch die drei oben geprüften Verhaltenstests nachgewiesen. Damit fehlt der zentrale AK2-Nachweis nicht mehr.

### AK3 — Entscheidung zu den verwaisten Erprobungsereignissen dokumentiert; Verhalten entspricht ihr

**Erfüllt.**

Die verbindliche Entscheidung steht im Projektplan: Die verwaisten Erprobungsereignisse vom 2026-12-20 bleiben unverarbeitet, weil die Erprobung manuell abgeschlossen ist. Der Test seedet ausdrücklich `delivery-alt-erprobung` vom 2026-12-20 und assertiert, dass nur der Beleg nach der Erstregistrierung verarbeitet wird.

### AK4 — Ausdrückliche Consumer-Art-Wahl, kein stiller Classic-Rückfall, Bestandsweg entschieden

**Erfüllt.**

- Die Token-Anlage erzwingt eine ausdrückliche Wahl ohne Vorauswahl; fehlende oder ungültige Angaben sind Validierungsfehler.
- Der Änderungspfad besitzt eine eigene Bestätigungsseite mit Warnung, Neuwahl und Pflicht-Checkbox; widerrufene Tokens sind nicht änderbar.
- Die ehrliche No-Op-Meldung bei unveränderter Art ist vorhanden und getestet.
- Der interne `CreateAsync(label)`-Classic-Default ist nicht der Administrationspfad und daher kein stiller UI-Rückfall.

### AK5 — Dauerhafte Fehlerzustände sichtbar; 401-Ablehnungen gezählt; Eingangspfad unverändert

**Erfüllt.**

- Failed-Aufträge werden niemals automatisch gelöscht; nur Completed-Aufträge unterliegen der Retention.
- `/admin/events/errors` zeigt endgültig fehlgeschlagene Aufträge und gezählte 401-Ablehnungen administrativ sichtbar.
- Requeue und Dismiss sind atomar an den Endstatus `Failed` gebunden und über PRG/Bestätigungsseite geführt.
- 401-Ablehnungen werden nur für GitHub-formatige Delivery-Kennungen atomar gezählt; Scanner- oder anderer Nicht-GitHub-Traffic verändert den Zähler nicht.
- Die relevanten Endpunkt- und Store-Tests sind substanziell und grün.

### AK6 — Bedarfsausgelöster Update-Trigger und Pre-Release-Kanal

**Lokal erfüllt; produktive Konfiguration/Probe bleibt Teil der externen AK10-Verifikation.**

- `/mcp` ist real über Streamable HTTP/JSON-RPC erreichbar und führt `trigger_update`.
- Prüfung/Download und Installation sind getrennt; Installation erfordert `install=true` plus `confirmDowntime=true` und ist persistent ratenbegrenzt.
- Der MCP-Protokolltest verwendet echte HTTP-JSON-RPC-Aufrufe bis `tools/list` und `tools/call`.
- Die Pre-Release-Kanalvorgabe ist in E2 dokumentiert und adminseitig wählbar.

### AK7 — Update-Trigger abgesichert; dokumentierte Bedrohungsbetrachtung

**Erfüllt.**

- Ausschließlich das dedizierte `McpAdmin:Token` im Authorization-Header wird akzeptiert; der Vergleich ist konstantzeit.
- Ohne Konfiguration ist der Endpunkt fail-closed; Consumer-Tokens und Query-Tokens werden abgelehnt.
- Fehlversuche werden ohne Token-Klartext, aber mit Fingerabdruck und Kontext audit-protokolliert.
- Das persistente Installations-Rate-Limit ist atomar und gleichzeitigkeitsfest; parallele Reservierungen überschreiten drei Installationen/Stunde nicht.
- Die Bedrohungsbetrachtung benennt Berechtigungen, Wirkungen und Restrisiken substanziell.

### AK8 — Migrationen abwärtskompatibel/Backup; klassische Nutzung bleibt funktionsfähig

**Erfüllt.**

- Der Migrationstest verwendet eine echte SQLite-Datei mit Pre-Feature-Schema und schema-korrekt geseedetem Altbestand.
- Die Migration ist additiv; das generierte Skript wird auf fehlende DROP-Operationen geprüft.
- Watermark-Service und Defaults funktionieren auf der migrierten Datenbank.
- Die klassische Pull-/Lease-Nutzung bleibt durch die bestehenden grünen Endpunkt- und Consumer-Trennungstests abgesichert.
- Der dokumentierte manuelle Rollback-/Rücksprungpfad ist für die strikt additive Migration ausreichend.

### AK9 — Bestehende Server-Tests laufen grün

**Erfüllt.**

Der eigenständig reproduzierte Runde-2-Lauf umfasst die komplette Server-Suite: **607/611 erfolgreich, 0 Fehler, 4 bekannte Live-Skips**. Die neuen AK2-Reconciliation-Tests sind Bestandteil dieses Laufs und grün.

### AK10 — Produktives Deployment mit realer Fanout-Probe und ungestörter Classic-Nutzung

**Extern offen; lokale Vorbereitung ausreichend.**

AK10 ist ausdrücklich eine externe Verifikation auf `mstromberg.ddns.net`. Lokal vorhanden sind Update-Trigger, Pre-Release-Kanalvorgabe, Watermark-Mechanik, Fehlersicht, Rollback-Dokumentation und die erforderlichen Server-Endpunkte. Die externe Probe muss später insbesondere zeigen:

1. produktiver Kanal ist Pre-Release;
2. der neue Stand wurde über den Update-Weg bereitgestellt;
3. ein nach dem Watermark verpasstes Ereignis wird für Smart nachgerüstet und ist abholbar;
4. kein Ereignis vor dem Watermark wird nachgerüstet;
5. klassische Remote-/Pull-Nutzung bleibt ungestört.

`pending-verification.md` registriert diesen externen Nachweis weiterhin offen.

---

## 4. Test-Plausibilitätsprüfung

Die zentralen Tests sind substanziell:

- **Backfill/Watermark:** reale SQLite-Datenbank, echte Transformer, echte Token-/Watermark-Services, exakte Zählungen und IDs.
- **Reconciliation:** hermetische GitHub-API, aber echter Auth-Fluss, echter API-Client, echter Transformer, echte SQLite-Dedupe, echte Checkpoints, echte Token-/Watermark-Persistenz; seit B1 zusätzlich harte Assertions zu Scanfenster, Massenanlage und Consumer-Art-Schärfe.
- **Token-Verwaltung:** echte HTML-Flows inklusive Antiforgery, Redirects, Checkbox-Pflicht, Datenbankzustand und Klartext-Einmalanzeige.
- **Fehlersicht:** echte HTTP-Endpunkte plus direkte Store-Atomaritätstests.
- **MCP:** echtes JSON-RPC/Streamable-HTTP statt bloßem Methodenaufruf; Ablehnungs-Logs inklusive strukturiertem Logzustand und Token-Nichtleckage.
- **Migration:** echte SQLite-Datei mit Altschema und Altbestand; keine reine Modellbehauptung.

Die Runde-1-Schwäche der Testbericht-Aussage bei T3 ist behoben. Die jetzige T3-Zeile ist konkret, ehrlich und durch eigenen Quellcodelesen sowie den vollständigen Testlauf verifiziert.

---

## 5. Bewusste Restgrenzen und Einordnung

Die folgenden Restgrenzen sind dokumentiert und nicht abnahmeblockierend:

- Payload-geleerte Rohbelege im Horizont können nicht aus dem Beleg rekonstruiert werden. Sie werden gezählt/geloggt; die API-Reconciliation ist das fachliche Korrektiv.
- Belege mit dauerhaft fehlschlagender Transformation können vom Scan-Cursor überstrichen werden; auch hier bleibt die API-Reconciliation die Korrekturinstanz.
- Ein extrem schmales Backfill-Signal-Rennen kann maximal eine Verzögerung bis zum nächsten 15-Minuten-Lauf bedeuten, nicht jedoch einen dauerhaften Verlust.
- Wer das Admin-Maschinentoken besitzt, kann den vorgesehenen Update-/Installationspfad auslösen. Das ist die beabsichtigte Berechtigung; Audit und Rate-Limit begrenzen und dokumentieren sie, beseitigen aber nicht die grundsätzliche Berechtigungsmacht.
- Der erste neue Test nutzt konkret 25 zusätzliche Alt-Kommentare statt einer wörtlichen „30+"-Menge. Das ist für den Massenanlage-Nachweis ausreichend und im Testbericht korrekt benannt.

Die serverseitige Lizenz-Inventarfrage bleibt ein projektsteuernder offener Punkt außerhalb dieser Abnahme.

---

## 6. Abschließende Beurteilung

Runde 1 endete wegen eines zentralen Nachweismangels bei AK2 und einer ungenauen E3-Formulierung mit „noch nicht abgenommen". Beide Punkte sind jetzt geschlossen:

- Der AK2-Nachweis ist für beide Erzeugungspfade — Fanout-Backfill und periodische API-Reconciliation — testbelegt.
- Die Dokumentation beschreibt die implementierte Fallback-Semantik eindeutig.
- Build, Format-Gate und vollständige Server-Testlane sind auf dem geprüften Stand reproduzierbar sauber.

**Finales Urteil: Der lokale Entwicklungsschritt 2 ist abgenommen.**  
Einziger verbleibender Abnahmegegenstand ist die definitionsgemäß externe AK10-Produktivprobe; sie ist kein lokaler Implementierungsmangel, sondern muss beim tatsächlichen Deployment nachgewiesen und dann gesondert abgehakt werden.
