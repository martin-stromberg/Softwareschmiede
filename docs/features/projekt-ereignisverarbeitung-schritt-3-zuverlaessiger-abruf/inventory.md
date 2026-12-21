# Bestandsaufnahme — Schritt 3: Zuverlässiger Abruf und ehrliche Aktivierung

Stand: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`.
Diese Bestandsaufnahme baut auf der projektweiten Bestandsaufnahme (`docs/projects/projekt-ereignisverarbeitung/inventory.md` + `inventory/client-pull-orchestrierung.md`, `inventory/server-ereignispipeline.md`) auf und ergänzt die für Schritt 3 neu verifizierten Fundstellen — insbesondere die serverseitigen Antworten **nach** dem gemergten Schritt 2 und die codeverifizierten Token-Fakten für AK4.

Detaildokumente:

- [inventory/server-antworten-und-fehlerklassen.md](inventory/server-antworten-und-fehlerklassen.md) — serverseitige Ablehnungssemantik der Pull-Endpunkte nach Schritt 2 (Statuscodes, Fehlertexte, Fail-closed-Regeln)
- [inventory/token-fakten-ak4.md](inventory/token-fakten-ak4.md) — codeverifizierte Fakten zu Token-Doppelnutzung/Koexistenz/Provisionierung/Bestandsinstallationen (Issue-#586-Fragen) mit Optionsbewertung
- [inventory/client-aktivierung-und-laufzeit.md](inventory/client-aktivierung-und-laufzeit.md) — Aktivierungs-Gate, Pull-Dienst, Laufzeitstatus, UI-Anzeige, Testinfrastruktur

## Zusammenfassung der zentralen Belege

1. **Fehlerklassen sind clientseitig zuverlässig unterscheidbar** (Server nach Schritt 2): permanente Ablehnungen kommen als HTTP 400 (Consumer-Art-Konflikt mit spezifischem Fehlertext) bzw. HTTP 401 (Token ungültig/widerrufen); transiente Fälle als Netzwerkfehler (`HttpRequestException`/`TaskCanceledException`) oder HTTP 5xx. Heute wird alles pauschal als transient behandelt (`ScmSmartWorkOrderPullService.cs:234-235`).
2. **Aktivierungs-Gate hat keinen Pull-Bezug:** `ScmProcessingModeService.ValidateSmartActivationAsync` prüft GitHub-App-Status, Migrationsdiagnose, Mehrfachzuordnungen und die Plugin-Kompatibilitätsprobe — aber keinen Probe-Abruf der Pending-Schnittstelle. `GetPendingAsync` ist lesend und seitenefektlfrei (kein Claim) und daher als Probe geeignet.
3. **UI-Anzeige des Laufzeitstatus existiert bereits** (`SettingsViewModel.UpdateSmartOrchestrationRuntimeLines`, Zeilen ~600-633): Der Runtime-Statustext wird in den Einstellungen angezeigt. AK2 erfordert daher keine neue UI, sondern bessere, klassifizierte Meldungstexte — die Anzeige übernimmt sie automatisch.
4. **Token-Doppelnutzung ist codeverifiziert nebenwirkungsfrei (Kernfakt für AK4):** Der SignalR-Hub `StatusRelayHub` (Snapshot-Push) validiert das Token ausschließlich auf Gültigkeit (`RelayTokenValidator.IsValidAsync`) — **ohne** Consumer-Art-Prüfung. Ein als `SmartOrchestration` registriertes Token bedient den Snapshot-Push daher weiterhin. Umgekehrt gilt: Die Pull-Endpunkte erzwingen Token-Art == deklarierte Art — ein einzelnes Token kann niemals beide Pull-Pfade (klassisch + smart) bedienen, wohl aber Push + einen Pull-Pfad.
5. **Die Instanzkonfiguration kennt genau ein Relay-Token** (`AppSettingService.RemoteStatusRelayTokenCredentialTarget`, einzige Credential-Zielstelle); eine Zwei-Token-Konfiguration ist derzeit nicht vorgesehen und wäre Neuentwicklung (Credential, UI, Diagnose).
6. **Backoff-Infrastruktur ist testbar vorhanden:** `Microsoft.Extensions.TimeProvider.Testing` (FakeTimeProvider) ist im Testprojekt referenziert; der Pull-Dienst wird in `ScmSmartWorkOrderPullServiceTests` direkt mit injiziertem `TimeProvider` und HTTP-Harness (`SmartPullApiHarness : HttpMessageHandler`) konstruiert.
7. **Klassischer Pull-Dienst hat dieselbe blinde Klassifizierung** (`ScmWorkOrderPullService.cs:269-270`) — außerhalb des Schritt-3-Scopes (Anforderung betrifft den smarten Pfad), als auftragsfremder Befund zu melden.
8. **Keine resx-Ressourcen im Client:** Die WPF-Anwendung verwendet durchgehend hartkodierte deutsche Strings (kein `*.resx` im Repo) — neue Statustexte folgen dieser Bestandskonvention.
