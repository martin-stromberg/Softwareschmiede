# Re-Review der Befundkorrektur-Iteration 1 — Schritt 3 „Zuverlässiger Abruf"

**Prüfer:** unabhängiger Prüfer (nicht an Implementierung oder Iteration beteiligt)
**Geprüfter Stand:** Branch `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`, HEAD `e2956317` (Korrekturiteration)
**Methode:** Reine Codeanalyse am finalen Stand, keine Selbstauskünfte, keine Builds/Tests/Änderungen.

---

## Verdict je Befund der ersten Runde

### W1/W3(alt)/R3 — Eskalationssemantik: **geschlossen**

Geprüft an `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs` (vollständig gelesen, 502 Zeilen):

**(a) Höchstens eine Stufe pro Zyklus — ja, codeverifiziert.** `_escalationRaisedThisCycle` wird zu Zyklusbeginn zurückgesetzt (Z. 116) und in `RegisterPermanentFault` (Z. 443-457) nur beim ersten permanenten Fehler des Zyklus inkrementiert; Mehrfachfehler desselben Zyklus setzen lediglich `_permanentFaultThisCycle`/`_suspendedUntilUtc` erneut (idempotent gleiche Stufe). Zusätzlich verhindert die sofort beginnende Sperre, dass Folgetakte überhaupt Netzaufrufe auslösen — das ursprüngliche R3-Mehrfach-Inkrement ist strukturell ausgeschlossen.

**(b) Pending-Erfolg neutralisiert die Eskalation nicht mehr — codeverifiziert.** Der Reset am Zyklusende (Z. 168-176) erfordert `_pendingSucceededThisCycle && !_permanentFaultThisCycle`. Ein dauerhaft auftragsbezogen scheiternder Pfad eskaliert jetzt tatsächlich über die Zyklen bis zur 60-min-Kappe; die in Runde 1 beanstandete 2-Minuten-Endlosschleife ist beseitigt. `_pendingSucceededThisCycle` wird bewusst erst nach der Protokollversionsprüfung gesetzt (Z. 301-304) — ein inkompatibles Pending gilt nicht als Heilungsbeweis.

