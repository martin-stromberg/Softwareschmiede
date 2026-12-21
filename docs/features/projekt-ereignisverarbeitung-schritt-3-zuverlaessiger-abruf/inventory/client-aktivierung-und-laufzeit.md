# Client: Aktivierungs-Gate, Pull-Dienst, Laufzeitstatus, UI, Tests

Verifiziert am 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`.

## 1. Aktivierungs-Gate

- `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs` — `ValidateSmartActivationAsync` (Zeilen 93-224) sammelt alle Verweigerungsgründe: GitHub-App-Status (`IGitHubAppAdminService.GetStatusAsync`), Migrationsdiagnose, Repository-Mehrfachzuordnungen (`db.GitRepositories … UniquenessConflict`), danach — nur wenn die billigen Vorprüfungen frei sind — die teure Plugin-Kompatibilitätsprobe (`IOrchestrationPluginCertificationService`).
- Ergebnistyp: `SmartOrchestrationActivationGateResult(bool Allowed, IReadOnlyList<string> Reasons, string? CertificationCheckId)` — es gibt **keinen Warnungskanal**; Gründe sind stets verweigernde Gründe.
- Der Dienst hat bereits `AppSettingService settings` und optional `ICredentialStore credentialStore` im Konstruktor — die für einen Probe-Abruf benötigten Konfigurationsquellen (Remote-Status-URL, Aktivierung, Relay-Token) sind damit ohne neue DI-Abhängigkeiten erreichbar; der `ScmWorkOrderPullClient` ist als Singleton registriert (`App.xaml.cs:457`) und kann zusätzlich injiziert werden.
- Der Probe-Abruf `GetPendingAsync` ist lesend und seitenefektfrei: Er listet bis zu `maxCount` abholbare Aufträge, reserviert aber nichts (Reservierung erfolgt ausschließlich über `POST /claims`). Eine Probe mit `maxCount=1` und deklarierter Art `SmartOrchestration` verändert keinen Server-Zustand.
- Aktivierungs-/Wechselfluss: `ChangeModeAsync` (Zeilen 250-481) ruft das Gate nur bei Neuausrichtung (Moduswechsel, Pluginwechsel, Devin-Pfadänderung) — die Probe gehört in `ValidateSmartActivationAsync`, damit alle diese Pfade sie durchlaufen.
- Der interne Nebenpfad (`SetSmartOrchestrationInternalEnabledAsync` in Tests/Installationspfaden) setzt den Modus ohne Gate — dokumentierter Altbestand, kein UI-exponierter Weg.

## 2. Pull-Dienst und Fehlerbehandlung

- `ScmSmartWorkOrderPullService` (236 Zeilen) — Singleton + HostedService (`App.xaml.cs:510-511`), Takt 60 s (`ScmEventOptions.PollInterval`), `TimeProvider` ist injizierbar.
- `IsTransientCommunicationError` (Zeilen 234-235): `HttpRequestException or ScmWorkOrderPullApiException or TaskCanceledException` — pauschal „transient". **Kernbefund des Schritts.**
- Fehlerpfade mit `runtimeStatus.ReportError(...)`: Verbindungsauflösung (Zeilen 56-59), Pending-Abruf (102-104), Protokollversion (112-114), Release-Übertragung (165-167), Completion-Übertragung (191-193), Einzelauftrag-Kommunikationsfehler (225-227). Alle Texte sind generische Festtexte ohne Server-Detail.
- Erfolgsfall: `runtimeStatus.Clear()` (Zeile 120) unmittelbar nach protokollkompatiblem Pending-Abruf — ein früherer Fehlerzustand heilt damit automatisch sichtbar.
- `PeriodicBackgroundService.ExecuteAsync` fängt alle Ausnahmen je Durchlauf und wartet das Intervall — ein „Überspringen" eines Takts innerhalb von `RunOnceAsync` ist der natürliche Backoff-Mechanismus (frühzeitige Rückkehr ohne Server-Aufruf).
- Der Dienst ist prozessweit genau eine Instanz — eskalierte Backoff-Zustände können in Instanzfeldern gehalten werden (thread-sicher zu gestalten: `RunOnceAsync` läuft streng sequenziert, da die Schleife seriell ist; dennoch können Tests parallel zugreifen).

## 3. Laufzeitstatus und UI

- `SmartOrchestrationRuntimeStatus`: thread-sicherer flüchtiger Statuscontainer, `ReportError` dedupliziert gleichlautende Meldungen, `Clear()` nach erfolgreichem Pull. Keine Fehlerklassen-Typisierung — nur Freitext.
- Anzeige: `SettingsViewModel.UpdateSmartOrchestrationRuntimeLines` (Zeilen ~600-633) — zeigt `ErrorMessage` mit Sichtbarkeitszeitpunkt und Plugin-Kontext in den Einstellungen; Aktualisierung über `Changed`-Event. **Keine neue UI nötig**: bessere Meldungstexte erscheinen automatisch.
- Der Client-Exception-Text enthält bereits das Server-Fehlerdetail (`ScmWorkOrderPullClient.SendAsync` Zeilen 116-125 + `ReadErrorDetailAsync`): Für die konkrete Ursachenangabe muss das Detail in den Runtime-Status übernommen werden (geheimnisfrei — `ReportError` redacted bereits über `OrchestrationSecretRedactor`).

## 4. Testinfrastruktur

- `src/Softwareschmiede.Tests/Application/Services/ScmSmartWorkOrderPullServiceTests.cs` — Fixture mit echter SQLite-DB, `SmartPullApiHarness : HttpMessageHandler` (skriptierbarer HTTP-Serverdouble), injizierbarer `TimeProvider`, `InMemoryCredentialStore`. Der Dienst wird direkt konstruiert (Zeile ~265).
- `Microsoft.Extensions.TimeProvider.Testing` 11.1.0 ist referenziert (csproj Zeile 33) — `FakeTimeProvider` für Backoff-Tests verfügbar.
- `ScmProcessingModeServiceTests` existiert (`src/Softwareschmiede.Tests/Application/Services/`) — Gate-Tests mit gemocktem `IGitHubAppAdminService`/Zertifizierungsdienst; hier kommen Probe-Tests hinzu.
- Koexistenz-Nachweis (AK5): Serverseitig existiert `server/Softwareschmiede.StatusServer.Tests`; clientseitig kann der Nachweis als Integrationstest gegen einen gehosteten Testserver oder als Vertragstest des Hub-Verhaltens geführt werden — die art-agnostische Hub-Validierung ist serverseitig belegt (siehe `token-fakten-ak4.md`).

## 5. Auftragsfremder Befund (nur melden, nicht umsetzen)

- Der **klassische** Pull-Dienst `ScmWorkOrderPullService` hat dieselbe pauschale Fehlklassifizierung (`IsTransientCommunicationError`, Zeilen 269-270). Die Anforderung betrifft ausschließlich den smarten Pfad; eine Spiegelung der Korrektur auf den klassischen Dienst ist **nicht** Teil dieses Schritts und wird als Befund gemeldet.
