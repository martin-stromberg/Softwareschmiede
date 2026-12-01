# Release Notes

## Important Notes Before Update

- There are no special notices.

## What's New

- New local feedback channel for invalid CLI response files in the SCM exchange: a stable but unreadable `accepted.json`, `actions/{id}.json` or `complete.json` no longer sends the event straight to "Verarbeitung ungeklärt" — the application now publishes an `error.json` report into the attempt directory naming the affected file, the error kind (`parse` vs. `schema`) and the parser details (message, line and byte position) together with a correction request; the event then waits for a corrected drop in the same attempt without consuming a delivery attempt and only escalates to "Verarbeitung ungeklärt" after `ScmEvents:MaxResponseCorrectionRounds` (default 3) distinct faulty drops — the delivered CLI prompt documents the new `errorPath`/`errorSchema` channel so the CLI can watch for and fix the file itself.

## Wichtige Hinweise vor dem Update

- Es gibt keine besonderen Hinweise.

## Neuerungen

- Neuer lokaler Rückkanal für ungültige CLI-Antwortdateien im SCM-Austausch: Eine stabil abgelegte, aber unlesbare `accepted.json`, `actions/{id}.json` oder `complete.json` führt nicht mehr sofort zu „Verarbeitung ungeklärt" — die Anwendung veröffentlicht stattdessen eine `error.json`-Fehler-Rückmeldung im Versuchsverzeichnis, die die betroffene Datei, die Fehlerart (`parse` vs. `schema`) und die Parser-Details (Meldung, Zeilen- und Byteposition) samt Korrekturaufforderung benennt; das Ereignis wartet anschließend auf eine korrigierte Ablage im selben Versuch, ohne einen Zustellversuch zu verbrauchen, und geht erst nach `ScmEvents:MaxResponseCorrectionRounds` (Default 3) unterschiedlichen fehlerhaften Ablagen in „Verarbeitung ungeklärt" — der zugestellte CLI-Prompt dokumentiert den neuen `errorPath`/`errorSchema`-Kanal, damit die CLI die Fehlerdatei beim Polling mitbeobachten und die benannte Datei selbst korrigiert erneut ablegen kann.
