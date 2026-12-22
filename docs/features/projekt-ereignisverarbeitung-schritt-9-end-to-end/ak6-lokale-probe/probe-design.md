# AK6 — Lokale Probe der Kette: Design und Ausführungsstand

**Datum:** 2026-12-22 · **Status: Design festgelegt, Ausführung als nächster Schritt vorgesehen (siehe unten — Sequenzierungsentscheidung)**

## Ansatz (Designentscheidung)

Die lokale Probe wird als **konsolidierte, gezielt gefilterte Wiederholung der bereits existierenden und in den Schritten 2–7 einzeln grün nachgewiesenen Test-Suiten** ausgeführt, plus einer expliziten End-to-End-Verkettung der drei Stufen in einem Lauf. Begründung: Die Kette Webhook-Simulation → Pull → Orchestrierung ist im Repo bereits durch echte Testhost-basierte Integrationstests abgedeckt; eine neu geschriebene Simulation würde dieselben Pfade erneut implementieren. Mehrwert der AK6-Probe ist der **eine konsolidierte, aktuelle, gegen den finalen Schritt-1–8-Gesamtstand laufende Nachweis** (die Einzelnachweise der Schritte liefen gegen deren jeweilige Zwischenstände).

## Drei Stufen der Probe

1. **Webhook-Simulation gegen lokalen Server-Testhost** — `server/Softwareschmiede.StatusServer.Tests/` mit `StatusWebApplicationFactory` (WebApplicationFactory-Testhost):
   - `GitHub/GitHubWebhookEndpointTests.cs`, `GitHubWebhookExtendedEndpointTests.cs`, `GitHubWebhookWorkOrderEndpointTests.cs` — HMAC-signierte künstliche GitHub-Webhooks (issues/opened, issues/assigned u. a.) gegen den Testhost; Nachweis: Annahme, Signaturprüfung, Dedup, Fanout in `ScmWorkOrders` je Consumer-Art.
   - `ScmWorkOrderPullEndpointTests_*` — Pull/Claim/Completion, Consumer-Trennung fail-closed, Watermark-Kontinuität.
   - Filter-Vorschlag: `--filter "FullyQualifiedName~GitHubWebhook|FullyQualifiedName~ScmWorkOrderPull"`.
2. **Pull- und Verarbeitungsclient** — clientseitige Tests in `src/Softwareschmiede.Tests` (Schritt-3-/4-Artefakte): Pull-Abruf, Watermark-Fortschritt, Watchdog/Turn-Timeout-Pfade (gefiltert, ohne OsInterface).
3. **Orchestrierung mit AcpTestServer** — `Softwareschmiede.AcpTestServer` (Szenario `happy` über `%TEMP%\acp-testserver-scenario.txt`): Session-Aufbau über die echte Plugin-Kette mit Prompt-Vertrag und Skill-Brücke (Test-Skill im Benutzerverzeichnis ist seit Schritt 8 real vorhanden — beobachten, ob der Skill-Inhalt in der Session ankommt), Batching zweier enger Ereignisse (2s-Sammelfenster, Schritt 7), Störungspfade stichprobenartig (`no-permission`/`exit`).
   - Einschlägige Testdateien u. a.: `src/Softwareschmiede.Tests/Application/Services/AiExecutionServiceAcpTests.cs`, `OrchestrationPluginCertificationVersionProbeTests.cs` sowie die Schritt-6/7-Orchestrierungstests (IntegrationTests-Projekt).

## Ausführungsregeln (Leitplanke 2)

- Voller Build vor den Tests, kein `--no-build`, niemals `dotnet test` im Hintergrund.
- Stabile Lane: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`; Server-Tests separat: `dotnet test server/Softwareschmiede.StatusServer.Tests/...` (kein ConPTY-Bezug).
- Protokollartefakt: `ak6-lokale-probe/protokoll.md` mit Befehlen, exakten Zählern (bestanden/fehlgeschlagen/übersprungen), Exit-Codes je Stufe.

## Ausführungsstand und Sequenzierung

**Noch nicht ausgeführt** — ehrlicher Stand. Begründung der Sequenzierung:

1. Die externe Nachweisführung (Teil B) ist ohnehin vollständig durch die Nutzerhandlungen U1–U8 blockiert (`vorbereitung-nachweis/testinstallation-zustand.md`) — insbesondere durch den kritischen Befund, dass die Testinstallation die Schritt-1–8-Funktionalität noch gar nicht enthält und ein Update mit zwingendem Neustart erforderlich ist.
2. Die AK6-Probe ist Voraussetzung für **Teil B**, nicht für die Nutzerhandlungen. Sie kann parallel zur Wartezeit auf U1–U8 ausgeführt werden — dafür ist sie zeitlich besser platziert als in dieser Vorbereitungsphase, weil die vollständige Build+Test-Lane (mehrere Suiten) erhebliche Laufzeit hat.
3. Zusätzlicher fachlicher Grund: Die Probe gegen den **finalen Gesamtstand** ist nur dann aussagekräftig, wenn klar ist, welcher Commit-Stand tatsächlich in die Testinstallation gelangt (U2). Läuft die Probe vorher, muss sie ggf. bei einem späteren Stand erneut laufen.

**Empfohlene konkrete Sequenz:** (a) Nutzer klärt U1/U2 (Update-Stand) → (b) Agent führt AK6-Probe gegen genau den Commit-Stand aus, der in die Installation gelangen soll (grüne Probe = implizite Qualitätskontrolle des Update-Stands!) → (c) Nutzerhandlungen U3–U8 → (d) Teil B. So dient die AK6-Probe doppelt: als lokaler Kettennachweis und als Update-Gate.
