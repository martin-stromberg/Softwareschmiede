# Schutzregeln für produktive Nutzdaten (Schritt 0b — Export/Replay)

Die Export-/Replay-Werkzeuge dieses Verzeichnisses (`scm_export.py`, `scm_replay.py`)
dienen der lokalen Simulation der Ereignisverarbeitung mit **produktiven
GitHub-Webhook-Rohbelegen**. Diese Belege enthalten private Repository-Inhalte
(Issue-Texte, Kommentare, Autoren) und unterliegen deshalb den folgenden
**verbindlichen Schutzregeln**:

## Verbindliche Schutzregeln

1. **Nur lokale Verarbeitung.** Produktive Exporte werden ausschließlich auf dem
   eigenen Entwicklungsrechner verarbeitet. Keine Weitergabe an Dritte, kein
   Hochladen in irgendwelche Dienste (auch keine „privaten" Gists, Chats oder
   KI-Werkzeuge), kein Commit ins Repository.
2. **Definierter Ablageort außerhalb des Repos.** Produktive Exporte gehören in
   `%LOCALAPPDATA%\Softwareschmiede.Simulation` — niemals ins Repo. Die
   Verzeichnisse der lokalen Simulationsinstanzen
   (`tools/local-instance/localinstance-data/`) sind zusätzlich per `.gitignore`
   ausgeschlossen; trotzdem gilt: produktive Belege haben im Repo nichts verloren.
   Vor jedem Commit ist `git status` auf versehentlich eingeschleppte Nutzdaten
   zu prüfen.
3. **Redaktion Secret-haltiger Inhalte.** Die `seed.json`/`instance.json` der
   Simulationsinstanzen enthalten lokale Zugangsdaten (Admin-Token, Master-Key,
   Webhook-Secret). Sie sind durch die Datenverzeichnis-`.gitignore` geschützt und
   dürfen den eigenen Rechner nicht verlassen. Produktive Secrets (das echte
   `McpAdmin:Token` des Produktivservers!) werden niemals in Dateien im Repo,
   in Kommandozeilen-Historiken geteilter Systeme oder in Dokumentation abgelegt;
   die Übergabe erfolgt per Umgebungsvariable (`SCM_EXPORT_TOKEN`).
4. **Löschkonzept.** Produktive Exporte und die Datenbanken lokaler Instanzen, die
   mit produktiven Belegen gefüllt wurden, werden nach Projektbedarf gelöscht —
   spätestens dann, wenn die Simulation abgeschlossen und der Nachweis erbracht ist.
   Zur Löschung gehören: das Export-Verzeichnis, `localinstance-data/` der betroffenen
   Instanzen (SQLite-Datenbanken enthalten die vollständigen Rohpayloads!) sowie die
   SecretStorage-Verzeichnisse. Die Payloads der Repositories bleiben jederzeit über
   `PayloadSha256` integritätsprüfbar, ohne dass der Inhalt aufbewahrt werden muss.
5. **Herkunftsnachweis statt Verfälschung.** Beim Replay wird die HMAC-Signatur mit
   dem lokalen Secret der Zielinstanz neu berechnet. Das ist legitim, weil die
   *Zustellung* simuliert wird — nicht weil Produktivbeweise gefälscht würden: die
   produktive Herkunft jedes Belegs bleibt über den serverseitig beim Original-Eingang
   gebildeten `PayloadSha256` nachweisbar.

## Bedienungsanleitung

### 1. Produktiven Server exportieren

```bash
export SCM_EXPORT_TOKEN="<das produktive McpAdmin:Token>"
python tools/scm_export.py \
    --base-url https://<produktivserver> \
    --output-dir "$LOCALAPPDATA/Softwareschmiede.Simulation/export-produktiv"
```

Der Export ist seitenweise (Keyset-Paginierung über `afterId`), idempotent und
fortsetzbar: `_state.json` im Export-Verzeichnis merkt sich die Fortsetzungsmarke,
ein erneuter Lauf lädt nur neu eingegangene Belege nach. Dateien:
`deliveries/<deliveryId>.json` (Metadaten + Base64-Rohpayload) und
`workorders/<orderId>.json`. 401 bedeutet: Token falsch oder nicht konfiguriert.

