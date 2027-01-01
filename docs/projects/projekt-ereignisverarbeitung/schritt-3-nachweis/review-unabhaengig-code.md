# Unabhängiges Code-Review — Schritt 3 „Zuverlässiger Abruf" (clientseitig)

Prüfer: unabhängiger Review-Agent (nicht an der Implementierung beteiligt).
Geprüfter Diff: `git diff projekt-ereignisverarbeitung...HEAD`, Branch
`projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`, ausschließlich `src/` plus Doku.
Reine Analyse, keine Builds/Tests/Änderungen.

Ergebnis-Übersicht: **0 kritisch, 4 wichtig, 8 minor**. Positivfeststellungen am Ende.

---

## Wichtige Befunde

### W1 — Eskalationszähler zählt Fehler-Ereignisse statt fehlgeschlagener Zyklen; Reset-Logik neutralisiert die Eskalation bei auftragsbezogenen permanenten Fehlern

`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs`
(`ReportPermanentRejection`, Zeilen ~340–347; Reset in `PullNewOrdersAsync`, Zeilen ~194–197)

`ReportPermanentRejection` wird an vier Stellen aufgerufen: beim Pending-Abruf selbst sowie
pro Einzelauftrag (Release, Completion, Verarbeitung). Daraus ergeben sich zwei Verzerrungen
gegen die AK3-Intention „eskalierter Wiederholungsrhythmus über die Zeit":

1. **Mehrfachzählung in einem Zyklus:** Scheitern z. B. 5 Completions in demselben Zyklus
   permanent (HTTP 400/403), springt `_permanentFailureLevel` in einem einzigen Zyklus von 0
   auf 5 → sofort 32 Minuten Sperre ohne jede graduelle Eskalation.
2. **Eskalation läuft ins Leere:** Der erfolgreiche Pending-Abruf setzt den Zähler zu Beginn
   der Auftragsverarbeitung vollständig zurück (Zeilen 194–197). Schlägt danach ein Auftrag
   permanent fehl, beträgt die Sperre immer nur Level 1 = 2 Minuten — auch beim hundertsten
   Mal. Ein dauerhaft auftragsbezogen scheiternder Serverpfad (z. B. ein kaputter
   Completion-Vertrag, Server-Regression) wird damit im 2-Minuten-Rhythmus endlos erneut
   versucht statt bis auf 60 Minuten zu eskalieren, und die Eskalationsaussage „aktuell ca.
   alle N Minuten" bleibt konstant bei 2. Der Grund: Der Reset unterscheidet nicht zwischen
   „Pending-Abruf geheilt" (der eigentliche Eskalationsgegenstand) und „Gesamtzyklus erfolgreich".

Empfehlung: Eskalation pro Zyklus höchstens einmal erhöhen (z. B. zykluslokales Flag) und den
Reset nur dann vornehmen, wenn der Zyklus vollständig ohne permanente Ablehnung endet — oder
Pending- und Auftrags-Eskalation klar trennen und die Entscheidung dokumentieren.

### W2 — Token-/Konfigurationskorrektur während der Eskalation verkürzt die Sperre nicht

