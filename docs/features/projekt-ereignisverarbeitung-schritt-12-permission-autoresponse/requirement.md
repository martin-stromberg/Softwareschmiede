# Anforderung

**Anforderungstyp:** Fehlerbericht / Feature-Wunsch (hostseitiger Auto-Response als Fehlerbehebung)

## Kundenanforderung

ACP-Permission-Requests (`session/request_permission`) unbeaufsichtigt laufender Sessions dürfen nicht mehr unbegrenzt pendeln. Die Softwareschmiede soll solche Anfragen hostseitig automatisch beantworten, nachvollziehbar protokollieren und zugleich das manuelle Bedienmodell angezeigter klassischer Sessions nicht verändern.

## Hintergrund / Befund

Issue #598 weist live nach, dass `AcpSession.InteractionRequested` ausschließlich vom UI-ViewModel bedient wird. Ohne UI-Abonnent verharrt eine Session bei einer Berechtigungsanfrage dauerhaft in `WaitingForInput` — ohne Fehler, Timeout oder Eskalation. Besonders kritisch ist `exit_plan_mode`: Die Devin-CLI erzwingt dafür selbst im Bypass-Modus eine interaktive Permission (`ForceAsk`), und lifecycle-konforme Abläufe erreichen diesen Übergang wiederholt.

## Vom Anwender bereits bestätigte Entscheidungen

1. **Geltungsbereich:** nur unbeaufsichtigte Sessions — Sessions ohne aktuelle UI-Interaktionsmöglichkeit, insbesondere orchestrierte Worker und der Orchestrierer selbst. Klassische Sessions mit angemeldeter UI bleiben manuell.
2. **Policy:** automatisch gewähren, einschließlich `exit_plan_mode`. Es ist je Anfrage die beste passende Allow-Option zu wählen. Abgelehnt (`cancelled`) wird nur, wenn der Request keine Allow-Option enthält. Die Behandlung muss wiederholungsfest sein: Jede Anfrage wird einzeln beantwortet.
3. **Audit:** Jede Auto-Entscheidung muss im Session-Verlauf/Audit sichtbar sein — Art der Anfrage, Entscheidung und Zeitpunkt. Keine stille Gewährung.
4. **Beobachtbarkeit:** Pendende Permission-Requests dürfen nicht mehr unsichtbar verhungern. Für manuell bediente Sessions ist die bestehende Sichtbarkeit zu prüfen und im Rahmen dieses Schritts nur soweit nötig zu ergänzen.

## Akzeptanzszenarien

1. Eine unbeaufsichtigt laufende Worker-Session, die einen Permission-Request — insbesondere für `exit_plan_mode` — auslöst, läuft ohne menschliche Interaktion weiter. Die Auto-Antwort ist im Audit/Transkript nachweisbar.
2. Eine klassische Session mit geöffneter/angemeldeter UI zeigt denselben Permission-Request weiterhin dem Menschen; es gibt keinen Verhaltensschnitt und keine Auto-Antwort.
3. Bei mehreren Allow-Optionen wird die beste passende Allow-Option ausgewählt; ohne Allow-Option wird `cancelled` zurückgegeben.
4. Wiederholte Permission-Requests werden einzeln und erneut beantwortet, statt nur einmalig freigegeben zu werden.
5. Automatisierte Tests decken mindestens ab: Auto-Response bei unbeaufsichtigter Session, kein Auto-Response bei UI-angemeldeter Session, korrekte Allow-Auswahl, Ablehnung ohne Allow-Option und Audit-Eintrag.

## Nicht-Ziele

- Keine Änderungen an der Devin-CLI selbst.
- Keine Änderung des Permission-Mode-Grundkonzepts des Orchestrierers (`smart`).
- Kein Deny-Regelwerk oder eine Klassifikation einzelner gefährlicher Tool-Aufrufe in diesem Schritt.
- Kein Merge in den Projektbranch durch diesen Lifecycle-Lauf.
