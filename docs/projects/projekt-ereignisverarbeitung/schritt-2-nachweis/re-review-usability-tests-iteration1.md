# Re-Review Iteration 1 — Usability-Nachprüfung + Test-Verifikation (Schritt 2)

Unabhängige Nachprüfung der Iteration auf Branch
`projekt-ereignisverarbeitung-schritt-2-server-ereignisbereitstellung`
(HEAD `f1aca9e1`). Ausgangspunkt: die vier Befunde aus
`review-unabhaengig-usability.md`. Keine Codeänderungen durch den Prüfer.

## TEIL 1 — Usability-Nachprüfung (am realen Markup)

Geprüfte Stellen: `server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs`,
`server/Softwareschmiede.StatusServer/Endpoints/AdminEndpoints.cs`,
`server/Softwareschmiede.StatusServer/Endpoints/StatusMessages.cs`,
`server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs`.

### Befund 1 (zirkuläre Consumer-Art-Erklärung) — **behoben**

`AppendTokenCreateForm` (AdminPagesComposer.cs, Z. 766–771) enthält jetzt genau die
damals geforderte Entscheidungshilfe am Entscheidungsort:

> „**Klassische Überwachung** ist die richtige Wahl für die bestehende
> Softwareschmiede-App **und in jedem Zweifelsfall**: Die Instanz erhält die gewohnten
> Überwachungsmeldungen der Remote-Übersicht. **Smarte Orchestrierung** wählen Sie nur,
> wenn die Instanz gezielt im smarten Verarbeitungsmodus betrieben wird — …"

Nicht mehr zirkulär, gibt eine konkrete Default-Empfehlung für Zweifelsfälle und
benennt die Konsequenz je Wahl. Ein Laie kann die erzwungene Wahl jetzt treffen.

### Befund 2 (falscher Einleitungstext der Fehlersicht) — **behoben, und zwar ehrlich**

Zwei Teilaspekte:

1. Der neue Einleitungstext (`RenderEventErrorStates`, Z. 399–405) behauptet nicht
   mehr, Einträge verschwänden „bis die Ursache behoben ist". Stattdessen steht dort
   jetzt wahrheitsgemäß: Einträge „verschwinden nicht von selbst", bleiben „auch nach
   der Ursachenbehebung stehen, bis Sie sie hier erneut freigeben oder quittieren",
   und die Nachrüstung liefert verpasste Ereignisse „als *neue* Aufträge nach — nicht
   über die hier gelisteten". Genau die damals geforderte Klarstellung.
2. Entscheidend: Der Text ist jetzt auch **tatsächlich wahr** — die Iteration hat das
   Verhalten geändert, nicht nur den Text. `ScmWorkOrderStore.CleanupRetainedAsync`
   (Z. 508–530) bereinigt nur noch `Completed`-Aufträge nach 30 Tagen; endgültig
   fehlgeschlagene werden „bewusst niemals automatisch entfernt" (Kommentar verweist
   auf die Projektregel „kein lautloser Verlust"). Die 30-Tage-Löschung von
   Fehlern, die der alte Text verschwieg, existiert nicht mehr — Text und Verhalten
   sind konsistent, ohne dass der laienverständliche Text den Retention-Mechanismus
   überhaupt erklären müsste.

### Befund 3 (Jargon-Warnung bei Umhängung) — **behoben**

Die Bestätigungsseite (`RenderTokenConsumerKindConfirm`, Z. 345–351) ist jetzt in
Klartext formuliert: „Ab dem Speichern liefert der Server für dieses Token nur noch
Aufträge der neuen Art. Eine Instanz, die weiterhin die bisherige Art erwartet, erhält
dann keine Aufträge mehr — der Server lehnt ihre Abrufe mit einer Fehlermeldung ab.
Stellen Sie daher sicher, dass die Instanz zur neuen Art passt bzw. zeitnah umgestellt
wird." Kein „fail-closed", keine „Deklaration", kein „nachgerüstet — niemals
historische" mehr. Kernbotschaft (bricht die bestehende Anbindung, App muss passen,
keine rückwirkende Nachlieferung) kommt in Alltagssprache durch.

