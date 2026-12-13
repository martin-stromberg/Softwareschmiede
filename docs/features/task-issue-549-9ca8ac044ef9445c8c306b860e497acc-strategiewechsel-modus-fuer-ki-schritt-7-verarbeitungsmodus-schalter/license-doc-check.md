# Lizenz- und Dokumentationsprüfung — Schritt 7

## Lizenzprüfung

- Es wurden **keine neuen NuGet-/NPM-/externen Laufzeitabhängigkeiten** eingeführt. Die Projektdateien (`.csproj`, `.slnx`, `.props`, `.targets`) sind unverändert.
- Die Copilot CLI wird nicht eingebettet oder weitergegeben. Sie bleibt eine externe, auf dem Anwendersystem installierte Executable und wird nur fail-closed gestartet/geprüft.
- Neue produktive Dateien sind projektinterner Quellcode ohne kopierte Fremdinhalte.
- Es wurden keine Geheimnisse, Tokens oder personenbezogenen Zugangsdaten in Quellcode, Screenshots oder Dokumentation übernommen. Die Screenshots zeigen keine echten Tokens oder Repository-Geheimnisse.

Ergebnis Lizenzprüfung: **Bestanden — keine zusätzlichen Lizenz- oder Attribution-Maßnahmen erforderlich.**

## Dokumentationsprüfung

Aktualisiert wurden:

- `docs/help/einstellungen/beschreibung.md` — fachlicher Verarbeitungsmodus, Gating, Prompt, Rückwechsel/Watermark, harter Fallback-Verzicht
- `docs/help/einstellungen/ablauf-anwender.md` — anwenderseitige Schrittfolge zur Moduswahl und zur Behandlung verweigerter Aktivierung
- `docs/help/einstellungen/ablauf-technisch.md` — technischer Ablauf von Moduslesen, Gating, Drain, Watermark, harten Modusgrenzen und Runtime-Status
- `docs/help/einstellungen/architektur.md` — neue beteiligte Services und Verantwortlichkeiten
- `docs/help/einstellungen/business-rules.md` — Geschäftsregeln des globalen SCM-Verarbeitungsmodus
- `docs/help/einstellungen/datenmodell.md` — neue AppSetting-Schlüssel, `Project.OrchestrationTransitionState`, `ProjectOrchestrationStreamWatermark`
- `docs/help/plugins/copilot-acp-orchestrierung.md` — produktiver UI-Schalter statt veralteter rein interner Aktivierung
- `README.md` — aktueller produktiver Einbettungsstatus der Smart Orchestrierung
- `docs/RELEASE_NOTES.md` — englischer und deutscher Anwenderhinweis auf den neuen Schalter; veraltete Aussage „nur intern/ohne UI-Schalter“ korrigiert
- `changes.log` — neuer Eintrag für Schritt 7

Zusätzlich wurde geprüft, dass keine verbliebenen aktuellen Hilfe-/README-/Release-Notes-Stellen die Smart Orchestrierung weiterhin als „ausschließlich intern aktivierbar“, „rein intern“ oder „ohne UI-Schalter“ beschreiben.

Ergebnis Dokumentationsprüfung: **Bestanden.**
