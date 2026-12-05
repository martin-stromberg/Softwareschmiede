# Release Notes

## Important Notes Before Update

- There are no special notices.

## What's New

- The status server now transforms validated `issues.opened`, `issue_comment.created` and `pull_request.opened` GitHub App webhooks into the generic SCM event model and persists them atomically with the raw delivery as installation-scoped SCM work orders; the SCM-neutral buffer deduplicates logical redeliveries, survives server restarts without any connected Softwareschmiede instance, and prepares atomic leasing, bounded retries and 30-day terminal-state retention for the later pickup API.
- The status server now detects which repositories each managed GitHub App is installed on and stores the installation-to-repository mapping persistently, kept separate per app installation: incoming `installation`/`installation_repositories` webhooks update the mapping immediately, and a rare periodic sync against the GitHub App API (configurable via `GitHubInstallationSync`, default every 6 hours) corrects missed webhooks and server outages.
- The status server now accepts public GitHub App webhooks on per-connection URLs, validates `X-Hub-Signature-256` against the stored webhook secret, deduplicates redeliveries by `X-GitHub-Delivery`, persists accepted deliveries durably before acknowledging them, and answers storage failures with 5xx so GitHub retries.
- The status server now provides a relay-token-protected JSON admin API for managing GitHub App connections; private keys and webhook secrets are stored AES-256-GCM-encrypted in a separate secret store and are never returned by the API.
- Configurable database location (issue #541): the settings now offer a choice between the automatic separation by release channel (default, unchanged behavior) and a custom storage location for the database.
- When switching the database location, an existing database in the target path is used directly; otherwise a three-way prompt asks whether the previous database should be copied over (copy / start fresh / cancel).
- Changing the database location takes effect on restart — either immediately or at the next regular start; the currently effective path is shown in the settings.
- If copying the database fails, the application falls back to the previous data instead of losing it.
- The Devin plugin now offers a session-mode setting (`Konsole`/`ACP`); the proven console mode remains the default and fallback, and other AI plugins are unchanged.
- ACP mode renders the session as a structured chat history with answers, thoughts, tool calls including status, and plans, plus automatic scrolling and a prompt input box.
- Permission requests appear as answerable inline cards; overlapping requests are queued so that none is lost.
- SCM events are delivered to Devin in ACP mode as structured protocol prompts instead of terminal input simulation.
- In ACP mode, the volatile session recording can be exported as a `.acptranscript` JSONL file instead of `.raw`/`.clireplay`; it remains available only until the application exits.
- ACP startup problems are reported in plain language, and switching back to console mode remains possible.
- New local feedback channel for invalid CLI response files in the SCM exchange: a stable but unreadable `accepted.json`, `actions/{id}.json` or `complete.json` no longer sends the event straight to "Verarbeitung ungeklärt" — the application now publishes an `error.json` report into the attempt directory naming the affected file, the error kind (`parse` vs. `schema`) and the parser details (message, line and byte position) together with a correction request; the event then waits for a corrected drop in the same attempt without consuming a delivery attempt and only escalates to "Verarbeitung ungeklärt" after `ScmEvents:MaxResponseCorrectionRounds` (default 3) distinct faulty drops — the delivered CLI prompt documents the new `errorPath`/`errorSchema` channel so the CLI can watch for and fix the file itself.

## Wichtige Hinweise vor dem Update

- Der StatusServer benötigt für den verschlüsselten SecretStorage der GitHub-App-Anbindungen produktiv zwingend den Master-Schlüssel über die Konfiguration `SecretStorage:MasterKey` (bzw. Umgebungsvariable `SecretStorage__MasterKey`, Base64-kodierter 32-Byte-Wert); ohne ihn scheitert der Serverstart außerhalb der Development-Umgebung. Der bisherige lokale `master.key`-Fallback gilt nur noch im Entwicklungsmodus — ein vorhandener Base64-Wert aus `master.key` kann unverändert in die Konfiguration übernommen werden.

## Neuerungen

- Der StatusServer transformiert validierte `issues.opened`-, `issue_comment.created`- und `pull_request.opened`-Webhooks jetzt in das generische SCM-Ereignismodell und speichert sie atomar mit dem Rohbeleg als installationsbezogene SCM-Arbeitsaufträge; der SCM-neutrale Puffer dedupliziert fachliche Wiederholungen, übersteht Server-Neustarts ohne verbundene Softwareschmiede-Instanz und bereitet atomare Reservierung, begrenzte Wiederholungen sowie 30-tägige Endstatus-Aufbewahrung für die spätere Abholschnittstelle vor.
- Der StatusServer erkennt jetzt, auf welchen Repositories eine verwaltete GitHub App installiert ist, und speichert die Installation↔Repository-Zuordnung dauerhaft und je App-Installation getrennt: Eingehende `installation`/`installation_repositories`-Webhooks aktualisieren die Zuordnung zeitnah, und ein seltener periodischer Abgleich über die GitHub-App-API (konfigurierbar über `GitHubInstallationSync`, standardmäßig alle 6 Stunden) korrigiert verpasste Webhooks und Serverausfälle.
- Der StatusServer nimmt öffentliche GitHub-App-Webhooks auf anbindungsspezifischen URLs entgegen, validiert `X-Hub-Signature-256` gegen das gespeicherte Webhook Secret, dedupliziert Wiederholungen über `X-GitHub-Delivery`, speichert angenommene Zustellungen dauerhaft vor der Quittierung und beantwortet Speicherfehler mit 5xx, damit GitHub erneut zustellt.
- Der StatusServer bietet jetzt eine relay-token-geschützte JSON-Admin-API zur Verwaltung von GitHub-App-Anbindungen; Private Keys und Webhook Secrets werden AES-256-GCM-verschlüsselt in einem separaten SecretStorage abgelegt und niemals über die API zurückgegeben.
- Konfigurierbarer Datenbankpfad (Issue #541): In den Einstellungen ist jetzt wählbar zwischen der automatischen Trennung nach Release-Art (Standard, bisheriges Verhalten) und einem eigenen Speicherort für die Datenbank.
- Beim Wechsel des Speicherorts wird eine im Zielpfad vorhandene Datenbank direkt verwendet; andernfalls fragt eine Drei-Wege-Abfrage, ob die bisherige Datenbank übernommen werden soll (Übernehmen / Frisch starten / Abbrechen).
- Der Wechsel des Datenbankpfads wird per Neustart wirksam — wahlweise sofort oder beim nächsten regulären Start; der aktuell wirksame Pfad wird in den Einstellungen angezeigt.
- Scheitert die Übernahme der Datenbank, startet die Anwendung mit dem bisherigen Datenbestand, statt Daten zu verlieren.
- Das Devin-Plugin bietet jetzt eine Session-Modus-Einstellung (`Konsole`/`ACP`); der bewährte Konsolenmodus bleibt Standard und Fallback, andere KI-Plugins bleiben unverändert.
- Der ACP-Modus zeigt die Sitzung als strukturierten Chatverlauf mit Antworten, Gedanken, Werkzeugaufrufen inklusive Status und Plänen sowie automatischem Scrollen und einer Prompt-Eingabezeile.
- Berechtigungsanfragen erscheinen als beantwortbare Inline-Karten; überlappende Anfragen werden in eine Warteschlange gestellt, damit keine verloren geht.
- SCM-Ereignisse werden Devin im ACP-Modus als strukturierte Protokoll-Prompts statt per Terminal-Eingabesimulation zugestellt.
- Im ACP-Modus kann der flüchtige Sitzungsmitschnitt als `.acptranscript`-JSONL-Datei statt `.raw`/`.clireplay` exportiert werden; er bleibt nur bis zum Ende der Anwendung verfügbar.
- ACP-Startprobleme werden laienverständlich gemeldet, und die Rückkehr zum Konsolenmodus bleibt möglich.
- Neuer lokaler Rückkanal für ungültige CLI-Antwortdateien im SCM-Austausch: Eine stabil abgelegte, aber unlesbare `accepted.json`, `actions/{id}.json` oder `complete.json` führt nicht mehr sofort zu „Verarbeitung ungeklärt" — die Anwendung veröffentlicht stattdessen eine `error.json`-Fehler-Rückmeldung im Versuchsverzeichnis, die die betroffene Datei, die Fehlerart (`parse` vs. `schema`) und die Parser-Details (Meldung, Zeilen- und Byteposition) samt Korrekturaufforderung benennt; das Ereignis wartet anschließend auf eine korrigierte Ablage im selben Versuch, ohne einen Zustellversuch zu verbrauchen, und geht erst nach `ScmEvents:MaxResponseCorrectionRounds` (Default 3) unterschiedlichen fehlerhaften Ablagen in „Verarbeitung ungeklärt" — der zugestellte CLI-Prompt dokumentiert den neuen `errorPath`/`errorSchema`-Kanal, damit die CLI die Fehlerdatei beim Polling mitbeobachten und die benannte Datei selbst korrigiert erneut ablegen kann.
