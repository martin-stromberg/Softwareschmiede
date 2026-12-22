← [Zurück zur Übersicht](index.md)

# Status-Webseite — Technischer Ablauf

## Übersicht

Der `Softwareschmiede.StatusServer` (ASP.NET Core, `net11.0`) schützt die
Status-Seite über ASP.NET Core Identity mit Cookie-Authentifizierung und EF
Core + SQLite (`data/statusserver.db`). Serverseitig gerenderte Minimal-API-
Endpunkte realisieren Erst-Registrierung, Anmeldung, Profil und die
Admin-Verwaltung; ein Cookie-Events-Hook setzt Sitzungsdauer, Deaktivierung und
zeitnahe Stufenänderungen um. Die Relay-Token-Prüfung des SignalR-Hubs läuft
gegen gehashte Datenbank-Tokens.

## Ablauf

### 1. Server-Start und Datenbank-Initialisierung

`Program` liest `Data:DatabasePath` (Default `<ContentRoot>/data/statusserver.db`),
legt das Verzeichnis an und registriert `StatusServerDbContext` (SQLite),
`AddIdentity<ApplicationUser, IdentityRole>` (Passwort ≥ 8, Lockout
3 Versuche / 1 Stunde, `AllowedForNewUsers`), Antiforgery, die Policies
`PageAccess` (beide Rollen) und `AdminOnly` (nur `Administration`), das
Anwendungs-Cookie (`LoginPath=/login`, `AccessDeniedPath=/access-denied`,
`SecurePolicy=SameAsRequest`, `SameSite=Lax`, `SlidingExpiration`,
`EventsType=StatusServerCookieEvents`) und `ForwardedHeadersOptions`
(`ForwardedHeaders.All`, Known-Proxies/-Networks geleert). Zusätzlich registriert
sie den `ProtectedSecretStorage` (Default-Verzeichnis `<db-verzeichnis>/secrets`,
Master-Schlüssel produktiv zwingend aus `SecretStorage:MasterKey` — ohne
Konfiguration scheitert der Start außerhalb der Development-Umgebung sofort;
nur dort wird sonst eine `master.key` erzeugt/gelesen),
`GitHubAppConnectionService`, `GitHubWebhookIngestionService` und den typed
HttpClient `GitHubAppAuthService`.

Vor `app.Run` ruft ein Scope `StatusServerDatabaseInitializer.InitializeAsync`
auf: `db.Database.MigrateAsync()` plus idempotentes Seeding der Rollen
`Administration` und `Ueberwacher` über den `RoleManager`.

Pipeline: optional `UsePathBase` → request-lokale `PageShell`-PathBase-Kontext-
Middleware → `UseForwardedHeaders` → `UseAuthentication` → `UseAuthorization` →
`UseAntiforgery` → Endpunkte. Die frühere `PageAccessMiddleware` entfällt. Der
PathBase-Kontext wird per `AsyncLocal` aus der konfigurierten externen PathBase gespeist, damit
server-gerenderte root-absolute Links im Reverse-Proxy-Unterpfad stimmen, ohne
prozessglobalen Zustand zwischen parallelen Serverinstanzen zu teilen.

Beteiligte Komponenten:
- `Program` — Composition Root, DI- und Pipeline-Aufbau
- `StatusServerDatabaseInitializer.InitializeAsync` — Migrationen + Rollen-Seeding
- `StatusServerDbContext` — EF-Core-Kontext
- `StatusServerCookieEvents` — Cookie-Events-Typ

### 2. Erst-Registrierung (Setup)

1. `GET /` ohne Session → `StatusServerCookieEvents.RedirectToLogin` prüft
   `UserManager.Users.Any()` → ohne Benutzer Redirect auf `/register`, sonst
   `/login`.
2. `GET /register` (anonym): Guard `Users.Any()` → Redirect `/`, wenn bereits
   Benutzer existieren; sonst `IAntiforgery.GetAndStoreTokens` +
   `AuthPagesComposer.RenderRegister`.
3. `POST /register` (anonym, `RequireAntiforgery`-Filter): erneuter
   `Users.Any()`-Guard, Feldvalidierung (Benutzername nicht leer, Passwort ≥
   `PasswordPolicy.MinLength`, Wiederholung identisch) →
   `UserAdminService.RegisterFirstAdminAsync`.
4. `RegisterFirstAdminAsync` schreibt die `ServerSettings`-Markierung
   `SetupCompleted` und das Konto in **einer Transaktion** — ein zweiter
   paralleler Setup-Versuch scheitert an der PK-Constraint-Verletzung
   (`DbUpdateException`). Erfolg: Rolle `Administration`,
   `SignInManager.SignInAsync`, Redirect `/`.

Beteiligte Komponenten:
- `AuthEndpoints` — `GET`/`POST /register`
- `UserAdminService.RegisterFirstAdminAsync` — atomare Erst-Anlage
- `AuthPagesComposer.RenderRegister` — Formularseite
- `EndpointSecurityExtensions.RequireAntiforgery` — CSRF-Filter

### 3. Anmeldung, Abmeldung und Profil

- `POST /login`: `SignInManager.PasswordSignInAsync(user, pw, isPersistent: true,
  lockoutOnFailure: true)`. `Succeeded` → `IsDeactivated`-Prüfung (deaktiviert →
  `SignOutAsync` + Meldung „Dieses Konto ist deaktiviert."); `IsLockedOut` →
  Sperr-Hinweis mit formatierter Restdauer; sonst generischer Fehler. Beim
  Sign-In setzt `StatusServerCookieEvents.SigningIn` `IsPersistent = true` und
  `ExpiresUtc = now + Sitzungsdauer` aus `ServerSettingsService`.
- `POST /logout` (Policy `PageAccess`, Antiforgery): `SignOutAsync` → Redirect
  `/login`.
- `GET /profile` / `POST /profile/password`: `UserManager.ChangePasswordAsync`;
  bei Erfolg `RefreshSignInAsync` (neuer Security Stamp, Session bleibt) und
  Post/Redirect/Get auf `/profile?msg=…`. `UserAdminService.DescribeErrors`
  übersetzt `IdentityResult`-Codes in deutsche Meldungen.
- `POST /profile/theme` (Policy `PageAccess`, Antiforgery): parst
  `form["theme"]` case-insensitiv gegen `ThemePreference` (`Enum.TryParse` +
  `Enum.IsDefined`), setzt `user.Theme` und persistiert via
  `UserManager.UpdateAsync` → Redirect `/profile?msg=theme-saved`. Ungültige
  oder fehlende Werte rendern `AuthPagesComposer.RenderProfile` direkt mit
  `isError`-Meldung „Unbekannte Anzeigeeinstellung." (kein Redirect, kein
  Write). Die Anzeige-Eigenschaft berührt weder Security-Stamp noch Session —
  `ValidatePrincipal` bleibt unverändert.

### 4. Cookie-Revalidierung je Request

`StatusServerCookieEvents.ValidatePrincipal` läuft bei jeder authentifizierten
Anfrage:

1. `SecurityStampValidator.ValidatePrincipalAsync` (Standard-Intervall) —
   invalidiert Sessions nach Passwortänderung, Löschen oder Stufenwechsel
   (`UpdateSecurityStampAsync`).
2. Benutzer laden → `null` oder `IsDeactivated` → `RejectPrincipal()` +
   `SignOutAsync` — sofortiger Zugriffsverlust.
3. Rollen-Claim-Abgleich: `UserManager.GetRolesAsync` gegen die Rollen-Claims
   des Cookie-Principals — bei Abweichung `ReplacePrincipal(
   CreateUserPrincipalAsync(user))` + `ShouldRenew = true`, sodass eine
   geänderte Stufe ohne Re-Login wirkt.
4. Sliding-Refresh: Erst nach Verstreichen der halben Ticket-Laufzeit
   (`now - IssuedUtc >= ExpiresUtc - now`) werden `IssuedUtc`/`ExpiresUtc` auf
   die aktuell konfigurierte Sitzungsdauer gesetzt und `ShouldRenew = true` —
   sonst würde jede Antwort neu signiert und die Sliding-Expiration wirkungslos.

