# Abnahmeprüfung – Entwicklungsschritt 3

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- Die Zuordnung eingehender Webhooks zur richtigen App-Anbindung wird über eine anbindungsspezifische Webhook-URL gelöst: `POST /api/github-apps/{anbindungs-id}/webhook`. Das ist eine technische Umsetzungsentscheidung innerhalb der Anforderung; die Kundenanforderung selbst wurde nicht verändert.
- Der Schritt wurde ohne Merge und ohne Push auf dem Schritt-Branch abgeschlossen, wie vom Unteragenten-Auftrag vorgegeben.

## Hinweise

Geprüft gegen `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/project-plan.md`, Abschnitt „Schritt 3: Öffentlich erreichbarer Webhook-Endpunkt mit HMAC-Signaturvalidierung".

**Akzeptanzkriterien im Einzelnen:**

1. **Öffentlich erreichbarer Endpunkt, auch mit PathBase** — erfüllt. `server/Softwareschmiede.StatusServer/Endpoints/GitHubWebhookEndpoints.cs` mappt `POST /api/github-apps/{connectionId:guid}/webhook` anonym; `Program.cs` registriert ihn hinter der bestehenden `UsePathBase`-Pipeline. Der HTTP-Test `Webhook_RequiresGitHubHeadersAndWorksBelowPathBase` ruft denselben Endpunkt unter `/softwareschmiede` erfolgreich auf.
2. **Gültige `X-Hub-Signature-256` wird akzeptiert und zügig mit 2xx quittiert** — erfüllt. `GitHubWebhookSignatureValidator` berechnet HMAC-SHA256 über den exakten rohen Request-Body mit dem anbindungsspezifischen Webhook Secret und vergleicht den Digest zeitkonstant. Erfolgreiche Zustellungen werden erst nach durablem Insert mit `202 Accepted` quittiert; es findet keine weitere blockierende Verarbeitung statt.
3. **Ungültige oder fehlende Signatur wird verworfen ohne Verarbeitungswirkung** — erfüllt. Die Signaturprüfung liegt vor jeder Speicherung; Tests für fehlende, malformed und falsche Signatur zeigen 401 und eine leere `GitHubWebhookDeliveries`-Tabelle.
4. **Mehrfachzustellungen derselben `X-GitHub-Delivery` werden dedupliziert** — erfüllt. `GitHubWebhookIngestionService` prüft die normalisierte Kennung vor dem Insert; der eindeutige Index `IX_GitHubWebhookDeliveries_DeliveryId` schützt zusätzlich gegen parallele Zustellungen. Duplikate erhalten 202 mit `duplicate`, erzeugen aber keine zweite Zeile oder Verarbeitungswirkung.
5. **Fehler ohne dauerhafte Speicherung werden mit 5xx beantwortet** — erfüllt für serverseitige Fehler: nicht lesbares Secret → 503, Speicherfehler → 500. Der Test `Webhook_StorageFailureReturnsServerErrorForRedelivery` ersetzt den Ingestion-Service durch eine fehlschlagende Implementierung und weist 500 ohne Annahmebeleg nach. Clientseitig unheilbare Fälle bleiben fachlich korrekt 400/401/404/413.
6. **Bei mehreren konfigurierten Apps wird das korrekte Secret verwendet** — erfüllt. Die serverseitige Anbindungs-GUID in der URL bestimmt eindeutig die Anbindung und damit das Secret. `Webhook_UsesCorrectSecretForEachConfiguredAppConnection` zeigt, dass Secret A am Endpunkt B ebenso abgelehnt wird wie Secret B am Endpunkt A, während die korrekten Paare akzeptiert werden.
7. **Empfang hängt nicht an der menschlichen Cookie-Anmeldung** — erfüllt. Der Endpunkt ist `.AllowAnonymous()`; Tests senden weder Cookie noch Relay-Token und werden ausschließlich über die HMAC-Signatur authentifiziert.

**Schritt-5-Anschlussfähigkeit:** `GitHubWebhookDelivery` speichert Anbindung, Delivery-Kennung, Eventtyp, unveränderte Raw-Payload, Payload-SHA256 und Empfangszeitpunkt persistent in SQLite (`Migrations/20261205102027_GitHubWebhookDeliveries.cs`). Damit kann Schritt 5 die Transformation in das generische SCM-Modell und die Auftragsanlage ergänzen, ohne den Empfang oder die Idempotenz neu erfinden zu müssen. Es wurde bewusst keine SCM-Transformation, kein Arbeitsauftragsmodell und keine Installationserkennung vorweggenommen.

**Zusätzliche technische Korrektur:** Der bisher prozessglobale statische `PageShell.BasePath` wurde request-lokal (`AsyncLocal` aus der konfigurierten externen PathBase) geführt, weil der neue PathBase-Test parallele Serverinstanzen im selben Testprozess beeinflusste. Das ist keine fachliche Erweiterung, sondern eine notwendige Betriebs-/Testisolationskorrektur im selben Reverse-Proxy-Themenbereich.

**Testnachweise (selbst ausgeführt, synchron, vollständiger Build vorab):**

- `dotnet build Softwareschmiede.slnx --configuration Debug` — erfolgreich, 0 Warnungen, 0 Fehler.
- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --configuration Debug --logger "console;verbosity=minimal"` — **211/211 bestanden**, 0 fehlgeschlagen, 0 übersprungen.
- `dotnet format Softwareschmiede.slnx --verify-no-changes` — erfolgreich.
- `git diff --check` — erfolgreich.

**Dokumentation:** aktualisiert in `server/README.md`, `docs/help/status-webseite/api.md`, `ablauf-technisch.md`, `architektur.md`, `business-rules.md`, `datenmodell.md`, `installation.md` sowie `docs/RELEASE_NOTES.md`.
