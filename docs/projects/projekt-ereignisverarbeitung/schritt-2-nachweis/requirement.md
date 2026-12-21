# Anforderung (übersetzt)

**Anforderungstyp:** Feature-Wunsch
**Quelle:** Projektplan `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Entwicklungsschritt 2 (verbindlich, inkl. AK1–AK10)
**Titel:** Serverseitige Ereignisbereitstellung ohne lautlosen Verlust — mit Backfill-Horizont und abgesichertem Deployment

## Ausgangslage

Der Status-Server (`server/Softwareschmiede.StatusServer`) verliert Ereignisse für eine Consumer-Art lautlos, wenn sie eingehen, bevor ein Token dieser Consumer-Art registriert ist oder wenn der Fanout im Einzelfall verpasst wird (Server-Ausfall, verlorene Webhook-Zustellung). Die Token-Verwaltung fällt bei fehlender/ungültiger Consumer-Art-Angabe still auf `Classic` zurück. Endgültig fehlgeschlagene Arbeitsaufträge verschwinden nach 30 Tagen spurlos; abgelehnte Webhook-Zustellungen (401 bei Signaturfehler) sind ohne Log-Lektüre unsichtbar. Der Update-Weg zum produktiven Server ist nicht bedarfsauslösbar.

## Verbindliche Anforderung (vier Ergebnisblöcke)

### Block 1 — Fanout-Nachrüstung mit Backfill-Horizont

- Verpasste Ereignisse, die **nach** der Erstregistrierung eines Tokens einer Consumer-Art (frühestens jedoch ab Bereitstellung des nachrüstungsfähigen Serverstands) eingegangen sind, werden für diese Consumer-Art nachgerüstet und sind abholbar.
- **Verbindlicher Horizont:** NIEMALS Ereignisse vor dem Start-Watermark (Token-Registrierung bzw. Bereitstellungszeitpunkt), NIEMALS ab `RepositoryLinkedUtc`. Historische Ereignisse werden nicht orchestriert (Nutzerentscheidung 2026-12-20/21).
- Reconciliation gegen Massenanlage gehärtet: gleiche Watermark-Logik, kein Zurücksetzen des Scanfensters vor den Watermark.
- Verwaiste Erprobungsereignisse vom 2026-12-20 bleiben dokumentiert unverarbeitet (Erprobung manuell abgeschlossen).

### Block 2 — Token-Verwaltung ohne Fail-Closed-Falle

- Fehlende/ungültige Consumer-Art-Angabe in der Server-Administration (`AdminEndpoints.cs`, Token-Anlage) fällt nicht mehr still auf `Classic` zurück — Validierungsfehler statt Silent-Default.
- Die Wahl der Consumer-Art ist ausdrücklich und sichtbar (kein vorausgewählter Default, der unbemerkt übernommen wird).
- Consumer-Art ist nachträglich änderbar oder Neuanlage geführt — Entscheidung im Lifecycle, dokumentiert.

### Block 3 — Sichtbarkeit dauerhafter Fehlerzustände

- Endgültig fehlgeschlagene Aufträge (`Failed` nach 8 Versuchen) verschwinden nicht mehr spurlos nach 30 Tagen — sichtbar/signaliert für den Administrator.
- Abgelehnte Webhook-Zustellungen wegen Signatur-/Secret-Fehler (401 am Eingang) werden je Anbindung gezählt und in der Server-Administration als erkennbarer Fehlerzustand angezeigt — ohne Log-Lektüre auffindbar; der Eingangspfad bleibt fachlich unverändert.

### Block 4 — Abgesichertes Deployment mit bedarfsausgelöstem Update-Trigger

- MCP-Endpunkt in der Server-App zum Update-Anstoßen — zwingend, keine Option.
- Authentifizierung an bestehende Admin-Auth angebunden (oder gleichwertig stark); dokumentierte Bedrohungsbetrachtung (AK7).
- Auto-Update-Kanal aus Pre-Releases geklärt/konfiguriert.
- Vor erstem produktivem Deployment: Nachweis DB-Migrationen abwärtskompatibel oder getestetes Backup/Restore (AK8).
- Schutz der produktiven klassischen Nutzung.

## Akzeptanzkriterien (verbindlich aus dem Projektplan)

- **AK1** `[lokal]`: Nach erstem Smart-Token bzw. Bereitstellung eingegangenes verpasstes Ereignis wird für `SmartOrchestration` nachgerüstet und ist abholbar (Server-Tests).
- **AK2** `[lokal]`: Kein Ereignis vor dem Start-Watermark wird nachgerüstet — weder Fanout-Nachrüstung noch Reconciliation startet bei `RepositoryLinkedUtc`; Nachrüstungslauf über Historie mit Altdaten erzeugt keine Massenanlage (Server-Tests mit historischem Datenbestand).
- **AK3** `[lokal]`: Entscheidung zu verwaisten Erprobungsereignissen dokumentiert; Verhalten entspricht ihr.
- **AK4** `[lokal]`: Token-Anlage erzwingt ausdrückliche, sichtbare Consumer-Art-Wahl; keine stille Classic-Annahme; Umgang mit Bestands-Tokens entschieden, umgesetzt, dokumentiert.
- **AK5** `[lokal]`: Endgültig fehlgeschlagene Aufträge bleiben über die 30-Tage-Löschung hinaus sichtbar/signaliert; 401-Webhook-Ablehnungen je Anbindung gezählt und in der Server-Administration als erkennbarer Fehlerzustand angezeigt, Eingangspfad unverändert, ohne Log-Lektüre auffindbar.
- **AK6** `[lokal + extern]`: Bedarfsausgelöster Update-Trigger (MCP-Endpunkt) existiert und ist funktionsfähig — zwingend. Direkter Server-Zugang des Projektagenten ist nur Übergang (pending-verification), ersetzt den Trigger nicht. Auto-Update-Kanal (Pre-Releases) geklärt und konfiguriert.
- **AK7** `[lokal]`: Update-Trigger abgesichert — Anbindung an bestehende Admin-Authentifizierung (oder gleichwertig stark); dokumentierte Bedrohungsbetrachtung (Server-Tests der Zugriffsabsicherung). Offener ungeschützter Trigger = Nicht-Erfüllen.
- **AK8** `[lokal]`: Vor erstem produktivem Deployment: Nachweis DB-Migrationen abwärtskompatibel oder getestetes Backup/Restore; klassische Nutzung bleibt funktionsfähig (Rollback-/Abwärtskompatibilitätsbetrachtung dokumentiert).
- **AK9** `[lokal]`: Bestehende Server-Tests (Ingestion, Lease, Consumer-Trennung, Fail-Closed) laufen unverändert grün.
- **AK10** `[extern]`: Produktives Deployment auf `mstromberg.ddns.net` über den eingerichteten Update-Weg mit realer Fanout-Nachrüstungs-Probe (nur Ereignisse ab Watermark); klassische Nutzung nachweislich ungestört. — EXTERNE Verifikation, nicht Teil der lokalen Umsetzung; die lokale Umsetzung muss sie ermöglichen.

## Scope

- **Im Scope:** ausschließlich `server/Softwareschmiede.StatusServer` (+ dessen Tests). Keine Client-Änderungen (WPF) in diesem Schritt.
- **Auslöser/Wirkung:** Webhook-Eingang, Token-Registrierung, periodische Hintergrunddienste, Admin-UI, MCP-Endpunkt.
- **Nicht im Scope:** Clientseitige #586-Mängel (Schritt 3), NotApplicable-Loop (Schritt 5), Redesign (Schritt 10).
