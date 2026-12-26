# Schritt 15 — Bewertung der Schritt-9/#603-Beobachtung und Designabgleich

## Ausgangspunkt aus Schritt 9 / Issue #603

In der parallel gelaufenen Schritt-9-Erprobung trat zweimal ein für den Anwender unsichtbarer Turn-Stall auf: Der Orchestrierungsagent schien beschäftigt oder schweigend, einzelne vorgehaltene Arbeiten wurden nicht erkennbar weiterverarbeitet, und der Anwender musste raten, ob überhaupt eine Zustellung begonnen hatte, ob noch legitime Arbeit lief oder ob der Turn faktisch hängen geblieben war. Schritt 15 sollte diese Beobachtung gegen die neue Warteschlangen-Sichtbarkeit bewerten und relevante Erkenntnisse einarbeiten oder begründet zurückstellen.

## Eingearbeitet in Schritt 15

Die Warteschlange macht den durable Übergangszustand jetzt explizit sichtbar:

- Ein Zwischenprompt ist als **wartend**, **in Zustellung**, **erneut anstehend** oder **fehlerhaft** unterscheidbar.
- Ein Orchestrierungsereignis ist als **wartend**, **in Zustellung** oder **in Verarbeitung** unterscheidbar.
- Bereits aktive Zustellungen stehen sichtbar vor wartender Arbeit; die FIFO-/Sequenzordnung bleibt nachvollziehbar.
- Der strukturierte Host-Fakt `IsTurnInProgress` steuert weiterhin die Arbeitsanzeige des Projektchats. Ein Anwender kann daher besser unterscheiden, ob eine Aufnahme noch gar nicht zugestellt wurde oder ob sie bereits an die Session übergeben wurde und ein Turn läuft.

Damit wird ein Teil der #603-Unsicherheit beseitigt: „Nichts ist angekommen“ und „noch nicht zugestellt“ sind jetzt von „zugestellt/in Verarbeitung“ unterscheidbar.

## Bewusst zurückgestellt: eigene Turn-Stall-Erkennung

Die neue Warteschlange reicht **nicht** aus, um einen Stall als solchen zuverlässig zu erkennen. Sobald ein Prompt oder Ereignisbatch zugestellt ist, sieht ein hängender Turn oberflächlich genauso aus wie ein legitimer, lang laufender Turn: Der durable Zustand bleibt `Delivered`/`Processing` beziehungsweise `Processing`, und `IsTurnInProgress` bleibt wahr. Ohne zusätzliche verlässliche Fortschritts-, Zeit- oder Watchdog-Fakten wäre jede Stall-Aussage eine unbewiesene Vermutung und würde das ehrliche Zustandsmodell verwässern.

Die eigentliche Stall-Erkennung wird daher bewusst zurückgestellt und bleibt Issue #603 beziehungsweise einem späteren eigenen Schritt vorbehalten. Eine belastbare Lösung müsste mindestens einen der folgenden zusätzlichen Fakten auswerten:

- nachweisbare Turn-Dauer seit Zustellbeginn,
- wiederkehrende Agenten-/Protokoll-Fortschrittsereignisse oder deren Ausbleiben,
- Host-/Backend-Liveness-Fakten,
- oder eine fachlich kalibrierte Timeout-/Eskalationslogik.

Diese Diagnose ist nicht Teil der Warteschlangenanzeige von Schritt 15. Die Warteschlange verbessert die Beobachtbarkeit des Zustellzustands, behauptet aber keine Stall-Erkennung.

## AK-8-Designabgleich

Der Abgleich wurde gegen die Aufgaben-Chat-Referenz und das abgenommene Stitch-System aus Schritt 10 vorgenommen.

### Übernommen aus der Aufgaben-Chat-Designreferenz

- Die Warteschlange sitzt im selben `AcpSessionControl` unmittelbar oberhalb der Eingabezeile statt als separat gestalteter Verlaufsblock.
- Einträge sind kompakte, eigenständig lesbare Karten mit Kopfzeile und vollständig umbrechendem Text — analog zur Kartenlogik des Aufgaben-Chats.
- Zustände werden als kleine Badges mit kurzer, verständlicher Bezeichnung dargestellt; aktive Zustellung/Verarbeitung nutzt die Akzentfarbe, fehlerbezogene Hinweise die Warnfarbe.
- Zeit- und Versuchsinformationen sind kleinere sekundäre Metadaten in derselben Kopfzeile statt technischer Rohdaten.
- Der sichtbare Text ist selektierbar/lesbar und wird nicht horizontal abgeschnitten; Ereignisse verwenden die bereits für den Projektchat eingeführte kuratierte Ereigniszeile.

### Übernommen aus dem Stitch-System

- Der Warteschlangenrahmen verwendet dieselbe horizontale 16-px-Ausrichtung wie die übrigen Chat-Elemente, einen 10-px-Innenabstand und einen 8-px-Eckenradius.
- Einzelne Einträge verwenden kompakte 8/6-px-Innenabstände, 7-px-Eckenradius und eine dezente 1-px-Kontur.
- Sämtliche Farben kommen aus bestehenden DynamicResource-/Theme-Tokens: `SurfaceBrush`, `BackgroundBrush`, `BorderBrush`, `PrimaryTextBrush`, `SecondaryTextBrush`, `AccentBrush` und `WarningBrush`. Es wurden keine hartkodierten Farben und keine neuen Theme-Ressourcen eingeführt.
- Die Höhe ist mit `MaxHeight="150"` begrenzt und scrollt vertikal; horizontales Scrollen ist deaktiviert, damit die Chat-Spalte ihre Stitch-Geometrie behält.
- Die Aufgabenansicht bleibt unverändert: `PreInputContent` ist optional und wird dort nicht gesetzt.

Damit folgen die neuen Einträge der Aufgaben-Chat-Referenz in Eintragsform und Zustandsdarstellung, während Rahmen, Abstände, Ecken und Farbtokens dem abgenommenen Stitch-Redesign entsprechen.
