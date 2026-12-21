# Entscheidungen — Schritt 2 (Server-Ereignisbereitstellung)

Gefordert durch AK3. Das Dokument hält die während der Umsetzung und der
Review-Konsolidierung getroffenen Entscheidungen fest, die nicht unmittelbar aus dem
Code ablesbar sind. Ergänzend zur Bedrohungsbetrachtung
(`schritt-2-bedrohungsbetrachtung-update-trigger.md`).

## E1 — Berechtigung des Update-Triggers: dediziertes Admin-Maschinentoken

**Entscheidung:** Der MCP-Update-Trigger (`/mcp`) ist ausschließlich über ein
dediziertes Admin-Maschinentoken in der Server-Konfiguration (`McpAdmin:Token`)
erreichbar — nicht über Consumer-Relay-Tokens und nicht über die interaktive
Cookie-Anmeldung.

**Begründung:** vollständig in der Bedrohungsbetrachtung (M-A). Kernpunkte:
Consumer-Relay-Tokens sind flächendeckend auf Anwender-Maschinen verteilt und dürfen
keine implizite Berechtigung zum Code-Austausch des Servers tragen; die interaktive
Admin-Auth ist maschinell nicht nutzbar; die Referenzanforderung ist die maschinelle
Admin-API (`/api/admin/github-apps`). Alternativ erwogene Ansätze — eigenes
Token-Flag/Scope am Relay-Token, Beschränkung auf eine bestimmte Consumer-Art —
wurden verworfen, weil sie die Berechtigung weiterhin an den Verteilungskreis der
Consumer-Tokens koppeln und zusätzliche Verwaltungssemantik in den Token-Lebenszyklus
ziehen würden, ohne den Kompromittierungsradius zu verkleinern.

**Konsequenz:** Ohne Konfiguration ist der Trigger fail-closed deaktiviert; der
Betreiber entscheidet ausdrücklich, ob und wann er den maschinellen Trigger
freischaltet. Das ist bewusst eine Betreiberentscheidung pro Installation, keine
ausgelieferte Voreinstellung.

## E2 — Auto-Update-Kanal des produktiven Servers: Pre-Release (AK6-Vorgabe)

**Entscheidung (Produktivvorgabe):** Der produktive Server soll für dieses Projekt
den **Pre-Release-Kanal** (`ReleaseCandidate`) nutzen — einzustellen unter
`/admin/settings` im Abschnitt Updates beim externen Deployment (AK10).

**Begründung:** Das Projekt liefert seine Zwischenergebnisse als Pre-Releases aus;
der Produktivserver ist zugleich die Pilotinstallation der Ereignisverarbeitung und
soll die projekteigenen Vorabversionen ohne manuellen Kanalwechsel erhalten. Der
Kanal ist eine Admin-Einstellung und jederzeit auf `Stable` zurückstellbar — die
Vorgabe gilt für die Projektlaufzeit, nicht als Dauerfestlegung. Der MCP-Trigger
selbst ist kanalagnostisch: Er installiert, was der konfigurierte Kanal als neueste
Version anbietet; die Kanalwahl bleibt vollständig in der Verwaltungshoheit der
Administration.

## E3 — Fallback-Semantik von `ListEnabledConsumerKindsAsync` (Null-Token-Fall)

**Festgehaltene Semantik (Implementierungswirklichkeit, gegen
`ScmWorkOrderStore.cs:205-216` verifiziert):** `ListEnabledConsumerKindsAsync`
liefert die distincten Consumer-Arten, für die mindestens ein aktives (nicht
widerrufenes) Relay-Token existiert. Nur wenn **überhaupt kein aktives Token**
existiert (`kinds.Count == 0`), gilt als Kompatibilitätsfallback ausschließlich
`Classic` als aktiviert. Existiert mindestens ein aktives Token — gleich welcher
Art —, gibt es **keinen** Classic-Zuschlag: Ein Betreiber, der ausschließlich ein
Smart-Token führt, hat damit eine reine Smart-Aktivierung; Classic ist in dieser
Konstellation nicht zusätzlich aktiviert.

**Begründung:** Der Fallback deckt genau den Bestandspfad-Notfall ab, für den er
gedacht ist: den vollständigen Token-Verlust (versehentlicher Widerruf aller Tokens,
Rotation mit Zwischenzeit ohne jedes Token). In diesem Null-Token-Zustand würde der
Server ohne Fallback gar keine Ereignisse mehr einstellen — der Bestandspfad der
ausgelieferten App-Generation verlöre lautlos alles. Ein rein Smart-tokenisierter
Betrieb ist dagegen eine ausdrückliche, bewusste Betreiberkonfiguration (die
Consumer-Art-Wahl ist seit AK4 erzwungen und sichtbar); dort ist die fehlende
Classic-Nachrüstung kein Unfall, sondern die konsequente Generationslogik —
tokenlose Zeiträume einer Art werden bewusst nicht nachgerüstet, und eine Art ohne
aktives Token gilt als nicht freigeschaltet. Die produktive Classic-Nutzung ist über
die vorhandenen Classic-Tokens der realen Installationen abgesichert, nicht über
einen pauschalen Zuschlag. Die Smart-Art kennt den Null-Token-Fallback ebenfalls
nicht — der Fallback gilt ausschließlich `Classic` und ausschließlich im
Null-Token-Zustand.