### 2. Lokale Instanz starten und seeden

```powershell
powershell -File tools/local-instance/start-local-statusserver.ps1 -Port 5080 -InstanceName produktiv-replay
python tools/local-instance/local_instance_seed.py `
    --base-url http://127.0.0.1:5080 `
    --database tools/local-instance/localinstance-data/produktiv-replay/statusserver.db `
    --output tools/local-instance/localinstance-data/produktiv-replay/seed.json `
    --with-installation-fixture tools/fixtures/01_installation_created.json
```

Der Seed legt die GitHub-App-Anbindung (inkl. Webhook-Secret im geschützten
SecretStorage) über die echte Admin-API an; das dafür nötige Bootstrap-Relay-Token
wird einmalig direkt in der lokalen SQLite-Datenbank eingetragen (dokumentierter
Bootstrap-Ausweg, weil eine frische Datenbank noch keine Tokens kennt). Die
Zugangsdaten der Anbindung stehen anschließend in der `seed.json` der Instanz.

### 3. Replay in die lokale Instanz

```bash
python tools/scm_replay.py \
    --input-dir "$LOCALAPPDATA/Softwareschmiede.Simulation/export-produktiv" \
    --target-base-url http://127.0.0.1:5080 \
    --connection-id "<connectionId aus seed.json>" \
    --secret "<webhookSecret aus seed.json>" \
    --throttle-ms 100
```

Jeder Beleg wird als echter HTTP-Webhook an `/api/github-apps/<id>/webhook` gepostet —
mit den originalen GitHub-Headern (`X-GitHub-Event`, `X-GitHub-Delivery`) und einer
frisch mit dem lokalen Secret berechneten `X-Hub-Signature-256`. Damit durchläuft
jeder Beleg die vollständige lokale Ingestion-Pipeline inklusive Fanout in die
SCM-Arbeitsaufträge. Fehler werden je Beleg berichtet, am Ende steht eine
Zusammenfassung (angenommen / Duplikate / übersprungen / Fehler).

### 4. Selbsttest (Nachweis der Werkzeugkette ohne Produktivdaten)

```bash
python tools/local-instance/selftest_replay.py
```

Der Selbsttest startet zwei frische Instanzen A und B, spielt die fünf Fixtures aus
`tools/fixtures/` in A ein, exportiert aus A, replayt nach B und vergleicht beide
SQLite-Datenbanken direkt (Deliveries: `DeliveryId` + `PayloadSha256`;
Arbeitsaufträge: Ereignisidentitäten/`EventKey` aus dem EventJson). Die Testinstanzen
werden anschließend automatisch beendet.

## Trunkierungsgrenze (256 KiB) und ihre Folgen

Der StatusServer speichert Webhook-Rohpayloads durable höchstens bis
**256 KiB** (`GitHubWebhookPayloadLimits.MaximumRawPayloadBytes`); größere Payloads
werden abgeschnitten und als `RawPayloadTruncated` markiert. Der SHA-256-Hexdigest
wird stets über die **vollständige Originalpayload** gebildet, sodass die Herkunft
auch trunkierter Belege nachweisbar bleibt. Folgen für die Simulation:

- Trunkierte Belege werden vom Replay-Werkzeug **übersprungen, gezählt und berichtet** —
  eine abgeschnittene Payload ist kein vollständiger GitHub-Beleg mehr und darf nicht
  als verfälschte Zustellung eingespielt werden. Das ist eine dokumentierte,
  bewusste Simulationsgrenze.
- Solche Ereignisse fehlen in der simulierten Ingestion-Pipeline; ihre Existenz und
  ihre Metadaten (Empfangszeitpunkt, Ereignistyp, `PayloadSha256` des Originals)
  bleiben im Export-Verzeichnis vollständig erhalten.
- In der Praxis betrifft das nur außergewöhnlich große Payloads (z. B. massenhafte
  Kommentar- oder Diff-Inhalte); der Selbsttest und reguläre Issue-/Kommentar-Belege
  liegen um Größenordnungen darunter.
