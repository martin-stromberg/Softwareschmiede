# Anforderung

Anforderungstyp: Feature-Wunsch / Verifikation mit begrenztem Feinschliff
Titel: Einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise — Verifikation und Feinschliff
Projekt: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung, Entwicklungsschritt 17
Branch: `projekt-ereignisverarbeitung-schritt-17-aufgabenliste`
Basisbranch: `projekt-ereignisverarbeitung`

## Ausgangslage

Orchestrierte Aufgaben sind technisch bereits reguläre Aufgaben und werden in den vorhandenen Aufgabenlisten nicht nach Herkunft gefiltert. Schritt 17 ist ausdrücklich kein Neubau der Aufgabenliste, sondern der verbindliche Nachweis mit begrenztem Feinschliff (FA-13): Laufende orchestrierte Aufgaben müssen wie klassische Aufgaben gelistet, aufrufbar und bedienbar sein; die Aufgabe selbst bleibt in ihrer Funktionsweise unverändert.

Schritte 13 bis 16 haben Projektchat, Warteschlange und Audit-Einsicht verändert bzw. eingeführt. Die Aufgabenansicht nutzt dasselbe `AcpSessionControl`; deshalb ist besonders zu prüfen, ob diese Umbauten die Aufgabenansicht unbeabsichtigt verändert haben, etwa bei leerem `PreInputContent`, Sprecheranzeigen orchestrierter `send_prompt`-Eingaben oder Statusdarstellung.

## Gewünschtes Verhalten

1. Automatisch erzeugte orchestrierte Aufgaben erscheinen in derselben zentralen aktiven Aufgabenliste/Seitenleiste und in derselben projektinternen Aufgabenliste wie klassische Aufgaben.
2. Sie sind aus beiden Listen aufrufbar.
3. Die geöffnete orchestrierte Aufgabe verhält sich funktional wie eine klassische Aufgabe: eigene Prompts können eingegeben werden; bei Busy bleibt Text erhalten bzw. es gilt das bestehende Direktzustellungsverhalten klassischer Aufgaben; Berechtigungsinteraktionen bleiben unverändert.
4. Orchestriererseitige `send_prompt`-Eingaben erscheinen im selben Aufgaben-Chat und nicht in einer separaten oder versteckten Technikansicht.
5. `sourceKey`-Dedupe und Aufgabenanlage bleiben unverändert; es entstehen keine Duplikate und keine separate Orchestrierungsliste.
6. Falls die Verifikation kleine Verständnis- oder Bedienlücken aufdeckt (fehlende Navigation, unklare Sprecheranzeige, inkonsistente Statusdarstellung), werden nur diese gezielt korrigiert.

## Scope-Klärung

Verarbeitungseinheit: reguläre Aufgabe (`WorkItem`), unabhängig davon, ob sie klassisch oder über den Orchestrierungs-Delegationspfad entstanden ist.

Auslösende Ereignisse: Orchestrierer-MCP `delegate` erzeugt bzw. dedupliziert eine Aufgabe; Orchestrierer-MCP `send_prompt` schreibt in dieselbe Aufgaben-Session; der Anwender öffnet zentrale oder projektinterne Aufgabenlisten und die Aufgabenansicht.

Erwartete Wirkung: Einheitliche Sichtbarkeit und Bedienbarkeit ohne Sonderliste, ohne veränderte Aufgabenfunktionsweise und ohne Technikansicht.

Umgang mit noch nicht vorhandenen Objekten: Es werden keine neuen Aufgabenarten, keine getrennten Listen und kein Umbau der Aufgabenansicht erzeugt. Bestehende Aufgaben-, Projekt- und Sessionstrukturen werden wiederverwendet.

Scope-Ausschlüsse: Keine.

## Akzeptanzkriterien

1. Automatisch erzeugte orchestrierte Aufgabe erscheint in derselben zentralen aktiven Aufgabenliste UND projektinternen Liste wie klassische, aus beiden aufrufbar.
2. Geöffnete orchestrierte Aufgabe verhält sich funktional wie klassische: eigene Prompts eingeben, Busy-/Texterhalt, Berechtigungsinteraktionen unverändert.
3. Orchestrierer-`send_prompt`-Eingaben erscheinen nachweislich im selben Aufgaben-Chat, ohne Unbedienbarkeit oder funktionale Veränderung.
4. `sourceKey`-Dedupe und Aufgabenanlage unverändert; keine Duplikate, keine separate Orchestrierungs-Liste.
5. Ist-Verifikation dokumentiert; aufgedeckte kleine Lücken gezielt behoben oder bewusst begründet — kein Neubau.

## Verbindliche Projektregeln

- `dotnet test` niemals im Hintergrund; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` inline bei jedem Lauf.
- Voller Build vor Tests, nie `--no-build`.
- Niemals `Softwareschmiede.App.exe` beenden; bei Locks auf Teil-Build ausweichen und transparent berichten.
- Reguläre Lane: `--filter "Category!=OsInterface"`; OS-Interface-Lane separat `--filter "Category=OsInterface"`.
- FlaUI-E2E konsolidieren: minimale Methodenzahl bei voller Abdeckung.
- Keine Kommentare hinzufügen oder entfernen, außer gefordert.
- Kein Closing-Keyword, weil kein konkretes GitHub-Issue vorliegt.
- Nicht mergen.