**Korrekturhinweis (Abnahme Schritt 2, Befund B2):** Diese Entscheidung war
zunächst ungenau als „`Classic` gilt **immer** als aktiviert — auch dann, wenn
(noch) kein Classic-Token existiert" festgehalten worden. Das beschrieb eine
weitreichendere Semantik als die implementierte; die Fassung oben beschreibt die
tatsächliche und beabsichtigte Semantik.

## E4 — Audit-Trail und Ratenbegrenzung als Code-Eigenschaften statt Betreiberpflicht

**Entscheidung:** Audit-Logging (Token-Fingerabdruck, Parameter, Ergebnis) und das
persistente Installations-Rate-Limit sind fest verdrahtete Eigenschaften des
Triggers — nicht konfigurierbar, nicht abschaltbar.

**Begründung:** Beide Maßnahmen sind die Substanz der AK7-Absicherung. Eine
Konfigurierbarkeit würde sie zur freiwilligen Option degradieren; die forensische
Zuordnbarkeit und die Neustart-Schleifen-Begrenzung müssen in jeder Installation
garantiert gelten. Der konstante Grenzwert (3 Installationen/Stunde) liegt über
jedem legitimen Bedarf; sollte ein realer Betriebsfall mehr erfordern, ist das ein
Hinweis auf eine Fehlautomatisierung, die manuell zu prüfen ist — genau der
beabsichtigte Effekt.

## E5 — Fehlersicht-Handlungspfad: Requeue/Dismiss statt nur Beobachtung

**Entscheidung:** Endgültig fehlgeschlagene Arbeitsaufträge sind in
`/admin/events/errors` nicht nur sichtbar, sondern über zwei ausdrückliche
Administrator-Handlungen behandelbar: **Erneut freigeben** (atomarer Reset auf
Pending: Versuchszähler 0, sofort fällig, Lease-/Endstatus bereinigt, Fehlerdiagnose
bleibt erhalten) und **Quittieren** (endgültige Entfernung über eine
Bestätigungsseite mit Pflicht-Checkbox).

**Begründung:** Ohne Handlungspfad wäre die Fehlersicht eine Sackgasse — der Auftrag
wird niemals automatisch erneut verarbeitet (explizite Schutzsemantik), also müsste
die Administration sonst direkt an die Datenbank. Beide Operationen sind hart an den
Endstatus `Failed` gebunden (kein Zurücksetzen laufender Aufträge) und werden als
Audit-Logzeilen mit Auftragsidentität protokolliert. Der Einleitungstext der Seite
benennt die Semantik ehrlich: „niemals automatisch erneut verarbeitet" — die frühere
Formulierung, die Aufträge blieben „bis die Ursache behoben ist" sichtbar, suggerierte
eine automatische Wiederaufnahme, die es nicht gibt.

## E6 — Ablehnungszähler der Webhooks: nur GitHub-formatige Zustellungen

**Entscheidung:** Der 401-Ablehnungszähler je GitHub-App-Anbindung zählt
ausschließlich Zustellungen, deren `X-GitHub-Delivery`-Kennung dem GitHub-Format
(GUID) entspricht. Die Zählerfortschreibung erfolgt atomar per SQL-Increment.

**Begründung:** Der Zähler ist ein Dauerfehler-Alarm für **endgültig verlorene
GitHub-Ereignisse** (GitHub wiederholt 401-beantwortete Zustellungen nicht). Ein
öffentlich erreichbarer Endpunkt erhält zwangsläufig präparierten Scanner-Traffic —
würde jede 401-Antwort zählen, läge der Zähler im Dauer-Alarm und der echte
Dauerfehler ginge im Hintergrundrauschen unter. Die Formatbedingung ist eine bewusste
Näherung: theoretisch kann ein Scanner GUIDs erzeugen; der Zähler ist ein
Alarmierungs-, kein Beweisinstrument. Die atomare SQL-Fortschreibung beseitigt die
Read-Modify-Write-Verluste paralleler Ablehnungen, die den Zähler im Störfall genau
dann unterschätzt hätten, wenn er am dringendsten gebraucht wird.