**Restpunkt (marginal, kein Befund):** Die Erfolgsmeldung nach der Umhängung
(`StatusMessages.TokenConsumerKindChanged`, StatusMessages.cs Z. 110) sagt weiterhin
„die Stream-Zuordnung gilt sofort" — der letzte verbliebene „Stream-Zuordnung"-Jargon
in dem Pfad. Da die Meldung nur nach einer bewusst bestätigten Handlung erscheint und
der erste Halbsatz („Die Consumer-Art des Tokens wurde geändert") die Kerninformation
klar trägt, ist das nicht mehr als eine Fußnote; optional streichen.

### Befund 4 (No-Op-Umhängung meldet „geändert") — **behoben**

`PostTokenConsumerKind` (AdminEndpoints.cs, Z. 304–306) prüft vor der Änderung, ob die
gewählte Art bereits die aktive ist, und redirectet dann mit dem neuen Schlüssel
`TokenConsumerKindUnchanged`: „Keine Änderung — die gewählte Consumer-Art ist für
dieses Token bereits aktiv." (StatusMessages.cs Z. 111). Ehrlich und unmissverständlich.
Die Implementierung lädt das Token zusätzlich vorab (ein extra DB-Read pro POST) —
für eine seltene Admin-Handlung vernachlässigbar.

### Neuer Requeue/Dismiss-Handlungspfad in `/admin/events/errors` — **verständlich und bedienbar**

- **Verständlichkeit:** Der Sektionshinweis über der Tabelle (Z. 451–456) erklärt beide
  Aktionen in einem Zug im Kontext: „Nach der Ursachenbehebung geben Sie den Auftrag mit
  *Erneut freigeben* wieder in die Verarbeitung; *Quittieren* entfernt ihn unwiderruflich
  aus dieser Liste (z. B. wenn das Ereignis obsolet ist oder bereits anderweitig
  nachgeliefert wurde)." Damit ist klar, **wann welche** Aktion die richtige ist — der
  entscheidende Punkt für einen Laien. Die Begriffe sind konsistent zwischen Hinweistext,
  Buttons, Bestätigungsseite und Erfolgsmeldungen („erneut freigeben" / „quittieren").
- **Requeue (`Erneut freigeben`):** Inline-POST direkt aus der Tabelle, ohne
  Bestätigungsseite. Das ist vertretbar und im Handler explizit begründet
  (AdminEndpoints.cs Z. 368–370): Die Aktion ist nicht destruktiv — ein versehentlicher
  Klick gibt den Auftrag lediglich erneut in die Verarbeitung, was fachlich dem
  gewünschten Endzustand (Verarbeitung nach Ursachenbehebung) entspricht und keine Daten
  zerstört. Der Button trägt zusätzlich ein erklärendes `title`-Attribut (Z. 481).
  Marginale Fußnote: Das `title`-Attribut ist auf Touch-Geräten nicht abrufbar; die
  Erklärung steht aber auch im Sektionshinweis, sodass keine Information ausschließlich
  im Tooltip steckt. Doppelklick/Mehrfachklick ist unproblematisch, weil
  `RequeueFailedAsync` atomar an den Endstatus `Failed` gebunden ist
  (ScmWorkOrderStore.cs, SQL-WHERE im selben UPDATE) — ein bereits freigegebener Auftrag
  wird nicht erneut umgesetzt, sondern ehrlich als Fehler gemeldet
  (`WorkOrderNotFailed`).
- **Dismiss (`Quittieren`):** Destruktiv und entsprechend nach dem etablierten Muster
  abgesichert: GET-Bestätigungsseite mit Danger-Card, Auftrags-Kontext
  (Repository/Ereignis/Consumer-Art/Versuche), Klartext-Konsequenz inklusive
  Gegenüberstellung zur Alternative („Soll der Auftrag dagegen nach der
  Ursachenbehebung noch verarbeitet werden, nutzen Sie stattdessen ‚Erneut freigeben'"),
  Abbrechen-Link und Pflicht-Checkbox, die clientseitig `required` **und** serverseitig
  geprüft wird (AdminEndpoints.cs Z. 416–422, mit Fehler-Neurendering statt stillem
  Ignorieren). Versehentliches Klicken ist damit mehrfach abgefedert: Der Link in der
  Tabelle löst selbst noch nichts aus, und die Checkbox muss aktiv markiert werden.
- **Rückmeldungen:** Erfolgs- und Fehlerschlüssel (`WorkOrderRequeued`,
  `WorkOrderDismissed`, `WorkOrderNotFailed`) sind sachlich und ehrlich; der
  Nicht-mehr-fehlgeschlagen-Fall sagt „nicht gefunden **oder nicht (mehr) endgültig
  fehlgeschlagen**" — deckt auch den Mehrfachklick-/Parallelfall ab, ohne zu irren.
- **Audit:** Beide Handlungen werden mit Admin-Benutzername und Auftrags-Id
  protokolliert (auch die fehlgeschlagenen Versuche) — spurenbar, wie es die
  Quittierungsseite verspricht („Die Handlung wird audit-protokolliert" — Zusage und
  Umsetzung stimmen überein).
- **Antiforgery/Auth:** Beide POST-Endpunkte mit `RequireAntiforgery()` und
  Admin-Policy (Z. 55–57), GET-Bestätigungsseite ohne Antiforgery-Bedarf. Konsistent
  mit dem bestehenden Widerruf-Muster.

### Usability-Gesamturteil

**Alle vier Befunde sind behoben, und die Korrekturen sind an der Substanz statt nur
am Wortlaut** (Befund 2 wurde sogar durch eine Verhaltensänderung wahr gemacht statt
durch eine kompliziertere Erklärung des alten Verhaltens). Der neue
Requeue/Dismiss-Pfad ist für einen Administrator ohne Interna-Kenntnis verständlich,
ehrlich und gegen Fehlbedienung abgefedert. Verbleibend sind zwei marginale Fußnoten
(„Stream-Zuordnung" in der Erfolgsmeldung; Erklärung des Requeue-Buttons zusätzlich
nur im Tooltip) — beide nicht befundlevelwürdig.

---

## TEIL 2 — Test-Verifikation

### 1. Voller Solution-Build

`dotnet build Softwareschmiede.slnx` — **erfolgreich, 0 Warnungen, 0 Fehler**
(alle Projekte inkl. `Softwareschmiede.App` (net11.0-windows), StatusServer und
Tests kompiliert; Dauer ~11 s inkrementell). Kein Datei-Lock-Problem aufgetreten;
kein `Softwareschmiede.App.exe`-Prozess wurde berührt.

### 2. Testlauf `server/Softwareschmiede.StatusServer.Tests`

Kommando (synchron/foreground, mit vollem Build davor):

```
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --logger "trx;LogFileName=review-iteration1.trx"
```

**Reale Zahlen: 601 erfolgreich, 0 Fehler, 4 übersprungen, 605 gesamt** — deckungsgleich
mit der Behauptung. Die 4 Skips sind die erwarteten `GitHubDiscoveryLiveProtocolTests`
(Live-Protokoll-Tests gegen GitHub, umgebungsbedingt deaktiviert). Dauer ~22 s.

Stichproben im TRX (`server/Softwareschmiede.StatusServer.Tests/TestResults/review-iteration1.trx`)
— alle vorhanden und **Passed**:

| Test | Outcome |
|---|---|
| `McpEndpointTests.McpEndpointRejectsConsumerRelayTokens` | Passed |
| `McpEndpointTests.McpEndpointIsFailClosedWithoutConfiguredAdminToken` | Passed |
| `McpEndpointTests.McpTriggerUpdateEnforcesInstallRateLimit` | Passed |
| `RelayTokenServiceTests.ConcurrentFirstTokenCreationOfSameKindSucceeds` | Passed |
| `GitHubWebhookEndpointTests.Webhook_RejectionCounterIgnoresNonGitHubDeliveryFormats` | Passed |
| `ScmWorkOrderRequeueDismissTests.RequeueFailedResetsOrderToPendingAndMakesItAvailable` | Passed |
| `ScmWorkOrderRequeueDismissTests.DismissFailedRemovesOrder` | Passed |
| `ScmWorkOrderRequeueDismissTests.DismissedOrderCanNoLongerBeRequeued` | Passed |
| `ScmWorkOrderRequeueDismissTests.RequeueAndDismissAreStrictlyBoundToTerminalFailedStatus` | Passed |

Alle 4 `ScmWorkOrderRequeueDismissTests` existieren und sind bestanden — die behauptete
Anzahl (4) stimmt.

### 3. Format-Gate

`dotnet format Softwareschmiede.slnx --verify-no-changes` — **Exit-Code 0, keine Ausgabe,
keine Formatierungsabweichungen**. Gate bestanden.

---

## Gesamtergebnis

| Bereich | Ergebnis |
|---|---|
| Usability: Befund 1 (Consumer-Art-Erklärung) | behoben |
| Usability: Befund 2 (Fehlersicht-Einleitung) | behoben (Text + Verhaltensänderung konsistent) |
| Usability: Befund 3 (Jargon Umhängungs-Warnung) | behoben (eine marginale Jargon-Fußnote in Erfolgsmeldung) |
| Usability: Befund 4 (No-Op-Meldung) | behoben |
| Requeue/Dismiss-Pfad | verständlich, ehrlich, fehlbedienungsfest |
| Solution-Build | 0 Warnungen / 0 Fehler |
| StatusServer-Tests | 601/605 bestanden, 0 Fehler, 4 erwartete Skips — Behauptung exakt bestätigt |
| TRX-Stichproben (9 Tests) | alle vorhanden, alle Passed |
| Format-Gate | bestanden (Exit 0) |

Die Iteration hält, was sie behauptet. Keine blockierenden oder neuen Befunde.
