# Planprüfung

Status: **Plan vollständig**

## Prüfung gegen die Anforderung

- Verbindlicher Werkzeugvertrag als eigenes Artefakt: enthalten (`docs/contracts/internal-mcp-tools-v1.md` geplant).
- Loopback-only, dynamischer Port, moderner und Legacy-Handshake: enthalten.
- Alle zehn vorgeschriebenen Werkzeuge mit Parametern/Ergebnissen: enthalten; kein `projectId`; keine Lösch-/PR-Reject-Werkzeuge.
- Idempotenz inklusive gespeicherter Ergebnisse und Konfliktverhalten: enthalten und durable geplant.
- Einmal-Bestätigung mit 5-Minuten-Verfall, neuer RequestId, Konsum-Invalidate und Audit: enthalten.
- Token-Lebenszyklus ohne Zeitfrist, Hash-only, Projekt-/Sessionbindung, Widerruf: enthalten.
- Payloadgrenzen 1 MiB/64 KiB/128 Zeichen/JSON-Tiefe 16/unbekannte Felder: enthalten.
- Ereignisabruf mit lokaler Zustellsequenz, Paging, Statusfilter, RawPayload-Trunkierung/Hash: enthalten.
- Security-Pfad über Alert-Anreicherung, IssueCreateProvider und `CreateFromAlertAsync`: enthalten.
- Batch-Korrelation serverseitig und manipulationsfest: enthalten.
- Pflicht-Repository-Korrelation und Redaction: enthalten.
- Klassischer Modus unverändert: durch Nichtberühren der klassischen Pfade und Bestandslane abgesichert.

## Prüfung der Testbedarfe

Der Plan enthält echte Protokoll-Integrationstests für beide Handshakes und alle Werkzeuge, negative Fälle für jeden stabilen Fehlercode, Idempotenznachweise, Fremdprojekt-/Tokenfälle, Sicherheitsschranke, Security-Domänenpfad, Audit-Korrelation, Payloadgrenzen und Migrationstests. Die externe Schnittstelle wird mit echten `tools/call`-Aufrufen gegen Seed-/Demo-Daten abgenommen. Die Abwesenheit von UI-Änderungen ist begründet; FlaUI/Screenshots sind daher nicht anwendbar.

## Konsistenz- und Risikoprüfung

- Größtes technisches Risiko ist die korrekte Repository-Node-Auflösung, weil lokale Repositories keine Node-ID speichern. Der Plan nutzt die providerseitige Auflösung über `IScmEventSource` statt eine unzuverlässige URL-Heuristik als alleinige Wahrheit.
- Response-Größen können bei Ereignislisten trotz Limit 100 über 1 MiB liegen. Der Plan enthält ein Response-Budget; die Implementierung muss den Server so gestalten, dass die Grenze erzwungen wird statt nur dokumentiert.
- `start_*` darf keine parallele abweichende Fachlogik erzeugen. Der Plan verweist ausdrücklich auf bestehende Create-/Dedup-/Startpfade.
- Die befristete Projektpause erfordert eine Migration; Bestandssicherheit ist explizit enthalten.

Keine offenen Punkte.
