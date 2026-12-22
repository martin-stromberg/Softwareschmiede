# Code-Review — Schritt 2

Selbstreview (Prozessabweichung: keine Subagenten verfügbar). Schwerpunkte: Horizont-Sicherheit, Idempotenz, Transaktionsintegrität, fail-closed-Verhalten.

## Befunde und Bewertung

1. **Horizont-Durchsetzung (Kern-AK)** — Der Filter `ReceivedUtc >= watermark` gilt in der SQL-Abfrage *und* als In-Schleifen-Wächter (`GitHubWebhookBackfillService`): selbst ein Aufrufer- oder ORM-Fehler kann keinen Beleg vor dem Horizont durchlassen. Der effektive Horizont ist `max(Bereitstellung, Erstregistrierung)`; ohne Bereitstellungs-Watermark wird gar nicht nachgerüstet (Verweigerung statt unbegrenztem Scan). ✅
2. **Generationslogik** — `EnsureGenerationAsync` zählt den *persistierten* Stand vor der laufenden Token-Änderung; Watermark- und Token-Schreiben erfolgen in demselben `SaveChanges` (eine Transaktion). Der Kommentar dokumentiert die Rennbedingungsfreiheit gegenüber dem eigenen neuen/umgehängten Token. Restrisiko: Zwei gleichzeitige Ersttoken-Transaktionen derselben Art könnten beide „keine aktiven Vorgänger" lesen — die Watermark wird dann zweimal auf nahezu denselben Zeitpunkt gesetzt; fachlich harmlos (Horizont diff um Millisekunden, Idempotenz der Nachrüstung dedupliziert). Akzeptiert und hier dokumentiert.
3. **Offset-Paginierung über additive Tabelle** — Rohbelege werden nie umsortiert, die Retention leert nur Payloads (Zählen als `notReconstructable` statt lautlos). Durch die consumer-spezifische Dedupe sind Scan-Rennbedingungen unschädlich. ✅
4. **MCP-Absicherung** — `UseWhen`-Branch *vor* `UseAuthentication`: kein Cookie-Weg, kein Query-Token, 401 mit `WWW-Authenticate: Bearer`. Das Tool selbst ist bewusst authentifizierungsagnostisch. `IServiceScopeFactory` pro Aufruf, da `StatusServerUpdateService` scoped ist. Die Installation verlangt `confirmDowntime=true` — das Tool kann nicht versehentlich den Server neu starten. ✅
5. **Reconciliation-Härtung** — Baseline-Floor begrenzt nur den *ersten* Scan (`LastScanUtc == null`); bestehende Checkpoints laufen unverändert weiter (kein Rückschritt der klassischen Aufholjagd). Der Kandidaten-Filter wendet den Art-Horizont zusätzlich beim Fanout an. ✅
6. **Retention** — Nur `Completed` wird nach 30 Tagen entfernt; `Failed` bleibt persistent und in der Fehlersicht zählbar/sichtbar. ✅
7. **Best-effort-Zählung im 401-Pfad** — Zählfehler verändern weder Statuscode noch Antwort; Antwortverhalten unverändert durch bestehende Tests belegt. ✅
8. **Formatierung/Statik** — `dotnet format --verify-no-changes` sauber; 0 Warnungen im Solution-Build (CS1591 als Fehler — XML-Docs vollständig). ✅

## Geringfügige Hinweise (kein Handlungsbedarf vor Abnahme)

- `RenderEventErrorStates` begrenzt die Auftragsliste auf 200 mit Hinweiszeile — bewusstes UI-Budget.
- Die MCP-Tool-Antwort ist ein strukturierter Schlüssel-Wert-Text statt JSON — für den maschinellen Trigger-Zweck ausreichend und eindeutig; eine spätere Verschärfung zu JSON ist rückwärtskompatibel möglich.

## Ergebnis

Keine blockierenden Befunde. Die sicherheitsrelevanten Invarianten (Horizont niemals unterschreiten, kein stiller Verlust, fail-closed) sind im Code mehrfach abgesichert und testbelegt.