`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs` (Zeilen 84–90);
`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (Save-Pfad, Zeilen 2007–2027)

Der Eskalationszustand hängt an keiner Konfigurationsversion: Weder das Speichern eines neuen
Smart-Tokens in den Einstellungen noch ein Moduswechsel (deaktivieren/reaktivieren — der
Dienst ist ein prozessweiter Singleton, Registrierung `App.xaml.cs:513`) setzt die Sperre
zurück oder verkürzt sie. Der Anwender folgt der Handlungsanleitung, korrigiert den Token —
und der Abruf bleibt dennoch bis zu 60 Minuten (Restlaufzeit von `_suspendedUntilUtc`)
wirkungslos, ohne jeden Hinweis in der UI, warum nach der Korrektur nichts passiert. Die
Fehlermeldung „Nach der Korrektur heilt der Zustand ohne Neustart von selbst" ist zwar im
Wortlaut wahr, verspricht aber mehr Nähe zur Korrektur als das System hält; die RELEASE_NOTES
(„A corrected token registration is picked up automatically") lesen sich ebenso.

Empfehlung: Beim Speichern des Smart-Tokens (oder bei erfolgreicher Aktivierungsprobe) eine
`ResetEscalation()`-Methode am Singleton aufrufen — oder zumindest die Sperre explizit an die
Token-/URL-Konfiguration binden und die Meldung um den Hinweis „frühestens nach Ablauf der
aktuellen Wartezeit bzw. nach Neustart" ergänzen.

### W3 — HTTP 404 auf dem Pending-Endpunkt wird als transient fehlklassifiziert

`src/Softwareschmiede/Application/Services/ScmWorkOrderPullErrorClassification.cs` (Zeilen 36–47);
`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs` (Pending-Catch, ~Zeilen 163–177)

Die Klassifizierung begründet die 404-Ausnahme mit „404 ist einzelauftragsbezogen und wird von
den Aufrufern vorab separat behandelt". Das stimmt für Claim/Release/Completion — aber nicht
für den **Pending-GET selbst**: Dort bedeutet 404, dass der Endpunkt nicht existiert (falsche
Basis-URL, alter/misskonfigurierter Server, Reverse-Proxy-Fehler) — eine strukturell permanente
Konstellation. Folge: Der Abruf wird im Minutentakt endlos wiederholt (keine Eskalation), und
die UI meldet dauerhaft „derzeit nicht erreichbar … vorübergehender Serverfehler", obwohl eine
Konfigurationskorrektur nötig ist — genau die Irreführung, die AK2/AK3 beseitigen sollten.
In der Aktivierungsprobe wird derselbe Fall als `TransientFailure` („versuchen Sie es später
erneut") gemeldet — fail-closed, aber mit falscher Handlungsanleitung.

Empfehlung: 404 beim Pending-Abruf entweder als permanent klassifizieren (mit eigener
URL-/Versionsanleitung) oder zumindest die Klassifizierungs-Dokumentation um diesen Fall
korrigieren und die Entscheidung begründen.

### W4 — Serverkontrollierte Fehlertexte gelangen unbegrenzt und ungefiltert in UI und Logs

`src/Softwareschmiede/Application/Services/ScmWorkOrderPullClient.cs` (`ReadErrorDetailAsync`,
Zeilen 115–137); Verbraucher: `ScmSmartWorkOrderPullService.ReportPermanentRejection`
(`ex.Message` in der Statusmeldung), `SmartOrchestrationPullProbe` (`Detail = ex.Message`),
`ScmProcessingModeService` (Detail-Konkatenation in Gate-Begründung)

Der Server-Fehlertext (`error`/`detail`/`title` des Antwortbodys) wird ohne Längenbegrenzung
und ohne jede Bereinigung in die Ausnahmemeldung und damit wörtlich in die Anwender-UI
übernommen. Ein fehlerhafter oder kompromittierter Server kann beliebig lange Texte
(UI-Layout/Log-Flut) oder irreführende „Anweisungen" einschleusen, die im Meldungstext
unmittelbar vor den echten Handlungsempfehlungen stehen und wie Teil der Anwendung wirken.
Zusätzlich: Würde der Server das Token im Fehlertext spiegeln, stünde es im Klartext in UI und
Logdatei — `OrchestrationSecretRedactor` kennt die Relay-Tokens nicht (sie werden niemals
über `CreateScope().Add(...)` registriert), die behauptete Redaktion
(„`ReportError` redacted zusätzlich", Kommentar in `ReportPermanentRejection`) greift für
dieses Geheimnis also nicht.

Empfehlung: Serverdetail auf eine feste Länge kappen (z. B. 200–500 Zeichen) und die
Relay-Token beim Auflösen zentral im Redactor registrieren, solange sie im CredentialStore
liegen (oder die Behauptung im Kommentar korrigieren).

---

## Minor-Befunde

### M1 — `ReadErrorDetailAsync` wirft `InvalidOperationException` bei nicht-objektartigem JSON

`src/Softwareschmiede/Application/Services/ScmWorkOrderPullClient.cs` (Zeilen 128–145):
Antwortet der Server mit valide JSON, das kein Objekt ist (`[]`, `"text"`, `123`), wirft
`TryGetProperty` eine `InvalidOperationException`, die nicht vom `catch (JsonException)`
abgedeckt wird. Die eigentliche HTTP-Fehlerausnahme wird dadurch maskiert und entgeht der
Kommunikationsfehler-Klassifizierung — im Pull-Dienst läuft sie bis in den
`PeriodicBackgroundService`-Catch, in der Probe wird sie als nicht klassifizierbarer Fehler
behandelt. Vorab existierender Defekt, aber durch die neue, typbasierte Klassifizierung jetzt
verhaltensrelevant. Fix: `document.RootElement.ValueKind == JsonValueKind.Object` prüfen.

### M2 — Klartext-Caching des Tokens im ViewModel, uneindeutiger Hinweistext

`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (Laden: Zeilen 1443–1445):
Das gespeicherte Smart-Token wird beim Öffnen der Einstellungen als Klartext-`string` in der
ViewModel-Property gehalten (aus demselben Grund beim Haupttoken; bewusstes Bestandsmuster,
damit „ohne Eingabe erhalten" funktioniert). Die PasswordBox bleibt zwar leer, die
Hinweistexte („wird aus Sicherheitsgründen nicht angezeigt", Doku „nie wieder angezeigt")
sind für die Oberfläche korrekt — aber der Klartext liegt die gesamte Sitzungsdauer
zusätzlich im verwalteten Speicher. Kein neues Risikomuster, jedoch der Vollständigkeit
halber festgehalten: Die Sicherheitsaussage der Doku bezieht sich nur auf die Anzeige.

### M3 — Halber Persistenzzustand beim Smart-Token-Speicherfehler

`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (Zeilen 1987–2029): Wirft das
Speichern des Smart-Tokens (`InvalidOperationException`), wird frühzeitig zurückgekehrt —
die zuvor bereits persistierten Einstellungen inkl. Haupttoken bleiben geschrieben, alle
danach liegenden (Design-Modus, Datenbankpfad etc.) nicht. Der Anwender sieht einen Fehler
und speichert erneut, wodurch es sich heilt; es entsteht kein inkonsistenter Endzustand.
Entspricht exakt dem Bestandsmuster des Haupttokens — als bekannte, akzeptierte
Unschärfe dokumentiert, aber der Vollständigkeit halber benannt. `DeleteCredential` ist
zudem außerhalb des try — ein Fehler dort fällt in den generischen Speicherfehler-Catch,
was fachlich ausreicht.

### M4 — Klassifizierungs-/Benennungsinkonsistenz im klassischen Pull-Dienst

`src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs` (Zeilen 269–270):
Der klassische Dienst behält seine private Hilfsmethode `IsTransientCommunicationError` mit
identischer Mengendefinition wie `IsPullCommunicationError`. Kein Totcode und kein
Fehlverhalten im klassischen Pfad (dort ist jede Wiederholung im Minutentakt gewollt), aber
zweierlei: (a) eine dritte, unverbundene Kopie derselben Regel neben der als „zentral"
deklarierten Klassifizierung, (b) der Name „Transient" ist seit der Zwei-Klassen-Welt
falsch, weil auch permanente Ablehnungen erfasst werden. Empfehlung: gemeinsame Helfer
nutzen oder bewusste Trennung kommentieren.

### M5 — Gate-Verweigerungstext bei fehlendem Smart-Token nennt zusätzlich das Haupttoken

`src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs` (NotConfigured-Zweig):
Der angehängte Satz „Richten Sie die Remote-Übersicht vollständig ein (Server-URL und
Haupt-Relay-Token) …" erscheint auch dann, wenn URL und Haupttoken längst korrekt sind und
ausschließlich das Smart-Token fehlt (das Detail der Probe benennt das zwar vorher korrekt,
der Schlusssatz verwirrt dann aber). Minor: Textvariante je nach Probe-Detail differenzieren.

### M6 — Fehlende/ungültige URL und deaktivierte Verbindung teilen denselben Laufzeit-Fehlertext

`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs`
(`ResolveConnectionAsync`): Der URL-Parse-Fehler wird zwar ins Log geschrieben, die
Anwender-Diagnose ist aber textgleich mit „nicht aktiviert/keine URL" — bei einer
fehlerhaften URL (dem einzigen Fall, in dem dieser Zustand überhaupt im smarten Betrieb
auftreten kann) fehlt der konkrete Parse-Grund in der UI. Der `error`-Wert wird verworfen.
Minor, weil der Log-Eintrag die Diagnose trägt.

### M7 — HTTP 429 als transient ohne besondere Behandlung

`ScmWorkOrderPullErrorClassification`: 429 fällt unter „sonstige nicht permanente Antworten"
→ Minutentakt. Ohne `Retry-After`-Auswertung kann der clientseitige Takt eine
Rate-Limit-Situation dauerhaft am Leben halten. Angesichts des ohnehin moderaten
Minutentakts und der fehlenden Server-429-Semantik im Vertrag als minor eingestuft —
erwähnenswert, weil die Klassifizierung behauptet, „die verbindliche serverseitige
Ablehnungssemantik" abzubilden, ohne 429 zu thematisieren.

### M8 — Doku-/Hinweistext-Delta: Entfernen durch Leereneingabe im UI-Hinweis nicht benannt

`src/Softwareschmiede.App/Views/SettingsView.xaml` (Smart-Token-Hinweis): Der Stored-Hint
erklärt „Neueingabe ersetzt …; bleibt ohne Eingabe erhalten", erwähnt aber nicht, dass
gezieltes Leeren (Eingabe und Löschen bzw. leeres Feld nach manueller Bearbeitung) das Token
entfernt — die RELEASE_NOTES („empty input removes it") versprechen dieses Verhalten jedoch.
Da die PasswordBox nach dem Laden leer ist, das ViewModel aber den gespeicherten Wert hält,
ist das tatsächliche Entfernen für den Anwender praktisch nicht erreichbar, ohne den gespeicherten
Wert zu kennen: Er müsste etwas eingeben und wieder löschen. Das Verhalten entspricht dem
Haupttoken-Muster (Konsistenz gegeben), ist aber ergonomisch unentdeckbar — mindestens die
Doku sollte das präzisieren.

---

## Positivfeststellungen (geprüft und in Ordnung)

- **Token-Trennung vollständig:** Alle produktiven Verbraucher (Push `RemoteStatusRelayService`,
  klassischer Pull `ScmWorkOrderPullService`, Admin `GitHubAppAdminService`, Probe, smarter
  Pull) lösen ausschließlich über `RelayTokenCredentialResolution` auf; kein Restpfad nutzt
  das Haupttoken für den smarten Pull oder umgekehrt. Keine Totcode-Reste des Ein-Token-Modells.
- **Kein Token in eigenen Meldungen/Logs:** Alle selbst formulierten Fehlertexte und
  Logmeldungen sind tokenfrei (verbleibendes Restrisiko ausschließlich über W4).
- **Klassifizierung 400/401/403 permanent, 5xx/Netzwerk/Timeout transient:** korrekt;
  `TaskCanceledException` durch Timeout vs. eigener Abbruch wird sauber über
  `catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }` getrennt —
  an allen vier Fehlerstellen konsistent. CancellationToken ist durchgehend durchgezogen.
- **Eskalationsarithmetik:** 2¹=2, 4, 8, 16, 32, Kappung bei 60 min — kein Off-by-one gegen
  die Spezifikation „2→60"; Thread-Sicherheit des flüchtigen Zustands unter Sperre korrekt;
  Reset bei Erfolg vollständig (Level und Sperrzeitpunkt); Serialität durch
  `PeriodicBackgroundService` gegeben.
- **„Fehlend ohne Netzaufruf"-Pfad:** korrekt verdrahtet — fehlendes Smart-Token verlässt
  `RunOnceAsync` vor jedem HTTP-Aufruf mit ehrlicher, handlungsanleitender Diagnose.
- **Aktivierungsprobe:** seitenefektfreier GET ohne Claim, Consumer-Art deklariert, Abbruchtoken
  respektiert, Häufigkeit ausschließlich anwendergesteuert (pro Aktivierungsversuch einmal),
  nicht-auswertbare Probe fail-closed statt stiller Erfolg — die #586-Lücke ist geschlossen.
- **Persistenzmuster Smart-Token:** deckungsgleich mit dem Haupttoken (leer = entfernen,
  sonst ersetzen, Trim, gezielter `InvalidOperationException`-Fehlerpfad mit Meldung).
- **Doku-Konsistenz:** RELEASE_NOTES, `remote-uebersicht.md`, `ablauf-anwender.md` und die
  XML-Dokumentation der neuen Typen sind weitgehend deckungsgleich mit dem implementierten
  Verhalten; Ausnahmen nur wie unter W2/W3/M8 benannt.

## Nicht prüfbar / out of scope

- Ob `GET /pending` serverseitig wirklich vollständig seitenefektfrei ist (z. B. keine
  Aktualisierung von Abholzeitstempeln), ist aus dem Client-Diff nicht verifizierbar —
  die serverseitige Vertragsaussage wird hier als gegeben angenommen.
- Die Serverseite des Zwei-Token-Modells (Admin-UI, Consumer-Art-Umstellung, Backfill) ist
  nicht Teil dieses Diffs und wurde nicht geprüft.