### 4a. Theme-Auslieferung (`data-theme` + CSS Custom Properties)

`EndpointSecurityExtensions.BuildUserContextAsync` trägt `user?.Theme ??
ThemePreference.Auto` in den `PageUserContext` (kein Mehr-DB-Zugriff — das
`ApplicationUser`-Objekt liegt ohnehin vor). Beide HTML-Dokument-Pfade setzen
die wirksame Einstellung als `data-theme="auto|light|dark"` am `<html>`-Tag
(`PageShell.ThemeName`): `PageShell.BeginPage` über den optionalen Parameter
`theme` (Default `Auto` — anonyme Composer-Aufrufe wie `RenderLogin`,
`RenderRegister`, `RenderFormExpired` bleiben so auf „Automatisch"),
`StatusPageComposer.Render` aus `user.Theme` an seinem eigenen
`<html>`-Tag.

Das Farbschema liegt vollständig im eingebetteten CSS: `PageShell.ThemeCss`
definiert die Light-Palette („Precision Operations", Primärakzent `#2563EB`)
als `:root`-Custom-Properties und den Dark-Deklarationsblock (`DarkThemeVars`)
zweifach — unter `:root[data-theme="dark"]` sowie innerhalb
`@media (prefers-color-scheme: dark) { :root:not([data-theme="light"]) }`,
sodass `auto` dem System folgt (Fallback Light), explizites `light` aber auch
bei dunkler Systemeinstellung gewinnt. `color-scheme` je Schema zieht native
Controls (Scrollbars, Eingabefelder) mit. `PageShell.Css`, `PageShell.NavCss`
und `StatusPageComposer.Css` referenzieren ausschließlich `var(--…)`; der
`ThemeCss`-Block wird von `BeginPage` und `StatusPageComposer.Render`
gemeinsam eingebettet, damit die Palette nur an einer Stelle gepflegt wird.
Es gibt kein JavaScript — das Schema gilt jeweils ab dem ausgelieferten
Dokument, also ab dem nächsten Seitenaufruf bzw. Meta-Refresh.

### 4b. Seitengerüst (Shell-Kopfzeile, Seitenkopf, Fußzeile)

Alle HTML-Antworten teilen ein gemeinsames Gerüst in `PageShell`:

- **`AppendShellHeader(sb, user)`** rendert die fixierte Kopfzeile
  (`header.shell`, `position: sticky`): Produkt-Signet als Inline-SVG in
  Primary-Quadrat + Schriftzug, bei angemeldetem `user` zusätzlich
  `nav.shell-nav` (Status, Profil sowie die Administration-Gruppe
  `.nav-group` — ein CSS-only-Dropdown via `:hover`/`:focus-within`, dessen
  Label-Link direkt auf `/admin/users` führt) und `.shell-user`
  (Benutzername, `.role-chip` für beide Stufen, Logout-POST-Formular mit
  Antiforgery-Hidden-Feld). Anonyme Aufrufe (`user == null`) erhalten nur das
  Signet. `BeginPage` ruft die Methode mit dem optionalen `user`-Parameter
  auf; `StatusPageComposer` ruft sie nach seinem eigenen Kopf direkt.
- **`AppendPageHead(sb, title, context)`** rendert im Inhaltsbereich die
  Überschrift plus optionale Kontext-/Breadcrumb-Zeile (`.crumb`, z. B.
  „Administration / Benutzerverwaltung").
- **`EndPage`** schließt mit `footer.page-foot` (Produkthinweis +
  `href=""`-Reload-Link).

### 4c. GitHub-Webhook-Eingang

`POST /api/github-apps/{connectionId:guid}/webhook` ist bewusst anonym gemappt
(`.AllowAnonymous()`), weil die menschliche Cookie-Anmeldung für maschinelle
GitHub-Zustellungen nicht greift. Der Ablauf ist:

1. Anbindung laden; unbekannte GUID → 404, nicht lesbares Secret → 503.
2. `X-GitHub-Delivery` und `X-GitHub-Event` als Pflichtheader prüfen; Fehler →
   400 ohne Speicherung.
3. Den rohen Body bis höchstens 32 MiB als Bytes lesen; darüber → 413.
4. Das Webhook Secret der adressierten Anbindung aus dem
   `ProtectedSecretStorage` lesen und mit `GitHubWebhookSignatureValidator`
   prüfen: `HMACSHA256(secret, rawBody)` als Hexdigest muss dem Wert hinter
   `sha256=` in `X-Hub-Signature-256` zeitkonstant entsprechen. Fehler → 401
   ohne jede Speicherung.
5. Erst nach erfolgreicher Signaturprüfung ruft der Endpunkt
   `GitHubWebhookIngestionService.StoreAsync`. Der Service normalisiert die
   Delivery-Kennung, prüft auf vorhandene Zeile und transformiert neue
   Zustellungen mit `GitHubWebhookEventTransformer`. Unterstützt sind die 13
   logischen Ereignistypen des erweiterten Vertrags: Issue-/PR-Erstellung,
   Issue-/PR-Kommentare in allen drei PR-Kommentarformen, Issue-/PR-Zuweisung,
   Reviewer-Anforderung, Issue-/PR-Schließen, Issue-Wiedereröffnen,
   Dependabot-Erstellung/-Wiedereröffnung/-Schließklassen und handlungsbedürftige
   Workflow-Run-Abschlüsse. `check_run`/`check_suite` sowie unbekannte Aktionen
   bleiben ohne Auftrag. Der Transformer nutzt ausschließlich den Payload und die
   bereits gespeicherte Installation↔Repository-Zuordnung; er lädt keine
   GitHub-Ressourcen nach.
6. Bei einem unterstützten Ereignis erzeugt der Transformer eine generische
   `ScmEventObservation` und bettet ein `ScmNormalizedEvent` der Vertragsversion 2
   ein. Die drei klassischen Textkombinationen behalten die bisherigen
   Schlüsselregeln des Pull-Wegs: Repository-Node-ID, Referenzart/-nummer,
   ContentKind (`Description` oder `IssueComment`), Node-ID des Textes, exakter
   UTF-8-Body, `Revision = LastEditedAt ?? CreatedAt` und SHA-256-BodyHash.
   Zustandsereignisse verwenden `ScmContentKind.State` sowie fachliche Schlüssel
   mit den verbindlichen Diskriminatoren (bei Workflow-Runs Run-ID und
   `run_attempt`). Daraus leitet der SCM-neutrale `ScmWorkOrderStore` `EventKey`
   und den installationsbezogenen `DeduplicationKey` ab. Das Normalmodell trägt
   Repository inklusive `default_branch`, Installation, Sender, Referenz,
   typspezifische Akteure/Kontextfelder, Delivery-ID und eine auf 256 KiB
   gekappte Rohpayload; ihr SHA-256 bezieht sich auf die ungekürzte Originalpayload.
7. Rohbeleg und Auftrag werden in einer EF-Core-Transaktion gespeichert. Ist
   bereits ein Auftrag mit demselben `DeduplicationKey` vorhanden, bleibt der
   neue Rohbeleg erhalten, aber es entsteht kein zweiter Auftrag. Fehlt die
   Mapping-Zuordnung oder ein Pflichtfeld eines unterstützten Payloads, schlägt
   die Verarbeitung vor der durable Annahme fehl; die Antwort ist 500 und
   GitHub kann nach dem Installationsabgleich erneut zustellen. Nicht
   unterstützte Aktionen werden dagegen durable als Rohbeleg ohne Auftrag
   gespeichert.
8. Erfolgreiche Speicherung → 202 (`accepted`); bereits gespeicherte Kennung →
   202 (`duplicate`). Jeder sonstige Speicherfehler → 500, damit GitHub die
   Zustellung erneut versucht. Der Endpunkt protokolliert nur technische
   Kennungen und Payload-Größe, niemals Secret oder Payload.

### 4d. SCM-neutraler Arbeitsauftrags-Puffer

`ScmWorkOrders` puffern die generische Beobachtung ohne verbundene
Softwareschmiede-Instanz. Der Auftrag ist kein fachliches WorkItem der App,
sondern ein Transportauftrag mit den groben Zuständen `Pending`, `Running`,
`Completed` und `Failed`. `TryReserveAsync` setzt eine Reservierung als einzelnes
atomares SQL-UPDATE mit Status-, Fälligkeits-, Owner- und Lease-Bedingung.
`ListAvailableForEventContractAsync` liest fällige Pending-Aufträge sowie
Running-Aufträge mit abgelaufener Lease als begrenzte, nicht getrackte Indexabfrage
und filtert erweiterte Vertragsereignisse für Altclients ohne
`eventContractVersion=2`; `ReleaseAsync`
gibt eine eigene Reservierung owner-gebunden wieder frei. `MarkCompletedAsync`
und `RecordFailureAsync` sind ebenfalls einzelne atomare owner-gebundene Updates —
dadurch kann eine verspätete oder parallele Endmeldung eine bereits übernommene
oder abgeschlossene Bearbeitung nicht mehr überschreiben. `RecordFailureAsync`
zählt fehlgeschlagene Verarbeitungen, plant 30 s/2 min/10 min/30 min plus
0–3 s Jitter und markiert den Auftrag nach acht Fehlversuchen dauerhaft `Failed`
samt gekürzter Diagnose. `ScmWorkOrderRetentionBackgroundService` entfernt
Aufträge in einem Endstatus 30 Tage nach `CompletedUtc` bzw. `FailedUtc`
physisch. Der zentrale Namespace `Softwareschmiede.StatusServer.Scm` ist
SCM-neutral; GitHub-Wissen liegt nur in `Softwareschmiede.StatusServer.GitHub`.

### 4e. HTTP-Pull-Abholung der SCM-Arbeitsaufträge

`ScmWorkOrderEndpoints` bildet die versionierte Maschinenschnittstelle unter
`/api/scm/work-orders/v1` ab und wird wie die Webhook-Endpunkte ohne Cookie-
Policy und ohne Antiforgery gemappt. Jede Operation extrahiert zuerst ein
Relay-Token aus dem Bearer-Header oder `access_token` und prüft es über den
bestehenden `RelayTokenValidator` gegen den gespeicherten SHA-256-Hash; fehlende,
unbekannte oder widerrufene Tokens enden mit 401, bevor ein Auftrag gelesen oder
verändert wird. Die Validierung liefert neben der Token-Id auch die serverseitig
authoritative Consumer-Art. Eine fehlende Client-Deklaration bedeutet aus
Mischstandsgründen `Classic`; unbekannte oder nicht passende Deklarationen —
insbesondere ein smartes Token ohne explizite `SmartOrchestration`-Deklaration —
werden mit 400 abgelehnt. Aufträge fremder Consumer-Arten werden bewusst wie
nicht vorhanden behandelt.

1. `GET /pending` begrenzt `maxCount` auf 1–50 (Default 10), ruft
   `ListAvailableAsync` für die Token-Consumer-Art und projiziert jede Zeile in
   das geteilte `ScmWorkOrderDto` samt `consumerKind` und `serverSequence`. Die
   Sequenz wird in das eingebettete normalisierte Ereignis gespiegelt, wenn der
   Producer sie dort noch nicht gesetzt hat. Die gespeicherte `EventJson` wird als generische
   `ScmEventObservation` deserialisiert und typisiert verschachtelt ausgegeben;
   es wird keine provider-spezifische Rohpayload und kein Serverentitätstyp
   übertragen. Ein leerer Poll ist damit nur eine begrenzte Lesefrage.
2. `POST /{orderId}/claims` validiert Instanzkennung und Lease-Dauer, prüft die
   Existenz des Auftrags und ruft `TryReserveAsync`. Dasselbe atomare Update
   deckt Erstreservierung, eigene Lease-Verlängerung und Übernahme nach
   Lease-Ablauf ab. Nur der Gewinner erhält den vollständigen Auftrag; verlierende
   Parallel-Claims erhalten 409 ohne Auftragsdaten. Zähllogik der verteilten
   Endlichkeit: Eine Erstreservierung aus `Pending` und eine gültige eigene
   Verlängerung zählen nicht; die Übernahme einer abgelaufenen Lease zählt dagegen
   als Zustellversuch, weil die vorherige Zustellung ohne Endmeldung verloren ging
   (Crash-/Neustart-Muster). Wäre das Zustellversuchs-Budget bei einer solchen
   Übernahme bereits erschöpft, terminalisiert der Store den Auftrag statt ihn
   erneut zuzustellen — ein Crash-Muster kann die Zustellung so nicht unbegrenzt
   fortsetzen. Zusätzlich ist jeder Besitzer, der den Auftrag als nicht zuständig
   freigegeben hat, bis zu seiner individuell persistierten Sperrfrist
   (`ScmWorkOrderReleaseBackoffs`) von der Reservierung ausgeschlossen (409); alle
   anderen Instanzen bleiben davon unberührt abholberechtigt.
3. `POST /{orderId}/claims/release` ruft `ReleaseAsync` und stellt den Auftrag
   zunächst wieder auf `Pending`. Da die Freigabe die Nichtzuständigkeitsmeldung
   der Instanz ist, erhöht sie den Zustellversuchszähler; nach der
   Maximalversuchszahl endet der Auftrag mit verständlicher Diagnose sichtbar als
   `Failed`, statt unbegrenzt erneut zugestellt zu werden. Die faire Zustellchance
   ist dabei gewahrt: Der Auftrag bleibt für jede andere Instanz sofort fällig
   (`NextAttemptUtc = NULL`); nur der freigebende Besitzer selbst wird über eine
   individuell persistierte, pro Besitzer eskalierende Sperrfrist von der erneuten
   Reservierung ausgeschlossen (`ScmWorkOrderReleaseBackoffs`: je freigebendem
   Besitzer eine Zeile mit eigenem Freigabezähler; die Staffel folgt der
   Failure-Verzögerung 30 s, 2 min, 10 min, 30 min über den eigenen Zähler des
   Besitzers, nicht über den auftragsweiten Versuchszähler). Die Sperrfristen aller
   freigebenden Besitzer bestehen nebeneinander: Eine Freigabe durch eine andere
   Instanz löscht die Frist des vorherigen Freigebers nicht. Damit bedämpft ein
   Round-Robin mehrerer falscher Instanzen jede falsche Instanz zunehmend selbst —
   ohne Zeitverlauf ist der Versuchsverbrauch nach jeweils einer Freigabe je Instanz
   erschöpft —, während die zuständige Instanz, die niemals freigibt und daher nie
   in dieser Menge erscheint, jederzeit ungedämpft zugreifen kann. Die Diagnose wird
   bewusst erst beim terminalen Übergang geschrieben, damit sie keine konkretere
   frühere Verarbeitungsfehler-Ursache überlagert. Die Release-Antwort enthält den
   resultierenden Auftragsstatus (`orderStatus`), damit aktuelle Clients ein
   terminales Ende erkennen können. Der administrative Requeue löscht neben dem
   Versuchszähler auch alle Besitzer-Sperrfristen des Auftrags. Verbleibende
   dokumentierte Vertrauensgrenze: Der Server kennt keine Instanzregistrierung —
   die Besitzerkennung ist client-deklariert; ein Client mit gültigem Relay-Token
   könnte sie theoretisch je Zyklus variieren und die Dämpfung umgehen. Das ist
   keine neue Angriffsfläche (derselbe Token berechtigt ohnehin zur Abholung und
   Endmeldung von Aufträgen), wohl aber eine bewusst akzeptierte Vertrauensgrenze
   des Transportvertrags.
4. `POST /{orderId}/completion` validiert den gemeldeten Ausgang. `Completed`
   ruft `MarkCompletedAsync`; `Failed` erfordert eine Diagnose und ruft
   `RecordFailureAsync`. Die Antwort enthält den serverseitig resultierenden
   groben Status (`Completed`, `Pending` bei geplantem Retry oder `Failed` nach
   der Maximalversuchszahl). Owner- oder Zustandskonflikte liefern 409 und
   verändern nichts.

Die Transportsequenz entsteht nicht aus `CreatedUtc`: `ScmWorkOrderEventStreams`
führt je logischem Stream `(ConsumerKind, ProviderInstallationKey, Host,
RepositoryId)` den durable letzten Zähler. `ScmWorkOrderStore` erhöht ihn per
SQLite-`INSERT ... ON CONFLICT ... RETURNING` in derselben Transaktion wie die
Auftragsanlage. Dadurch ist `ServerSequence` positiv, strikt monoton und je Stream
eindeutig; Lücken sind zulässig. Bestehende klassische Aufträge und Tokens werden
durch die Migration `ScmConsumerSequences` zerstörungsfrei als klassisch numeriert.

Die geteilten Verträge liegen in `src/Softwareschmiede.StatusContracts` und
referenzieren ausschließlich das ebenfalls geteilte generische SCM-Modell aus
`Softwareschmiede.Plugin.Contracts`; eine Serverabhängigkeit ist für den
App-Client nicht erforderlich.

### 4f. Clientseitige Abholung und Verarbeitung in der Softwareschmiede

Die Softwareschmiede registriert den ergänzenden `ScmWorkOrderPullService` als
eigenen Hintergrunddienst im vorhandenen `ScmEventOptions.PollInterval`
(60 Sekunden). Er ist keine Ersatz-Pipeline und besitzt keine persistente
Schattenwarteschlange: Der Dienst ist nur aktiv, wenn sowohl die SCM-
Ereignisüberwachung als auch die Remote-Übersicht eingeschaltet sind und Server-URL,
gespeichertes Relay-Token sowie Instanz-ID vorliegen.

Ein Durchlauf behandelt zuerst die wenigen flüchtig nachgeführten eigenen Claims:
Liegt noch kein terminaler lokaler Ausgang vor, verlängert der Client seine Lease
über denselben Claim-Endpunkt. Endet das zugehörige `ScmIncomingEvent` im Kern als
`Verarbeitet`, meldet der Client `Completed`; endet es abgebrochen, dauerhaft
blockiert oder terminal ungeklärt, meldet er `Failed` mit einer kurzen, tokenfreien
Diagnose. Ein verlorener Lease- oder Owner-Konflikt löscht nur den flüchtigen
Client-Zustand — erzeugt niemals eine zweite Verarbeitung und unterdrückt keine
fremden Meldungen.

Danach ruft der Dienst höchstens zehn fällige Aufträge ab und versucht jeden
einzelnen sofort atomar zu reservieren. Nur der Gewinner liest die vollständige
generische `ScmEventObservation`; der Multi-Instanz-Verliererfall ist ein regulärer
409-Vertragsfall ohne Auftrag und ohne lokale Nebenwirkung. Die Ingestion ordnet
die Beobachtung über Provider-Präfix, normalisierte Repository-Aliase und —
zusätzlich zur owner/name-Form — die stabile Repository-Node-ID genau einem
aktiven lokalen Repository zu. Dabei werden Viewer, Konto, Owner-ID und
Schreibberechtigung aus der lokalen Provider-Auflösung auf dieselbe Repository-
Identität rebasiert; die EventKey-tragenden Felder bleiben unverändert, wodurch
Push- und Pull-Eingang denselben Kernschlüssel besitzen. Bereits im Kern bekannte
EventKeys werden vor einer erneuten Provider-/Referenzauflösung dedupliziert.

Die zulässige Beobachtung durchläuft anschließend ausschließlich die vorhandene
`ScmEventValidationService`/`ScmEventTaskResolver`/`ScmEventStore`-Pipeline. Eine
Beobachtung ohne Trigger ist eine erfolgreiche Filterentscheidung und wird nach
vollständiger Prüfung als `Completed` gemeldet. Ein auslösender Auftrag ohne
zuordenbare oder mit mehrdeutig zuordenbarer lokaler Aufgabe gilt dagegen nicht
als abgeschlossener Transport und wird als `Failed` mit providerneutraler Diagnose
gemeldet; der Server kann ihn nach seiner Retry-Staffel erneut anbieten. Aufträge
für fremde oder lokal nicht registrierte Repositories werden als
Nichtzuständigkeitsmeldung wieder freigegeben — der Server zählt jede Freigabe
als Zustellversuch (siehe Abschnitt 4e) und dämpft die erneute Reservierung durch
dieselbe Instanz, ohne andere Instanzen zu verzögern. Scheitert auch diese Freigabe
wegen eines Kommunikationsfehlers, übernimmt die kurze Server-Lease nach Ablauf;
bei einem Client-Absturz ist derselbe Lease-Ablauf der führende
Wiederherstellungsmechanismus, dessen Übernahme ebenfalls als verlorener
Zustellversuch zählt. Nach der Aufnahme ruft der
Dienst unmittelbar die bestehende fällige Zustellung des `ScmEventOrchestrator` auf.

### 5. Admin-Verwaltung

Alle Admin-Routen tragen `RequireAuthorization(AdminOnly)`; POSTs laufen über
den `RequireAntiforgery`-Filter. Erfolgreiche Mutationen antworten mit
Post/Redirect/Get (`?msg=`-Query), fachliche Fehlschläge rendern die Seite
direkt mit Fehlermeldung.

- `GET`/`POST /admin/users` — `UserAdminService.ListUsersAsync` (inkl.
  `IsLastActiveAdmin`-Flag je Zeile) / `CreateUserAsync` (Anlage + Rollen-
  zuweisung in einer Transaktion).
- `POST /admin/users/{id}/role` — `SetRoleAsync`: Herabstufung unter dem
  prozessweiten `SemaphoreSlim`-Lock auf Letzter-Admin prüfen, dann
  `RemoveFromRolesAsync` + `AddToRoleAsync` + `UpdateSecurityStampAsync` in
  einer Transaktion.
- `POST /admin/users/{id}/deactivate|activate` — `SetDeactivatedAsync`;
  Deaktivieren aktualisiert zusätzlich den Security-Stamp (Sessions sterben
  per `ValidatePrincipal`).
- `GET`/`POST /admin/users/{id}/delete` — GET rendert die Bestätigungsseite
  `RenderUserDeleteConfirm` mit dem `UserAdminListItem` aus
  `ListUsersAsync` (Profilkarte: Rolle, Status, `IsLastActiveAdmin`),
  POST `DeleteUserAsync` (Letzter-Admin-Schutz).
- `POST /admin/users/{id}/unlock` — `ResetLockoutAsync`:
  `SetLockoutEndDateAsync(null)` + `ResetAccessFailedCountAsync`.
- `GET`/`POST /admin/tokens` — `RelayTokenService.CreateAsync` erzeugt 32
  Zufallsbytes (Base64url), speichert nur `SHA-256`-Hash + `Label`. Der
  Klartext geht über den Single-Use-Puffer `RelayTokenPlaintextStore` an
  `GET /admin/tokens?created={guid}` — `Take` liefert ihn genau einmal
  (Einträge verfallen nach 2 Minuten).
- `GET`/`POST /admin/tokens/{id}/revoke` — Bestätigungsseite mit Pflicht-
  Checkbox `confirmRevoke` (POST ohne sie rendert die Seite direkt mit
  Fehlermeldung, Muster wie `confirmDowntime`), dann `RevokeAsync`
  (setzt `RevokedUtc`, Datensatz bleibt).
- `GET`/`POST /admin/settings/session-duration` — `ServerSettingsService`
  (Bereich 5–43200, Default 480).

### 5a. GitHub-App-Anbindungen verwalten und für GitHub authentifizieren

1. `GitHubAppAdminEndpoints` hängt an alle Routen unter
   `/api/admin/github-apps` einen Endpoint-Filter, der den Bearer-Token aus
   `Authorization` liest und mit `RelayTokenValidator.IsValidAsync` gegen den
   SHA-256-Hash in `RelayTokens` prüft. Fehlende/widerrufene Tokens erhalten
   `401`; Query-Tokens werden hier im Gegensatz zum SignalR-Relay nicht
   akzeptiert.
2. `GitHubAppConnectionService.CreateAsync`/`UpdateAsync` validiert Name,
   positive App-ID, PEM-RSA-Private-Key (`RSA.ImportFromPem` inklusive
   privatem Schlüsselanteil) und Webhook Secret. Die Metadaten schreibt der
   Service in `GitHubAppConnections`; Private Key und Webhook Secret schreibt
   `ProtectedSecretStorage.SetSecretsAsync` in einer SQLite-Transaktion als
   AES-256-GCM-Nonce/Ciphertext/Tag in `data/secrets/secrets.db`.
3. Beim Anlegen kompensiert der Service einen Secret-Schreibfehler durch
   Entfernen der Metadaten; bei Aktualisieren/Löschen stellt er den vorherigen
   Secret-Zustand nach einem Metadatenfehler best effort wieder her, weil die
   beiden bewusst getrennten Speicher keine verteilte Transaktion bilden können.
4. `GET …/status` ruft `GetStatusAsync`/`ToSummaryAsync`: Ein Secret gilt nur
   dann als vorhanden, wenn `CanDecryptSecretAsync` es mit dem aktuellen
   Master-Schlüssel integritätsgesichert entschlüsseln kann. Die API gibt nur
   Flags und Metadaten zurück, niemals die Geheimnisinhalte.
5. Für GitHub-Zugriffe lädt `GetAuthenticationMaterialAsync` serverintern
   App-ID und Private Key. `GitHubAppAuthService.CreateAppJwt` erzeugt die
   GitHub-konformen RS256-Claims `iat` (60 s Rückdatierung), `exp` (maximal
   9 min) und `iss` und signiert sie mit dem RSA-Key.
   `CreateInstallationAccessTokenAsync` sendet das JWT als Bearer-Token an
   `POST /app/installations/{installationId}/access_tokens` und liefert Token
   plus `expires_at` als flüchtiges Ergebnis — ohne Persistenz und ohne
   Admin-API-Endpunkt.

### 6. Relay-Verbindungsaufbau

`StatusRelayHub.OnConnectedAsync` liest `access_token` aus dem Query bzw. bei
Nicht-WebSocket-Transporten den `Bearer`-Header und ruft
`RelayTokenValidator.IsValidAsync`: SHA-256-Hash bilden
(`RelayTokenService.HashToken`), DB-Lookup per `TokenHash` (Unique-Index),
`RevokedUtc is null` und `SecretComparer.FixedTimeEquals`. Ungültig →
Warn-Log + `Context.Abort()`; gültig → `RegisterInstance`/`PushSnapshot` wie
gehabt.

### 7. Automatische Updates (msTools.Updater)

Der Self-Update-Pfad läuft über die Bibliothek `msTools.Updater` (Paket
`0.11.0-rc.8`, eingebunden über die lokale NuGet-Quelle
`external/msTools.Updater/` + `NuGet.config`) und eine dünne Adapterschicht
im Ordner `Update/`.

#### Start-Registrierung und persistierte Einstellungen

1. `Program` bindet die `Update`-Sektion auf `StatusServerUpdateOptions`
   und ruft `builder.UseAutoUpdate(cfg => cfg.SetInitialConfiguration(
   updateOptions, databasePath, contentRootPath))` — die Extension führt
   `BindConfiguration("Update")` (Bibliotheksoptionen aus derselben
   Sektion), `WithUpdateUnitName("SoftwareschmiedeStatusServerUpdate")`,
   `WithDownloadPath(WorkingDirectory)`, `WithSourceCheck(24*60,
   BuildSourceCheckTimeRanges(start, end))`,
   `PreserveFile("appsettings*.json")`, `PreserveFile("data/*")` sowie den
   Datenschutz eines `Data:DatabasePath` innerhalb des
   Anwendungsverzeichnisses (samt `-wal`/`-shm`/`-journal` über
   `<pfad>-*`) und je `SourceType` `UseGithubSource` oder
   `UseLocalFolderSource` aus.
2. Zusätzlich registriert `Program` den benannten HttpClient
   `StatusServerUpdate` (BaseAddress `https://api.github.com/`, UserAgent
   `softwareschmiede-status-server/1.0`, Bearer aus `GitHub:Token`, falls
   gesetzt) sowie `StatusServerUpdateSourceFactory` (Singleton),
   `UpdateStatusMapper` (Singleton) und `StatusServerUpdateService`
   (scoped).
3. Nach `StatusServerDatabaseInitializer.InitializeAsync` und vor
   `app.Run()` wendet `ApplyPersistedUpdateSettingsAsync` die in
   `ServerSettings` persistierten Admin-Werte auf den
   `AutoUpdateOptions`-Singleton an
   (`StatusServerAutoUpdateOptionsMapper.ApplySettings`) und baut
   `options.Source` über `StatusServerUpdateSourceFactory.ReplaceSource`
   kanal- und token-bewusst neu — die Bibliotheks-Hintergrunddienste
   lesen ihre Optionen erst beim Start und sehen so die Admin-Werte.
   Fehler werden geloggt und geschluckt.

#### Automatisierung (Bibliotheks-Hintergrunddienste)

- `AutoUpdateCheckerService` prüft einmal täglich im konfigurierten
  Zeitfenster (`SourceCheck.Interval` = 24×60 min, Ranges aus
  `Update:SourceCheckStartTime`/`EndTime`, Default 20:00–06:00;
  Über-Mitternacht-Fenster werden in zwei tageseigene Ranges gespalten).
  Gefundene Pakete lädt er nur bei `EnableAutomaticDownload` (inkl.
  SHA-256-Verifikation gegen `statusserver-update.json`) — nie installieren.
- `AutoUpdateSchedulerService` installiert täglich zu
  `ScheduledInstallTime` ein bereitliegendes Paket, sofern
  `EnableAutomaticInstallation`.
- Mapping (`ApplySettings`): `Off` → `Enabled=false`; `CheckOnly` →
  `Enabled=true`, kein Auto-Download/-Install; `CheckAndInstall` → alle
  Flags + `ScheduledInstallTime` aus der persistierten Uhrzeit.
- Der Kanal steuert `AllowPrereleaseUpdates` und `includePrereleases`
  der `AutoUpdateGithubSource` synchron — bei Kanalwechsel wird die
  Quelle neu gebaut.

#### Admin-Endpunkte (Policy `AdminOnly`, Antiforgery)

- `POST /admin/settings/update` — validiert `channel`
  (`stable`/`prerelease`), `mode` (`off`/`check`/`install`) und
  `installTime` (`HH:mm`, Pflicht bei `mode=install`) über
  `StatusServerUpdateSettingsCodec`; persistiert via
  `ServerSettingsService.SetUpdateSettingsAsync` und wendet sie via
  `StatusServerUpdateService.ApplySettingsAsync` sofort an → Redirect
  `?msg=update-settings-saved`.
- `POST /admin/settings/update/check` —
  `StatusServerUpdateService.CheckAndDownloadAsync`:
  `CheckForUpdateAsync`, bei Erfolg `DownloadAsync` → Redirect
  `?msg=update-check-done` bzw. `?err=update-check-failed`.
- `POST /admin/settings/update/install` — erfordert die Checkbox
  `confirmDowntime` (sonst Fehlerseite); `StartInstallAsync` lädt bei
  `UpdateAvailable` ohne Download nach und ruft
  `InstallAsync(confirmDowntime: true, force: false)`. Ergebnis
  `InstallationStarted` → statische Seite
  `AdminPagesComposer.RenderUpdateInstallStarted` („Der Server startet
  neu", kein Redirect — das Skript stoppt den Prozess); `Failed` →
  `?err=update-install-failed`; sonst `?msg=update-install-not-started`.
- `POST /admin/settings/update/lock-reset` — `ResetLockAsync` löscht den
  Installations-Lock nur, wenn er existiert und `IsLockStale` gilt →
  `?msg=update-lock-reset` bzw. `?err=update-lock-reset-failed`.
- `GET /admin/settings` lädt `GetUpdateSettingsAsync` +
  `StatusServerUpdateService.GetStatusAsync` (über
  `IAutoUpdateOrchestrator.GetStatusAsync` inkl.
  Neustart-Rekonziliation → `UpdateStatusMapper` →
  `StatusServerUpdateStatus`) und rendert die Sektion „Updates" in
  `AdminPagesComposer.RenderSettings`.

#### Manuelle Aktionen bei deaktivierter Automation

`StatusServerUpdateService.RunWithManualOverrideAsync` setzt
`AutoUpdateOptions.Enabled` für explizit ausgelöste Admin-Klicks
kurzzeitig auf `true` und stellt den Wert danach wieder her — unter dem
prozessweiten `s_manualOverrideLock`, damit parallele manuelle Läufe
sich nicht wechselseitig zurücksetzen und der `finally`-Restore keinen
parallel gespeicherten Einstellungswert überschreibt.

#### Installationsskript und Datenerhalt

`InstallAsync` startet ein detached laufendes Skript außerhalb des
Serverprozesses: Linux/systemd als Transient-Unit
(`SoftwareschmiedeStatusServerUpdate`), Windows über ein abgelöstes
Skript mit `app_offline.htm`-/Dienst-/Exe-Erkennung. Das Skript stoppt
den Server, sichert die `PreserveFile`-Muster, entpackt/kopiert das
Paket (mit Retry bei gesperrten Dateien), restauriert die geschützten
Dateien und startet den Server wieder; Fehlschläge hinterlassen den
Marker `update.failed`, den `GetStatusAsync` beim nächsten Aufruf
rekonziliert. Der Status liegt in `updates/status.json`, das Skript-Log
in `updates/update.log`, der Lock in `updates/update.lock`.

Beteiligte Komponenten:
- `StatusServerUpdateService` — Adapter der Admin-Aktionen über
  `IAutoUpdateOrchestrator`, `AutoUpdateStatusService`,
  `IAutoUpdatePackageStore`, `AutoUpdateOptions`
- `StatusServerAutoUpdateOptionsMapper` — Mapping Admin-Einstellungen →
  `AutoUpdateOptions`, Zeitfenster-Ranges
- `StatusServerUpdateSourceFactory` — token-/kanalbewusste
  `IAutoUpdateSource` (GitHub oder LocalFolder)
- `UpdateStatusMapper` / `StatusServerUpdateStatus` — UI-DTO-Abbildung
- `StatusServerUpdateSettingsCodec` — zentrale String↔Enum-Konvertierung
- `AutoUpdateApplicationExtensions` — `SetInitialConfiguration` +
  `ApplyPersistedUpdateSettingsAsync`
- `ServerSettingsService` — Schlüssel `UpdateChannel`,
  `UpdateAutomationMode`, `UpdateInstallTime` (Defaults `stable`,
  `off`, `03:00`)

### 8. Automatische GitHub-Repository-Erkennung (`GitHub:AutoDiscover`)

Bei deaktivierter Erkennung (Default `false`) verarbeitet
`GitHubStatusService.GetRepositoryStatusOverviewAsync` ausschließlich die
explizite `GitHub:Repositories`-Liste in konfigurierter Reihenfolge
(`ParseExplicitRepositories`, ungültige Einträge mit Warn-Log übersprungen),
und `Discovery` bleibt `null` — Aufrufe, HTML und `status.json` sind dann
exakt wie vor Einführung der Erkennung.

Bei aktivierter Erkennung läuft vor der Repository-Aggregation
`DiscoverRepositoriesAsync`:

1. **Moduswahl:** Ist ein normalisiertes `GitHub:Token` vorhanden, gilt der
   Modus `user-token` (`GET /user/repos`); sonst der tokenlose Fallback
   `public-owner` (`GET /users/{owner}/repos`). Ein gesetztes Token hat
   immer Vorrang — der Fallback kaschiert keine Token-Fehler.
2. **Konfigurationsvalidierung** (`ValidateDiscoveryConfiguration`):
   `AutoDiscoverAffiliation` (kommagetrennt `owner`/`collaborator`/
   `organization_member`), `AutoDiscoverVisibility` (`public`/`all`/
   `private`), `AutoDiscoverSort` (`created`/`updated`/`pushed`/`full_name`),
   `AutoDiscoverSortDirection` (leer oder `asc`/`desc`) und
   `AutoDiscoverMaxRepositories` (`>= 0`) werden geprüft. Tokens mit den
   Präfixen `ghs_`/`ghr_` werden als nicht-benutzerbezogen ohne HTTP-Aufruf
   abgelehnt. Ohne Token ist ein gültiger `AutoDiscoverPublicOwner`
   (GitHub-Login-Form: Buchstaben/Ziffern/Bindestrich, kein führender/finaler
   Bindestrich, maximal 39 Zeichen) erforderlich und die Sichtbarkeit muss
   `public` sein. Jeder Verstoß erzeugt einen sichtbaren
   Konfigurationsfehler im Discovery-Status — ohne GitHub-Aufruf.
3. **Paginierung:** `BuildDiscoveryRelativeUrl` baut Seiten der Form
   `user/repos?affiliation=…&visibility=…&sort=…&direction=…&per_page=100&page=N`
   bzw. `users/{owner}/repos?type=owner&sort=…&direction=…&per_page=100&page=N`
   (im Fallback ohne `affiliation`/`visibility`, weil GitHub sie dort nicht
   unterstützt). Jede Seite läuft einzeln durch denselben TTL-/ETag-Cache
   `GetCachedJsonAsync<GitHubDiscoveredRepositoryResponse[]>` wie die
   bestehenden Endpunkte — inklusive `If-None-Match`/304 und
   Stale-Payload-Nutzung. Die Paginierung endet, sobald eine Seite weniger
   als 100 Einträge liefert.
4. **Fehlersemantik der Seiten:** Liefert eine Seite weder aktuelle noch
   verwertbare veraltete Daten, gilt die gesamte Erkennung als fehlgeschlagen
   — es wird keine unvollständige Erkennungsmenge angezeigt, wohl aber die
   explizit konfigurierten Repositories. Bei Stale-Nutzung werden die Daten
   weiterverwendet und `UsesStaleData=true` plus `Error`/`ErrorUtc` gesetzt;
   `FetchedUtc` meldet konservativ den ältesten Datenstand aller Seiten.
   `DescribeDiscoveryError` ergänzt bei 403/429 modusabhängig Hinweise auf
   das benutzerbezogene Token bzw. das niedrigere anonyme Rate-Limit.
5. **Filter, Mapping, Sortierung, Kappung:**
   `FilterAndMapDiscoveredRepositories` blendet Archive und Forks aus (je
   über `AutoDiscoverIncludeArchived`/`AutoDiscoverIncludeForks`
   einblendbar), filtert die Sichtbarkeit serverseitig defensiv nach
   (`public` = nur öffentliche, `private` = nur private, `all` = alle),
   zerlegt `full_name` über `GitHubRepositoryOptions.TryParse` (unleserliche
   Zeilen mit Warn-Log übersprungen) und dedupliziert case-insensitiv —
   bereits explizit konfigurierte Repositories fallen aus der
   Erkennungsmenge heraus und zählen nicht gegen die Obergrenze.
   `SortDiscoveredRepositories` ordnet nach dem konfigurierten Feld, der
   aufgelösten Richtung (`asc` bei `full_name`, sonst `desc`, sofern nicht
   konfiguriert) und `full_name` als Tie-Breaker;
   `LimitDiscoveredRepositories` kappt bei positiver Obergrenze und setzt
   `IsTruncated=true`.
6. **Union und Aggregation:** `MergeRepositories` bildet die effektive Menge
   — zuerst die expliziten Einträge in Originalreihenfolge, danach die
   zusätzlich erkannten. Für jedes effektive Repository läuft unverändert
   `GetRepositoryStatusAsync` (Pull Requests, Releases, Issues).
7. **Ausgabe:** `GET /` übergibt `overview.Discovery` an
   `StatusPageComposer.Render`; `RenderGitHubDiscovery` rendert den Abschnitt
   „GitHub Repository-Erkennung" nur bei Fehler (`err-card` mit
   „Erneut prüfen"-Link), Stale-Nutzung, Kappung oder leerem Ergebnis.
   `GET /status.json` serialisiert `gitHubDiscovery` nur, wenn `Discovery`
   nicht `null` ist. Die alte Signatur `GetRepositoryStatusesAsync` bleibt
   bestehen und delegiert intern an `GetRepositoryStatusOverviewAsync`.

Beteiligte Komponenten: `GitHubStatusService` (`DiscoveryMode`,
`GitHubDiscoveryResult`), `GitHubRepositoryStatusOverview`,
`GitHubRepositoryDiscoveryStatus`, `GitHubDiscoveredRepositoryResponse`,
`GitHubOptions`, `GitHubRepositoryOptions`, `StatusPageComposer`, `Program`.

## Diagramm

```mermaid
flowchart TD
    A[HTTP-Anfrage] --> B{Authentifiziert?}
    B -- Nein --> C{Benutzer vorhanden?}
    C -- Nein --> D[/register Ersteinrichtung/]
    C -- Ja --> E[/login Anmeldung/]
    B -- Ja --> F[ValidatePrincipal]
    F --> G{Konto deaktiviert?}
    G -- Ja --> H[Abmelden + Zugriff verweigert]
    G -- Nein --> I{Rollen geändert?}
    I -- Ja --> J[Cookie-Principal erneuern]
    I -- Nein --> K{Policy erfüllt?}
    J --> K
    K -- PageAccess --> L[Status-Seite / Profil]
    K -- AdminOnly --> M[Admin-Verwaltung]
    K -- Nein --> N[/access-denied/]
```

## Fehlerbehandlung

- **Antiforgery-Validierung** (`EndpointSecurityExtensions.RequireAntiforgery`):
  `AntiforgeryValidationException` → Status 400 mit der Seite „Formular
  abgelaufen" statt einer nackten Fehlerantwort.
- **Identity-Fehler:** `UserAdminService.DescribeErrors` übersetzt
  `IdentityResult.Errors` (DuplicateUserName, InvalidUserName,
  PasswordTooShort, PasswordMismatch u. a.) in deutsche Klartext-Meldungen.
- **Fachliche Ablehnungen** (`UserAdminResult.Failed`): letzter Admin,
  unbekannte Stufe, Benutzer nicht gefunden — die Handler rendern die
  jeweilige Liste mit Fehlermeldung.
- **Rollen-Seeding schlägt fehl:** `StatusServerDatabaseInitializer` wirft
  `InvalidOperationException` — der Server startet nicht mit defekten Rollen.
- **Relay-Token ungültig/widerrufen:** Warn-Log und `Context.Abort()` —
  kein Fehler-Rückkanal zum Client.
- **Update-Fehlschläge:** Die Bibliothek signalisiert Fehler über
  `AutoUpdateResult`/`AutoUpdateErrorCode` statt Exceptions — die Endpunkte
  werten `Outcome` aus und leiten auf `?err=update-check-failed` /
  `update-install-failed` / `update-lock-reset-failed` weiter; `LastError`
  bleibt im persistierten Status (`updates/status.json`) sichtbar.
  Fehlschläge des Installationsskripts hinterlassen den Marker
  `update.failed`, den `GetStatusAsync` beim nächsten Aufruf zu State
  `Failed` rekonziliert.
- **Persistierte Update-Einstellungen korrupt:**
  `ApplyPersistedUpdateSettingsAsync` loggt den Fehler und startet mit den
  `appsettings`-Defaults — der Start wird nicht blockiert.

## Reconciliation verpasster GitHub-Aktivität und clientseitiger Startabgleich

Die Reconciliation eines StatusServer-Ausfalls ist zweigleisig. Primär bleibt die
5xx-Antwortsemantik führend: Kann eine signaturvalidierte, unterstützte Delivery
nicht durable in Rohbeleg und Auftrag überführt werden, quittiert der Server sie
nicht; GitHub kann dieselbe Delivery später erneut zustellen. Delivery- und
Auftragsdeduplizierung machen diese Wiederholung idempotent. Das ist zugleich der
Weg, der eine zunächst fehlende Installation↔Repository-Zuordnung nach dem
periodischen Installationsabgleich nachträglich auflöst.

Ergänzend führt derselbe seltene `GitHubAppInstallationSyncBackgroundService` nach
jedem erfolgreichen Installationsabgleich einer Anbindung den
`GitHubWorkOrderReconciliationService` aus. Dieser liest mit einem
Installations-Zugriffstoken die freigegebenen Erstellungs- und Zustandsaktivitäten
der aktuell zugeordneten Repositories: Issues/PRs inklusive Timeline-Ereignissen
(`assigned`, `closed`/`merged`, Issue-`reopened`, PR-`review_requested`), Issue- und
Inline-Review-Kommentare, eingereichte Reviews, Dependabot-Alerts inklusive später
Schließ-/Wiedereröffnungszeitpunkte sowie vollständig paginierte Workflow-Runs mit
spät fehlschlagenden Conclusions. Er erzeugt webhook-äquivalente Payloads und führt
sie durch denselben `GitHubWebhookEventTransformer` wie echte Webhooks. Bei
Timeline-Schließübergängen werden Zeitpunkt und übergangsspezifische
Zustandsdiskriminatoren (`closed_at`, PR-`merged`/`merged_at` beziehungsweise
Issue-`state_reason`) auf den jeweiligen Timeline-Eintrag normiert, damit auch
close/reopen/close-Verläufe getrennt und nicht mit dem aktuellen Endzustand der
API-Ressource vermischt werden. Es entsteht dadurch kein
paralleles fachliches Modell und keine zweite Verarbeitungspipeline.

`GitHubReconciliationCheckpoints` speichern je Anbindung, Installation und
numerischer Repository-ID den Startzeitpunkt des letzten vollständig erfolgreichen
Repository-Scans. Der erste Scan beginnt am serverseitigen Erkennungszeitpunkt der
Repository-Zuordnung; jedes Scanfenster überlappt zusätzlich fünf Minuten. Nur ein
vollständig erfolgreicher Scan setzt den Checkpoint fort — API-, Transformations-,
Rate-Limit- oder Speicherfehler wiederholen denselben Bereich beim nächsten Zyklus. Bereits
vorhandene Aufträge werden über den eindeutigen `DeduplicationKey` sowie den
body-unabhängigen `EventVersionKey` unterdrückt. Letzterer verhindert insbesondere
eine Doppelbearbeitung, wenn GitHub die Erstellungsdelivery bereits zugestellt
hatte, die API später aber denselben Text inzwischen bearbeiteter Form zeigt; für
Erstellungsereignisse ist dieselbe Remote-Objekt-/Revision-Identität fachlich
dasselbe Ereignis.

Clientseitig läuft der erste Pull unmittelbar beim Start und danach im
60-Sekunden-Rhythmus. Start- und Periodikläufe lesen den aktuell sichtbaren
Server-Puffer batchweise vollständig, statt nach zehn Aufträgen eine Minute zu
warten. Erfolgreiche Claims verschwinden sofort durch ihre Server-Lease aus dem
nächsten Pending-Angebot; endet eine Seite ohne Fortschritt (etwa bei nur fremden
Repositories), stoppt die Schleife und der nächste reguläre Poll übernimmt.
Bereits im lokalen Kern bekannte `EventKey`s werden vor erneuter Provider- oder
Referenzauflösung dedupliziert.

## Repository-Statistik: Synchronisation und Berechnung

Die repositorybezogene Issue-Statistik trennt Datenbeschaffung, Berechnung und
Darstellung strikt. Die Abläufe sind so ausgelegt, dass kein Seitenaufruf auf
eine vollständige GitHub-Synchronisation wartet und kein Abbruch Daten verliert.

### 1. Auslösung und Queue

`GET /repositories/{id}/statistics` baut über die
`RepositoryStatisticsViewModelFactory` das Seitenmodell aus den persistierten
Tabellen. Liegt kein erfolgreicher Stand vor oder ist der letzte Datenstand
älter als `RepositoryStatistics:FreshnessMinutes` (Default 60 Minuten), ruft
der Endpunkt zusätzlich `RepositoryStatisticsSyncRequestService.RequestAsync`
mit `force: false`; die manuelle Aktualisierung
(`POST …/statistics/refresh`, Antiforgery, PRG) ruft denselben Dienst mit
`force: true`. Der Anforderungsdienst entscheidet die Scan-Art: `Full` bei
fehlendem Erstscan oder fälliger Reconciliation
(`FullReconciliationIntervalHours`, Default 24 h), sonst `Incremental`.
Ein `WaitingForRetry` vor `NextRetryUtc` wird auch bei manuellem Auslöser
nicht gestartet — die Antwort benennt den frühestmöglichen Zeitpunkt.

Die SQLite-Tabelle `GitHubRepositoryStatisticsSyncStates` ist die einzige
maßgebliche Warteschlange. Ein In-Memory-Wake-up-Channel beschleunigt die
Aufnahme, ist aber nie erforderlich: Der
`RepositoryStatisticsSyncBackgroundService` fragt die Queue zusätzlich
pollend ab (`WorkerPollSeconds`, Default 15) und nimmt abgelaufene Leases
wieder auf. Die atomare befristete Lease (`LeaseOwner`/`LeaseUntilUtc`,
`LeaseMinutes` Default 2) serialisiert die Verarbeitung; verschiedene
Repositories werden bewusst sequenziell abgearbeitet. Parallele GET-/POST-
Aufrufe desselben Repositories erzeugen genau einen Lauf.

### 2. Scanfenster und Scan-Arten

Beim ersten fachlichen Runner-Start wird das Scanfenster einmalig festgeschrieben
und über alle Fortsetzungen unverändert gehalten:

- `ScanThroughUtc` primär aus dem HTTP-`Date`-Header der GitHub-
  Metadatenantwort (minus zehn Sekunden, sekundengenau normalisiert) — damit
  liegen Scanfenster und GitHub-Zeitstempel in derselben Zeitdomäne und eine
  falsche Serveruhr kann das Fenster nicht in die Zukunft schieben; ohne
  verwertbaren Header gilt konservativ Serverzeit minus
  `ClockSkewSafetySeconds` (Default 60).
- **Full-Scan** (Erstscan/Reconciliation): `state=all&sort=created&
  direction=asc` ohne `since` — alte, seither unveränderte Issues werden
  inventarisiert.
- **Incremental**: `state=all&sort=updated&direction=asc&since=Watermark−
  ScanOverlapMinutes` (Überlappung Default 5 Minuten gegen Uhren- und
  Leserennen).

Die Paginierung endet deterministisch am ersten Rohdatensatz oberhalb
`ScanThroughUtc` oder an einer unvollständigen Rohseite (Rohzählung vor dem
PR-Filter). Sortierschlüssel müssen monoton nichtfallend sein — bei
Verletzung bricht der Scan nicht-destruktiv mit `invalid-response` ab.
Pro Lease-Aktivierung gilt ein hartes Budget (`MaxPagesPerActivation` 100
Seiten, `MaxActivationSeconds` 90); bei Erreichen wird der Lauf kontrolliert
wieder `Queued` — ein Budgetstopp ist kein Fehler und verlängert das
Scanfenster nicht. Da die Obergrenze fixiert ist, terminieren Scans auch bei
während des Laufs aktiven Repositories; spätere Änderungen deckt der nächste
inkrementelle Lauf. Ein abgeschlossener Scan, dessen Obergrenze inzwischen
zurückliegt, reiht automatisch einen inkrementellen Catch-up ein
(Mindestabstand `CatchUpMinIntervalMinutes`, Default 15).

### 3. Seitentransaktion, PR-Filter und Fortsetzung nach Abbruch

Jede API-Seite wird in einer eigenen SQLite-Transaktion verarbeitet: strenge
JSON-Validierung, Ausschluss und Zählung der Einträge mit `pull_request`-
Objekt (`SkippedPullRequestCount`), Upsert echter Issues über
`(RepositoryId, Number)`, idempotente Pflege rekonstruierter
`opened`/`closed`-Ereigniszeilen und erst danach das Speichern von
Fortschrittszählern und `ResumeAnchorUtc` (letzter Roh-Sortierschlüssel der
Seite, vor dem PR-Filter). Ein Abbruch verliert höchstens die aktuell
unvollständige Seite. Die Wiederaufnahme verankert sich über den Anker neu
(binäre Neuverankerung bzw. konservativer Fallback) statt blind die alte
Seitenzahl fortzusetzen — bereits gespeicherte Daten bleiben erhalten.

Lokale Issue-Zeilen werden niemals allein wegen Scan-Lücken gelöscht. Der
einzige destruktive Pfad ist die direkte Einzelverifikation am Ende eines
Full-Scans: HTTP 200 erhält den Datensatz, erst ein eindeutiges 404/410
entfernt ihn; 403/429 oder eine vorab fehlgeschlagene
Repository-Metadatenprüfung gelten nicht als Löschbeweis. Das Budget liegt
bei `MaxDeletionVerificationsPerFullScan` (Default 50) je Full-Scan.

### 4. Credential-Auswahl und Fehlerklassifikation

Zu Scanbeginn wählt der `GitHubStatisticsAccessService` einmalig eine
Credential-Identität: zuerst Installationen mit bekannter Repository-Zuordnung
(`FindMappingsByRepositoryIdAsync`, sortiert nach Connection/Installation),
dann das normalisierte `GitHub:Token` (PAT), zuletzt anonym. Ein Kandidat gilt
erst nach lesbaren Metadaten **und** erfolgreicher `per_page=1`-Issues-Probe
als verwendbar; Rate-Limit-/5xx-Antworten auf der Probe erzeugen kein stilles
Durchprobieren aller Credentials. Innerhalb eines Scans wird die Identität
nicht gewechselt — kurz vor Ablauf stehende Installationstokens werden in
derselben Installation erneuert (`GitHubInstallationTokenCache`). Jede
Anfrage setzt den Authorization-Header explizit je Request; der anonyme
Kandidat sendet nachweislich keinen.

Fehler werden kategorisiert: Rate-Limits führen zu persistentem `NextRetryUtc`
(`Retry-After`/`X-RateLimit-Reset` plus Sicherheitsabstand gewinnt),
Netzwerk-/Serverfehler/Timeouts zu exponentiellem Backoff
(`RetryBaseSeconds` 60 bis `RetryMaxSeconds` 3600), Authentifizierungs- und
Nicht-gefunden-Fehler sind terminal (`Failed`, keine automatische
Wiederholung). Läufe ganz ohne Fortschritt enden nach `MaxNoProgressFailures`
(Default 8) als `Failed`; jede committed Seite setzt den Zähler zurück.
`LastError` enthält ausschließlich kategorisierte deutsche Texte — niemals
Tokens, Authorization-Header oder Response-Bodies.

### 5. Berechnung und Persistenz des Ergebnisses

Nach erfolgreichem Scan berechnet der reine, deterministische
`RepositoryStatisticsCalculator` mit injizierbarer Zeitquelle aus den
Stammdaten: offene/geschlossene Zähler, durchschnittliche und mediane
Bearbeitungszeit (`closed_at − created_at`, negative/fehlende Zeitwerte
werden ignoriert), vier überschneidungsfreie Altersklassen offener Issues,
die Monatsaggregation der letzten zwölf Kalendermonate in lokaler Serverzeit
(neue/geschlossene Issues, Backlog am Monatsende; laufender Monat als
unvollständig), tägliche Backlog-Stützstellen nach der Formel
`Backlog(t) = created ≤ t − closed ≤ t` sowie den Trend nach der
30-Tage-/5-%-Regel mit Mindestschwelle 1 (7–29 Tage Historie: frühester
Stützpunkt mit Kennzeichnung; unter 7 Tagen: `InsufficientHistory` statt
Trend). Ergebnis ist der atomar geschriebene
`GitHubRepositoryStatisticsSnapshot` samt Monats- und Backlog-Punkten; die
Watermark wird genau einmal auf `ScanThroughUtc` fortgeschrieben. Der
`RepositoryStatisticsPageComposer` rendert daraus die JS-freie HTML-Seite
mit inline-SVG-Diagrammen, Fortschritts-/Fehlerzuständen, Datenstand und
Zeitzonen-Hinweis. Der Meta-Refresh der Seite wiederholt sich nur
während aktiver Läufe; bei einer Drosselungs-Pause erneuert sich die
Seite einmalig zum frühesten Wiederanlaufzeitpunkt, nach `Succeeded`
oder `Failed` findet kein automatischer Refresh mehr statt.
