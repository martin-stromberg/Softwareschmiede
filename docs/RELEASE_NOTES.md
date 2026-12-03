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

## Wichtige Hinweise vor dem Update

- Es gibt keine besonderen Hinweise.

## Neuerungen

- Das Devin-Plugin bietet jetzt eine Session-Modus-Einstellung (`Konsole`/`ACP`); der bewährte Konsolenmodus bleibt Standard und Fallback, andere KI-Plugins bleiben unverändert.
- Der ACP-Modus zeigt die Sitzung als strukturierten Chatverlauf mit Antworten, Gedanken, Werkzeugaufrufen inklusive Status und Plänen sowie automatischem Scrollen und einer Prompt-Eingabezeile.
- Berechtigungsanfragen erscheinen als beantwortbare Inline-Karten; überlappende Anfragen werden in eine Warteschlange gestellt, damit keine verloren geht.
- SCM-Ereignisse werden Devin im ACP-Modus als strukturierte Protokoll-Prompts statt per Terminal-Eingabesimulation zugestellt.
- Im ACP-Modus kann der flüchtige Sitzungsmitschnitt als `.acptranscript`-JSONL-Datei statt `.raw`/`.clireplay` exportiert werden; er bleibt nur bis zum Ende der Anwendung verfügbar.
- ACP-Startprobleme werden laienverständlich gemeldet, und die Rückkehr zum Konsolenmodus bleibt möglich.
