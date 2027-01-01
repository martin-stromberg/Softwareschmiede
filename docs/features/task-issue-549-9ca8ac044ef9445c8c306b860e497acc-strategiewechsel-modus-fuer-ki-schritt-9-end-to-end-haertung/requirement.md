# Anforderung — Schritt 9: End-to-End-Härtung und Gesamtabnahme

## Ausgangslage

Entwicklungsschritt 9 des Gesamt-Issues #549 auf Basis des verbindlichen Projektplans (`project-plan.md`, Zeilen 248–265) und der Vertragsentscheidungen (`inventory/app-contract-decisions.md`). Schritte 1–8 sind abgenommen; ihre Prüfvermerke sind Bestandteil dieser Anforderung.

## Verbindliche Anforderungen

1. **Recovery-Härtung:** Absturz mitten in der Verarbeitung, Update mit laufender Orchestrierung, sehr langer Ereignisrückstau, unzustellbare Session, CLI-Update mit gespeicherter SessionId, beschädigtes `COPILOT_HOME`, Server-Nichterreichbarkeit, widerrufene Zugangsdaten sowie deaktiviertes/deinstalliertes Plugin oder verfallene Zertifizierung nutzen denselben durable-geführten Wiederherstellungsmechanismus ohne Ereignisverlust und ohne ungewollte Doppelaktionen.
2. **Upgrade-/Mischstände:** Server↔App-Kompatibilität in beiden Richtungen, Versionierung/Toleranz des Pull-Vertrags, unbekannte Ereignisarten, Consumer-Trennung alter Clients und zerstörungsfreie Migration realer Bestandsdatenbanken sind nachgewiesen; Bestandsinstallationen bleiben klassisch.
3. **Retention, automatisch erzwungen:**
   - Orchestrierungs-Audit: 90 Tage.
   - Projektbezogene verarbeitete Ereignisse und Rohpayloads: 30 Tage nach Abschluss der Verarbeitung.
   - Serverseitige Webhook-Rohpayloads: 30 Tage.
   - `COPILOT_HOME`-Sessiondaten: beim kontrollierten Session-Ende, spätestens 7 Tage nach Verwaistsein.
   Die Retention muss retentionfest mit dem Neuverarbeitungsschutz aus Schritt 7 zusammenwirken.
4. **Datenwachstum/Grenzen:** 256-KiB-Rohpayload-Trunkierung, 32 Ereignisse/1 MiB je Batch und 1-MiB-Toolpayloads bleiben wirksam; keine unbegrenzte Duplizierung in normalisierten Speichern.
5. **Nicht-Ziel-Abnahme:** Kein direkter Session-zu-Session-Kanal; `session/load` nur mit der eigenen persistierten SessionId; kein Werkzeug/Hostpfad für fremde Sessions; einzige kommunikative Fernwirkung ist kontrolliertes `send_prompt`. Keine anwendungseigene Langzeitkomprimierung des Orchestrierungskontexts.
6. **Regression manueller Eingriffe:** Aufgaben manuell beenden/löschen bleiben im smarten Modus funktionsfähig; PR-Ablehnen bleibt eine unveränderte manuelle SCM-Webaktion.
7. **Dokumentation:** Benutzerdoku, GitHub-App-Migrationsanleitung und technische Architekturhinweise (Ereignismapping, Werkzeugvertrag, Sicherheitsmodell, Token-Lebenszyklus, Einschränkungen, manuelle Eingriffe) aktuell.
8. **Gesamtabnahme:** Vollständige Matrix aller Issue-Akzeptanzkriterien mit konkretem grünem Nachweis; stabile Lane grün; E2E-Nachweise der UI-Schritte vollständig.

## Zwingende Prüfvermerke aus früheren Abnahmen

- Der erweiterte konsolidierte FlaUI-E2E `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` muss einmal tatsächlich grün ausgeführt nachgewiesen werden, sofern die Windows-Desktopsitzung wieder eingabefähig ist; sonst ist das ein ausdrücklicher Blocker der finalen Abnahme.
- `DeleteCompletedBeforeAsync` ist bisher nicht verdrahtet; Retention muss jetzt implementiert werden und darf den Neuverarbeitungsschutz nicht aushebeln.
- Transcript-vor-Zustellung-Semantik ist in Recovery-/Updatepfaden erneut auf Konsistenz zu prüfen.
- Pre-existing flaky Tests (`TerminalControlTests`, `BusyDuringPromptTurn`) sind bestandsaufnahmeartig zu dokumentieren, nicht scope-erweiternd zu reparieren.

## Scope-Klärung

### Verarbeitungseinheit

- App-seitige Orchestrierungs-Retention als automatischer Hintergrundmechanismus.
- Serverseitige Webhook-Rohpayload-Retention als automatischer Hintergrundmechanismus.
- Ergänzende härtende Tests/Prüfartefakte und Dokumentation; keine neue Produktfunktion für Endanwender außerhalb dieses Schutzes.

### Auslösende Ereignisse

- Periodische Retention-Läufe in App und StatusServer.
- Kontrolliertes Orchestrierungs-Session-Ende.
- Test-/Abnahmeläufe des Schritts.

### Erwartete Wirkung

- Alte Audit-, Ereignis-/Payload- und Sessiondaten werden automatisch entfernt.
- Verarbeitete Ereignisse werden nach Retention weder klassisch noch smart erneut verarbeitet.
- Recovery bleibt durable und idempotent; offene/nicht abgeschlossene Daten werden nie von Retention entfernt.

### Umgang mit noch nicht vorhandenen Objekten

- Fehlende Projekte/Sessionverzeichnisse gelten als verwaist und werden nach Frist entfernt.
- Fehlende Serververbindung oder fehlende Zugangsdaten erzeugen keine Datenlöschung und keinen klassischen Fallback.

## Scope-Ausschlüsse

- Kein Fix der bekannten pre-existing flaky Tests außerhalb der Orchestrierung (Status: bestätigt durch Auftraggeber-Vorgabe „KEIN Scope-Expansion-Fix“).
- Keine neue App-Fähigkeit zum PR-Ablehnen; PR-Ablehnen bleibt manuelle SCM-Webaktion (Status: bestätigt durch Planwortlaut).
- Kein Push, kein PR, kein automatisches Schließen von Issue #549 in diesem Teilschritt.
