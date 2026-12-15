# Bestandsaufnahme – Schritt 5: Zeitmarken im ACP-Verlauf

## Relevante Bestandsbausteine

| Baustein | Ort | Befund |
|---|---|---|
| ACP-Ereignismodell | `src/Softwareschmiede/Infrastructure/Acp/AcpSessionEvent.cs` | Jedes normalisierte Ereignis trägt bereits `Kind`, `Sequence`, `TimestampUtc` und optional `ToolCallId`; keine Erweiterung des Protokollmodells nötig. |
| Ereigniserzeugung | `src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs` (`AppendEvent`, ca. Zeile 595) | Sequenz und UTC-Zeitpunkt werden zentral beim Ereigniseingang vergeben; dadurch ist ereigniszeitpunktbasierte Ableitung möglich. |
| Verlaufs-ViewModel | `src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs` | Hydratisiert zuerst das geordnete Eventlog und verarbeitet spätere Live-Events über dieselbe `AppendEvent`-Methode; vorhandene Sequence-Deduplizierung. Streaming-Chunks werden bei direkt aufeinanderfolgender gleicher Art zusammengeführt. Tool-Updates wurden bisher in-place zusammengeführt, nicht verschoben. |
| Verlaufs-UI | `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml(+cs)` | TemplateSelector besitzt je Eintragsart eigene DataTemplates; bestehende dezente Theme-Ressourcen `SecondaryTextBrush` und `BorderBrush` sind in beiden Themes gepflegt und kontrastgetestet. |
| Control-Tests | `src/Softwareschmiede.Tests/App/Controls/AcpSessionControlTests*.cs` | XAML-Struktur- und Theme-Kontrasttests vorhanden. |
| ViewModel-Tests | `src/Softwareschmiede.Tests/App/ViewModels/AcpSessionViewModelTests.cs` | `ReplayableFakeAcpSession` erlaubt frei skriptierte Hydratisierungs- und Live-Ereignisse; `Microsoft.Extensions.TimeProvider.Testing` ist bereits als Testabhängigkeit vorhanden. |
| Konsolidierter E2E | `src/Softwareschmiede.Tests/E2E/E2E_AcpSessionMode.cs` | Ein einziger `E2E_AcpSessionMode`-Lauf deckt strukturierte UI, Permission, Prompt-Verhalten, Tool-Statusfarben, Reattach-Hydratisierung und Transkript ab. Der Testserver sendet bereits `tool_call` und später `tool_call_update`. |
| Screenshot-Infrastruktur | `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs` (`CaptureEvidence`) | Screenshots entstehen nur bei gesetztem `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`. |

## Ausgangsrisiken

- Zeitmarken verändern die Anzahl der `Entries`; Bestandstests mit ungefilterten `Single()`/Zählungen müssen präzise auf fachliche Ausgaben filtern.
- Die Verschieberegel für Tool-Karten verändert bewusst die bisherige In-place-Position. Das ist keine Regression, sondern verbindlicher Vertrag.
- Verwaiste Zeitmarken sind ausdrücklich akzeptiert und dürfen nicht „wegoptimiert“ werden.
- Die erste Minute des Verlaufs benötigt Datumsanzeige; Folgeminuten desselben Tages sollen sparsam bleiben.

## Abhängigkeiten/Lizenzen

Keine neue Drittanbieter-Abhängigkeit erforderlich. `Microsoft.Extensions.TimeProvider.Testing` ist bereits im Testprojekt vorhanden und wird nur testseitig genutzt.
