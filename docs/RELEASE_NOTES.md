# Release Notes

## Important Notes Before Update

- There are no special notices.

## What's New

- The Devin plugin now offers a session-mode setting (`Konsole`/`ACP`); the proven console mode remains the default and fallback, and other AI plugins are unchanged.
- ACP mode renders the session as a structured chat history with answers, thoughts, tool calls including status, and plans, plus automatic scrolling and a prompt input box.
- Permission requests appear as answerable inline cards; overlapping requests are queued so that none is lost.
- SCM events are delivered to Devin in ACP mode as structured protocol prompts instead of terminal input simulation.
- In ACP mode, the volatile session recording can be exported as a `.acptranscript` JSONL file instead of `.raw`/`.clireplay`; it remains available only until the application exits.
- ACP startup problems are reported in plain language, and switching back to console mode remains possible.
- New local feedback channel for invalid CLI response files in the SCM exchange: a stable but unreadable `accepted.json`, `actions/{id}.json` or `complete.json` no longer sends the event straight to "Verarbeitung ungeklärt" — the application now publishes an `error.json` report into the attempt directory naming the affected file, the error kind (`parse` vs. `schema`) and the parser details (message, line and byte position) together with a correction request; the event then waits for a corrected drop in the same attempt without consuming a delivery attempt and only escalates to "Verarbeitung ungeklärt" after `ScmEvents:MaxResponseCorrectionRounds` (default 3) distinct faulty drops — the delivered CLI prompt documents the new `errorPath`/`errorSchema` channel so the CLI can watch for and fix the file itself.

## Wichtige Hinweise vor dem Update

- Es gibt keine besonderen Hinweise.

## Neuerungen

- Das Devin-Plugin bietet jetzt eine Session-Modus-Einstellung (`Konsole`/`ACP`); der bewährte Konsolenmodus bleibt Standard und Fallback, andere KI-Plugins bleiben unverändert.
- Der ACP-Modus zeigt die Sitzung als strukturierten Chatverlauf mit Antworten, Gedanken, Werkzeugaufrufen inklusive Status und Plänen sowie automatischem Scrollen und einer Prompt-Eingabezeile.
- Berechtigungsanfragen erscheinen als beantwortbare Inline-Karten; überlappende Anfragen werden in eine Warteschlange gestellt, damit keine verloren geht.
- SCM-Ereignisse werden Devin im ACP-Modus als strukturierte Protokoll-Prompts statt per Terminal-Eingabesimulation zugestellt.
- Im ACP-Modus kann der flüchtige Sitzungsmitschnitt als `.acptranscript`-JSONL-Datei statt `.raw`/`.clireplay` exportiert werden; er bleibt nur bis zum Ende der Anwendung verfügbar.
- ACP-Startprobleme werden laienverständlich gemeldet, und die Rückkehr zum Konsolenmodus bleibt möglich.
- Neuer lokaler Rückkanal für ungültige CLI-Antwortdateien im SCM-Austausch: Eine stabil abgelegte, aber unlesbare `accepted.json`, `actions/{id}.json` oder `complete.json` führt nicht mehr sofort zu „Verarbeitung ungeklärt" — die Anwendung veröffentlicht stattdessen eine `error.json`-Fehler-Rückmeldung im Versuchsverzeichnis, die die betroffene Datei, die Fehlerart (`parse` vs. `schema`) und die Parser-Details (Meldung, Zeilen- und Byteposition) samt Korrekturaufforderung benennt; das Ereignis wartet anschließend auf eine korrigierte Ablage im selben Versuch, ohne einen Zustellversuch zu verbrauchen, und geht erst nach `ScmEvents:MaxResponseCorrectionRounds` (Default 3) unterschiedlichen fehlerhaften Ablagen in „Verarbeitung ungeklärt" — der zugestellte CLI-Prompt dokumentiert den neuen `errorPath`/`errorSchema`-Kanal, damit die CLI die Fehlerdatei beim Polling mitbeobachten und die benannte Datei selbst korrigiert erneut ablegen kann.