**(c) Neuer W4-Fix (zyklusinterne Fehlerregistrierung) — korrekt in Mehrbatch-Zyklen.** `_errorReportedThisCycle` wird ausschließlich über `ReportCycleError` gesetzt (Z. 189-196); das Löschen erfordert einen zyklusweit fehlerfreien Lauf mit erfolgreichem Pending (Z. 177). Ein erfolgreicher Folgebatch-Pending verdeckt die Meldung desselben Zyklus nicht mehr — der Runde-1-Befund ist exakt adressiert. Kein Hängenbleiben gefunden: Jeder spätere saubere Zyklus löscht den Zustand (pending-Erfolg ist die Voraussetzung dafür, dass „alles wieder gut" überhaupt feststellbar ist); bei anhaltender Störung ist das Verharren der Meldung das gewollte stehende Verhalten. Kein zu-früh-Verschwinden gefunden: ein rein transienter Auftragsfehler im selben Zyklus verhindert den Clear zwar einmalig, der nächste saubere Zyklus heilt — vertretbare Asymmetrie zugunsten der Sichtbarkeit.

**(d) Lückenanalyse:** Nur-transiente Zyklen → Minutentakt mit ehrlicher Meldung, keine Eskalation (spezifikationsgemäß). Nur-permanente Zyklen → einmalige Stufe, sofortige Sperre, Meldung mit eskaliertem Rhythmus. Gemischte Zyklen → eine Stufe. Protokollversion-Mismatch eskaliert jetzt ebenfalls (Z. 285-292) — **R2 damit ebenfalls geschlossen**, die Inkonsistenz Probe/Laufzeit ist beseitigt.

### W2 — Reset bei Konfigurationskorrektur: **geschlossen**

Verbindungs-Fingerabdruck (`enabled` + URL + Token, Z. 216) wird pro Zyklus verglichen (Z. 121-133); Änderung oder Reaktivierung (`_modeWasInactive`, erfasst im inaktiven Takt Z. 99-102) setzen Level und Sperrzeitpunkt sofort zurück — der Reset findet **vor** dem Suspension-Frühreturn statt (Z. 129-144), d. h. er greift auch mitten in einer 60-Minuten-Sperre beim nächsten Takt. Fingerabdruck wird nie protokolliert (Token enthalten, kommentiert). Serialität durch `PeriodicBackgroundService` plus durchgehende Sperre über `_escalationSync` — keine neue Race gefunden. Die Laufzeitmeldung (Z. 500) beschreibt das Verhalten jetzt korrekt („beim nächsten Takt sofort erneut versucht"). Verbleibende Kleinstunschärfe als neuer Minor N3 unten.

### W3 — 404-Klassifizierung: **geschlossen**

Pending-404 wird im Laufzeitdienst explizit als permanent behandelt (Z. 268-271) mit eigener URL-/Server-Versions-Anleitung (`endpointMissingGuidance`, Z. 475/487) und in der Probe als `PermanentFailure` (`SmartOrchestrationPullProbe.cs:104-109`). Die Klassifizierungs-XML-Doku (`ScmWorkOrderPullErrorClassification.cs:24-34`) dokumentiert die Pending-/Auftrags-404-Trennung und die 429-Entscheidung jetzt sauber — M6/M7 der Iteration (Doku) geschlossen.

### R1/M5(Plan) — JsonException bei Erfolgs-/Fehler-JSON: **geschlossen**

Nicht parsebarer Erfolgsbody wird in `ScmWorkOrderPullApiException` gekapselt (`ScmWorkOrderPullClient.cs:111-124`, inkl. `OperationCanceledException`-Vorfilterung — sauber) und ist damit klassifizierbar/transient sichtbar. Nicht-objektartiges Fehler-JSON wird vor `TryGetProperty` abgelehnt (Z. 159-160) — M1 der ersten Runde geschlossen.

### W4 — Fehlertext-Begrenzung + Token-Redaktion: **geschlossen** (mit kleinem neuen Minor N2)

`SanitizeServerErrorDetail` (Z. 176-191): Kontrollzeichen entfernt (Zeilenumbrüche erhalten), Quell-Redaktion über `OrchestrationSecretRedactor.Redact`, 300-Zeichen-Kappe mit Kürzungsmarker. Die Kappung greift an der **einzigen** Quelle serverkontrollierter Texte (`ReadErrorDetailAsync`); alle Verbraucher (Laufzeitmeldung, Probe-Detail, Gate-Konkatenation) erhalten nur noch gekappte `ex.Message`. Die Redaktion ist wirksam: Beide Relay-Tokens werden an der einzigen Auflösungsstelle prozesslebenlang registriert (`RelayTokenCredentialResolution.cs:41-49` → `RegisterProcessLifetimeSecret`, `OrchestrationSecretRedactor.cs` neu), und die Registrierung liegt zwingend vor jedem möglichen Token-Spiegel, weil der Token erst nach der Auflösung in einen Request gelangt. Die Runde-1-Behauptungslücke (Redactor kannte die Tokens nicht) ist real geschlossen, nicht nur kommentiert.

### M2/M3/M4/M5(Gate)/M8: **geschlossen bzw. sauber dokumentiert**

- M3: Akzeptanz-Kommentar in `SettingsViewModel.cs` (~Z. 2007-2013) vorhanden und zutreffend — dokumentiert wie disponiert.
- M4: Der klassische Dienst nutzt durchgehend die zentrale `IsPullCommunicationError` (4 Fundstellen, keine Privatkopie mehr).
- M5 (Gate-Schlusssatz): Der NotConfigured-Text wiederholt keine Einzelteile mehr und verweist neutral auf „die benannte Konfiguration" (`ScmProcessingModeService.cs:199-208`); „Haupt-Relay-Token"/„Haupttoken" kommt dort nicht mehr vor.
- M8: Entfernen-Anleitung an beiden Token-Feldern (`SettingsView.xaml:994` und `1013`) — wortgleich und präzise.
- Screenshot-Nachweis: `screenshots/smart-orchestration-token-section.png` existiert.

---

## Neue Befunde der Iteration (26 Dateien, +1306)

### N1 (mittel) — Der E2E-Scroll-Helfer verifiziert seinen Erfolg nicht; der „Nachweis"-Screenshot kann den Nachweis verfehlen, ohne dass der Test fehlschlägt

`src/Softwareschmiede.Tests/E2E/E2E_RemoteStatusSettings.cs:237-269` (`ScrollElementIntoView`):

1. **Stille Erfolglosigkeit:** Findet `FindFirstDescendant(cf.ByName(...))` das Element nie (oder nie im Bounds-Fenster), kehrt die Methode still zurück bzw. endet nach 15 s Deadline ohne jeden Fehler. Der anschließende `CaptureEvidence` schießt den Screenshot trotzdem — der in der Iteration erbrachte „visuelle Nachweis" kann den Smart-Token-Bereich schlicht nicht zeigen, und kein Assert bemerkt das. Die Screenshot-Datei existiert zwar; ihr **Inhalt** ist durch den Test selbst nicht abgesichert. Zusätzlich ist `ByName` für WPF-`x:Name`-Elemente fraglich (die landen typischerweise in der AutomationId, nicht im UIA-Name — falls hier nicht bewusst `AutomationProperties.Name` gesetzt ist, trifft genau der stille Exit zu).
2. **Fragile Pixel-Magie:** `bounds.Top > windowBounds.Top + 170 && bounds.Bottom < windowBounds.Bottom - 30` hartkodiert Layout-Offsets; jede Ribbon-/Header-Höhenänderung macht die Sichtbarkeitsbedingung unerfüllbar — wieder ohne Fehler, nur still.
3. **Physische Maus** (`Mouse.MoveTo` in die Fenstermitte + `Mouse.Scroll(-2)`): wirkt nur, wenn der Zeiger tatsächlich über dem ScrollViewer steht; parallele Nutzereingriffe oder Fokus-/Fensterverschiebungen anderer E2E-Läufe auf demselben Desktop können das Scrollen ins Leere laufen lassen. Als pragmatischer WPF-Workaround nachvollziehbar, aber ohne Erfolgskontrolle (Punkt 1) nicht ausreichend abgesichert.

Empfehlung: nach der Schleife assertieren, dass das Element gefunden wurde und die Bounds-Bedingung erfüllt ist (oder zumindest `IsOffscreen == false`), sonst den Test bewusst failen lassen — ein Nachweis-Artefakt ohne Nachweis-Verifikation ist schlechter als keins, weil es Vertrauen vortäuscht.

### N2 (klein) — Zwei serverkontrollierte Texte gelangen weiterhin unbegrenzt ins Protokoll

`ScmSmartWorkOrderPullService.cs:373` (`completion.Reason`) und Z. 343 (`release`-Meldung, zwar ohne Freitext, aber `completion.Reason` ist explizit ein Server-Freitext) werden ungekürzt ins Log geschrieben. Die W4-Kappe deckt nur den Fehlerpfad über `ReadErrorDetailAsync`; die Erfolgs-/Nicht-Akzeptanz-Antworten des Servers bleiben eine Log-Flut-Quelle. Praktisch klein (200er-Vertragspfade, vertragskontrollierter Server), aber inkonsistent zur gerade eingeführten Schutzlogik.

### N3 (sehr klein) — Moduswechsel-Heilung entgeht einem Aus-Ein-Wechsel innerhalb eines einzelnen Takts

`_modeWasInactive` wird nur gesetzt, wenn ein Takt im nicht-smarten Modus tatsächlich läuft. Schaltet der Anwender den Modus aus und wieder ein, ohne dass ein 60-s-Takt dazwischen liegt, greift die W2-Reaktivierungsheilung nicht — die Restsperre läuft weiter. Fachlich vernachlässigbar (Token-/URL-Korrektur bleibt als Hauptheilungspfad voll wirksam, und ein so schneller Wechsel ist kein realistischer Korrekturworkflow), der Vollständigkeit halber benannt.

### Keine neuen Probleme in der Eskalationsarithmetik

Die Arithmetik (2^n ab Level 1, Kappung 60, sofortiger Sperrbeginn) ist unverändert korrekt; die neuen zyklusbasierten Flags sind sämtlich unter derselben Sperre geführt, Serialität gegeben; die Neuanordnung (Reset vor Suspension-Return, Zyklusende-Reset erst nach `PullNewOrdersAsync`) ist in allen von mir durchgespielten Szenarien (nur-transient, nur-permanent, gemischt, Mehrbatch mit Teilerfolg, serverseitige vs. clientseitige Korrektur, Reaktivierung) frei von Hängenbleiben und vorzeitigem Heilen.

---

## Gesamturteil

**Alle vier wichtigen Befunde (W1–W4), alle drei Plan-Residuals (R1–R3) und die behaupteten Minor-/Usability-Korrekturen sind am Code verifiziert geschlossen — keine der Iterations-Selbstauskünfte erwies sich als übertrieben.** Die neue Eskalationssemantik ist die kritischste Änderung und hält der schärfsten Prüfung stand: genau eine Stufe pro Zyklus, keine Neutralisierung durch Pending-Erfolg, korrekte Mehrbatch-Fehlersichtbarkeit, sinnvolles Verhalten in allen Fehlerklassen-Kombinationen; der W2-Konfigurationsreset greift tatsächlich bei Token-/URL-Änderung und Moduswechsel ohne neue Races.

Verbleibend sind drei neue Befunde eigenen Ursprungs, alle nicht-blockierend: **N1 (mittel)** — der neue E2E-Screenshot-Nachweis ist strukturell nicht selbstverifizierend (stiller Exit des Scroll-Helfers) und sollte eine Erfolgsassertion erhalten, bevor man ihm weiter vertraut; **N2 (klein)** — Restpfad unbegrenzter Server-Texte ins Log; **N3 (sehr klein)** — Moduswechsel-Heilungslücke im Sub-Takt-Wechsel. Empfehlung an den Projektleiter: Iteration als fachlich abgeschlossen akzeptieren; N1 als kleine Nachkorrektur mitnehmen (ein Assert genügt), N2/N3 zur Kenntnis.
