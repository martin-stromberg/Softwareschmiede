← [Zurück zur Übersicht](index.md)

# Status-Webseite — Business Rules

## Erst-Registrierung schließt sich atomar

**Beschreibung:** Nur der allererste Benutzer darf sich selbst registrieren;
danach ist die Registrierung dauerhaft geschlossen — auch bei parallelen
Setup-Versuchen darf nie ein zweiter Selbst-Registrierungs-Admin entstehen.

**Bedingungen:**
- `GET`/`POST /register` liefern nur dann das Formular bzw. verarbeiten es,
  wenn `UserManager.Users.Any() == false`.
- `UserAdminService.RegisterFirstAdminAsync` schreibt in derselben Transaktion
  den `ServerSettings`-Eintrag `SetupCompleted` (Primärschlüssel) **vor** der
  Kontoanlage.

**Verhalten:**
- Existiert bereits ein Benutzer → Redirect `/` (GET/POST) bzw. Fehler „Es
  existiert bereits ein Benutzerkonto."
- Gewinnt ein paralleler Setup-Lauf die `SetupCompleted`-Markierung, schlägt
  der andere an der `DbUpdateException` (PK-Verletzung) — atomarer
  TOCTOU-Guard ohne Schutzfenster.

**Umsetzung:** `UserAdminService.RegisterFirstAdminAsync` —
PK-Markierung + `UserManager.CreateAsync` + `AddToRoleAsync(Administration)`
in einer Transaktion.

## Zwei Berechtigungsstufen, zeitnahe Stufenänderung

**Beschreibung:** `Administration` verwaltet, `Ueberwacher` liest. Eine vom
Admin geänderte Stufe wirkt zeitnah auf bestehende Sessions — ohne dass der
betroffene Benutzer sich neu anmelden muss.

**Bedingungen:**
- Policies: `PageAccess` (beide Rollen) für `/`, `/status.json`, `/profile`,
  `/logout`; `AdminOnly` für `/admin/*`.
- `UserAdminService.SetRoleAsync` führt den Wechsel atomar aus
  (`RemoveFromRolesAsync` + `AddToRoleAsync` + `UpdateSecurityStampAsync`).

**Verhalten:**
- Bei Abweichung zwischen den Rollen-Claims des Cookies und
  `UserManager.GetRolesAsync` ersetzt `StatusServerCookieEvents.ValidatePrincipal`
  den Principal (`ReplacePrincipal` + `ShouldRenew`) — neue Stufe gilt ab dem
  nächsten Request.
- Zusätzlich fängt der Security-Stamp parallele Sessions ab
  (Standard-Validierungsintervall).

**Umsetzung:** `StatusServerCookieEvents.ValidatePrincipal`,
`UserAdminService.SetRoleAsync`.

## Letzter-Admin-Schutz

**Beschreibung:** Der letzte aktive Benutzer mit Stufe `Administration` darf
nicht deaktiviert, gelöscht oder herabgestuft werden — sonst gäbe es keinen
Verwaltungszugang mehr (es existiert bewusst kein Recovery-Weg).

**Bedingungen:**
- „Letzter aktiver Admin" = genau ein Benutzer mit Rolle `Administration` und
  `IsDeactivated == false`.
- Gilt gleichermaßen für das eigene wie für fremde Konten.

**Verhalten:**
- `UserAdminService` lehnt die Aktion ab („Der letzte aktive Administrator
  kann nicht …"), die UI deaktiviert die betreffenden Schaltflächen mit
  Hinweistitel und markiert das Konto als „letzter Admin".
- Prüfung und Mutation laufen unter einem prozessweiten `SemaphoreSlim` —
  zwei parallele Admin-Requests können den Check-then-act-TOCTOU nicht
  ausnutzen (Single-Instanz-Betrieb).

**Umsetzung:** `UserAdminService.IsLastActiveAdminAsync` +
`s_lastAdminLock`; `AdminPagesComposer` (`IsLastActiveAdmin`-Flag).

## Sperrung nach drei Fehlversuchen

**Beschreibung:** `IdentityOptions.Lockout`: `MaxFailedAccessAttempts = 3`,
`DefaultLockoutTimeSpan = 1 Stunde`, `AllowedForNewUsers = true`.

**Verhalten:**
- `POST /login` ruft `PasswordSignInAsync` mit `lockoutOnFailure: true`.
- Gesperrt → Hinweis mit formatierter Restdauer; deaktiviertes Konto mit
  korrektem Passwort → sofortiges `SignOutAsync` + „Dieses Konto ist
  deaktiviert."
- Admin-Freischaltung (`SetLockoutEndDateAsync(null)` +
  `ResetAccessFailedCountAsync`) wirkt sofort; sonst endet die Sperrung
  automatisch nach einer Stunde.

**Umsetzung:** `AuthEndpoints.PostLogin`,
`UserAdminService.ResetLockoutAsync`, `Program` (IdentityOptions).

## Deaktivierung wirkt sofort

**Beschreibung:** Ein deaktiviertes Konto verliert nicht nur den neuen Login,
sondern auch bereits ausgestellte Sessions.

**Bedingungen:** `ApplicationUser.IsDeactivated`; `SetDeactivatedAsync`
aktualisiert beim Deaktivieren zusätzlich den Security-Stamp.

**Verhalten:** `ValidatePrincipal` prüft das Flag je Request — `RejectPrincipal`
+ `SignOutAsync`; der nächste Request des deaktivierten Benutzers landet auf
der Anmeldung. Das Verhalten ist bewusst nicht an das
`SecurityStampValidator`-Intervall gekoppelt.

**Umsetzung:** `StatusServerCookieEvents.ValidatePrincipal`,
`UserAdminService.SetDeactivatedAsync`.

## GitHub-Webhooks: Signatur ist die einzige Authentifizierung

**Beschreibung:** Der öffentliche Webhook-Eingang hängt weder an der Cookie-
Anmeldung noch am Relay-Token. Eine Zustellung ist genau dann authentisch, wenn
`X-Hub-Signature-256` dem HMAC-SHA256 des exakten rohen Bodys mit dem Webhook
Secret der adressierten Anbindung entspricht.

**Verhalten:** Ungültige, fehlende oder malformed Signaturen werden mit 401
verworfen und erzeugen keine Speicherung oder sonstige Verarbeitungswirkung.
Die Zuordnung des Secrets erfolgt über die serverseitige Anbindungs-GUID in der
Webhook-URL; dadurch bleiben mehrere Apps mit unterschiedlichen Secrets eindeutig
getrennt.

**Umsetzung:** `GitHubWebhookEndpoints`,
`GitHubWebhookSignatureValidator`, `GitHubAppConnectionService.GetWebhookSecretAsync`.

## GitHub-Webhooks: Erst dauerhaft speichern, dann 2xx

**Beschreibung:** Eine validierte Zustellung wird erst mit 202 quittiert, nachdem
ihr Eingangsbeleg dauerhaft gespeichert ist. Kann keine durable Speicherung
erfolgen, antwortet der Server mit 5xx, damit GitHub die Zustellung erneut
versucht.

**Bedingungen:** `X-GitHub-Delivery` und `X-GitHub-Event` sind Pflichtheader.
Dieselbe Delivery-Kennung wird über einen eindeutigen Datenbankindex dedupliziert;
die Wiederholung erhält zwar ebenfalls 202 (`duplicate`), aber keine zweite Zeile
und keine zweite Verarbeitungswirkung.

**Umsetzung:** `GitHubWebhookIngestionService`, Unique-Index
`IX_GitHubWebhookDeliveries_DeliveryId`.

## SCM-Arbeitsaufträge: Installation ist Teil der Identität

**Beschreibung:** Unterstützte GitHub-Webhooks werden in das generische
SCM-Ereignismodell transformiert und als SCM-neutraler Transport-Arbeitsauftrag
gepuffert. Die fachliche Auftragsidentität enthält neben dem inhalts- und
versionsbewussten `EventKey` immer die opaque Provider-Installation
(`ProviderInstallationKey`). Überlappende Repositories mehrerer Apps oder
Installationen werden deshalb niemals zu einem Auftrag zusammengefasst.

**Bedingungen:** Die 13 logischen Ereignistypen des erweiterten Vertrags erzeugen
Aufträge: Issue-/PR-Erstellung, Issue-/PR-Kommentare in allen drei PR-Formen,
Zuweisungen, Reviewer-Anforderungen, Schließ-/Wiedereröffnungsereignisse,
Dependabot-Alerts und handlungsbedürftige Workflow-Runs. `check_run`/`check_suite`
sowie unbekannte oder leere Review-Aktionen erzeugen keine normalisierten Aufträge.
Der serverseitige Weg lädt keine GitHub-Ressourcen nach; ohne bekannte
Installation↔Repository-Zuordnung schlägt die Annahme vor der durable Speicherung
fehl. Rohbeleg und Auftrag entstehen atomar. Fachlich identische Ereignisversionen
erzeugen über den eindeutigen `DeduplicationKey` keinen zweiten Auftrag; bei
Zustandsereignissen trägt der eingebettete fachliche Schlüssel die verbindlichen
Diskriminatoren.

**Umsetzung:** `GitHubWebhookEventTransformer`, `ScmWorkOrderStore`,
Unique-Index `IX_ScmWorkOrders_DeduplicationKey`.

## SCM-Arbeitsaufträge: grober Transportstatus statt App-Fachzustand

**Beschreibung:** Der StatusServer puffert SCM-Ereignisse ohne verbundene
Softwareschmiede-Instanz und kennt nur die Transportzustände `Pending`,
`Running`, `Completed` und `Failed`. Feinere app-interne Verarbeitungszustände
werden bewusst nicht abgebildet.

**Bedingungen:** Reservierungen sind owner- und lease-gebunden und werden als
atomares SQL-UPDATE ausgeführt. Fehlgeschlagene Verarbeitungen werden nach
30 s/2 min/10 min/30 min plus begrenztem Jitter erneut fällig; nach acht
Fehlversuchen ist der Auftrag dauerhaft `Failed` und behält eine gekürzte
Diagnose. Aufträge in einem Endstatus werden 30 Tage nach ihrem Endzeitpunkt
entfernt.

**Umsetzung:** `ScmWorkOrderStore`, `ScmWorkOrderRetentionBackgroundService`.

## SCM-Arbeitsaufträge: Pull-Lease schützt vor paralleler Bearbeitung

**Beschreibung:** Die Abholung ist ein HTTP-Pull der Softwareschmiede; der
StatusServer initiiert niemals eine Verbindung zur App. Ein gelisteter Auftrag
ist noch nicht reserviert — erst der Claim ist die atomare Übergabe. Zwei
parallele Claims desselben Auftrags haben deshalb unabhängig von der Zahl der
App-Instanzen genau einen Gewinner. Der Verlierer erhält 409 ohne Auftragsdaten.

**Bedingungen:**
- Alle Pull-Operationen verlangen ein gültiges, nicht widerrufenes Relay-Token;
  das Identity-Cookie der Statuswebseite ist für diese Maschinenschnittstelle
  nicht relevant. Das Token trägt serverseitig eine authoritative Consumer-Art
  (`Classic` oder `SmartOrchestration`). Die deklarierte Consumer-Art des Clients
  muss dazu passen; fehlende Deklaration bedeutet klassisch, ein smartes Token
  ohne smarte Deklaration wird abgelehnt. Klassische und smarte Aufträge sind
  disjunkte Transporteinheiten: Fremde Aufträge sind weder sichtbar noch claim-,
  release- oder completion-bar.
- Eine Lease besitzt eine begrenzte Laufzeit. Nach ihrem Ablauf darf eine andere
  Instanz denselben Auftrag übernehmen; der bisherige Besitzer verliert damit
  das Recht auf Freigabe oder Endmeldung.
- Derselbe Claim-Endpunkt erneuert die Lease des aktuellen Besitzers; diese
  eigene gültige Verlängerung zählt nicht als Zustellversuch. Die Übernahme
  einer abgelaufenen Lease zählt dagegen, weil die vorherige Zustellung ohne
  Endmeldung verloren ging. Ein explizites Release ist die
  Nichtzuständigkeitsmeldung der Instanz: Es zählt als Zustellversuch, stellt
  den Auftrag sofort wieder auf `Pending` (andere Instanzen bleiben ohne
  Zusatzverzögerung abholberechtigt) und sperrt zugleich den freigebenden
  Besitzer gestaffelt für erneute eigene Reservierungen, damit eine einzelne
  nicht zuständige Instanz das Versuchsbudget nicht in Sekunden verbrauchen
  kann. Erreicht die Zählung über Releases, Verarbeitungsfehler und verlorene
  Zustellungen hinweg die maximale Versuchszahl, endet der Auftrag terminal
  `Failed` statt unbegrenzt erneut zugestellt zu werden.
- Endmeldungen sind owner- und zustandsgebunden. `Failed` benötigt eine
  Diagnose; der Server entscheidet nach der Retry-Staffel, ob der Auftrag
  erneut fällig wird oder dauerhaft fehlschlägt.
- Die übertragenen Auftragsdaten sind das versionierte geteilte Vertragsmodell
  mit generischer `ScmEventObservation`; GitHub-spezifische Rohpayloads werden
  nicht ausgeliefert. `serverSequence` ist je Consumer/Installation/Repository
  monoton und eindeutig und dient nur als Transportmarke.

**Umsetzung:** `ScmWorkOrderEndpoints`, `ScmWorkOrderStore.TryReserveAsync`,
`ReleaseAsync`, `MarkCompletedAsync`, `RecordFailureAsync`,
`src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs`.

## Clientseitige Auftragsverarbeitung ohne Schattenpipeline

**Beschreibung:** Die Softwareschmiede nutzt die Pull-API als zusätzlichen
Eingang in denselben generischen SCM-Ereigniskern wie die bisherige lokale
Ereignisüberwachung. Die Server-Lease entscheidet über den Verarbeitungsbesitzer;
der Client führt kein zweites persistentes Auftragsmodell.

**Bedingungen:**
- Die Abholung ist nur bei aktivierter SCM-Ereignisüberwachung und vollständig
  konfigurierter Remote-Übersicht aktiv; Server-URL, Relay-Token und Instanz-ID
  werden aus genau dieser vorhandenen Konfiguration verwendet.
- Lokale Zuständigkeit verlangt ein aktives Projekt-Repository desselben Providers
  mit derselben stabilen Repository-Identität. Owner-/Name-Ähnlichkeit allein
  genügt bei abweichender Repository-Node-ID nicht.
- Trigger-Prüfung, Aufgabenzuordnung, Deduplizierung, Direktiven, Zustellung,
  Outbox und Abschlussüberwachung bleiben die bestehenden Kernmechanismen.
- Ein Auftrag ohne lokalen Trigger gilt nach vollständiger Filterprüfung als
  erfolgreich abgeschlossen; ein auslösender Auftrag ohne eindeutig zuordenbare
  lokale Aufgabe wird als `Failed` gemeldet, damit er nicht verloren geht.
- Fremde oder unbekannte Repositories werden released; Absturz oder Verbindungsverlust
  überlässt die Wiederholung dem Lease-Ablauf des Servers.

**Umsetzung:** `ScmWorkOrderPullService`, `ScmWorkOrderPullClient`,
`ScmWorkOrderEventIngestionService`, `ScmEventStore.AcceptPushedObservationAsync`,
`ScmEventOrchestrator.DispatchDueEventsAsync`.

## Relay-Token: Klartext einmal, Hash immer

**Beschreibung:** Ein Relay-Token berechtigt bis zum Widerruf zum
Verbindungsaufbau auf `/relay` sowie zur Nutzung der maschinellen GitHub-App-
Admin- und SCM-Arbeitsauftrags-Pull-APIs; gespeichert wird ausschließlich der
SHA-256-Hash.

**Bedingungen:**
- Erzeugung: 32 Bytes `RandomNumberGenerator`, Base64url; `Label` 1–200
  Zeichen.
- Speicherung: `TokenHash` (Unique-Index); Widerruf setzt `RevokedUtc`
  (Soft-Revoke, Datensatz bleibt sichtbar).

**Verhalten:**
- Der Klartext verlässt den Server genau einmal über den Single-Use-Puffer
  `RelayTokenPlaintextStore` (`?created={guid}`, `Take` einmalig, TTL 2 min).
- `RelayTokenValidator.IsValidAsync`: Hash bilden → DB-Lookup →
  `RevokedUtc is null` → `SecretComparer.FixedTimeEquals`. Kein Token in der
  Datenbank → `/relay` lehnt alle Verbindungen ab.
- Widerrufene Tokens berechtigen nicht mehr; bereits verbundene Sessions
  werden nicht nachträglich getrennt (Prüfung nur beim Connect).

**Umsetzung:** `RelayTokenService.CreateAsync/RevokeAsync/HashToken`,
`RelayTokenValidator.IsValidAsync`,
`AdminEndpoints.GetTokens`/`PostToken` mit `RelayTokenPlaintextStore`.

## Sitzungsdauer aus der Datenbank

**Beschreibung:** Die Sitzungsdauer ist eine admin-konfigurierbare,
anwendungsweite Einstellung — keine `appsettings`-Konfiguration.

**Bedingungen:** `ServerSettings["SessionDurationMinutes"]`; fehlt die Zeile,
gilt der Default 480 Minuten; zulässig 5–43200.

**Verhalten:**
- `SigningIn` setzt `ExpiresUtc = now + Dauer` (persistentes Cookie).
- `ValidatePrincipal` erneuert `IssuedUtc`/`ExpiresUtc` erst nach Verstreichen
  der halben Ticket-Laufzeit (Sliding) — ein bedingungsloses `ShouldRenew`
  würde jede Antwort neu signieren und Sliding-Expiration wirkungslos machen.
- Eine Änderung gilt ab der nächsten Ausstellung/Erneuerung, nicht rückwirkend.

**Umsetzung:** `ServerSettingsService`,
`StatusServerCookieEvents.SigningIn`/`ValidatePrincipal`.

## Theme-Einstellung pro Benutzer — anonyme Seiten folgen dem System

**Beschreibung:** Das Farbschema der Web-UI ist eine benutzergebundene,
persistierte Einstellung (`ApplicationUser.Theme`, `ThemePreference`
`Auto`/`Light`/`Dark`) — es gibt bewusst keinen serverweiten Standard und
keinen Umschalter für anonyme Besucher.

**Bedingungen:**
- Vorgabe ist `Auto` (Ordinal `0`) — für alle Bestandskonten und für Seiten
  ohne `PageUserContext` (Login, Registrierung, „Formular abgelaufen",
  anonymes `RenderAccessDenied`).
- `BuildUserContextAsync` übernimmt `user?.Theme ?? ThemePreference.Auto`
  in den `PageUserContext`; die Composer reichen ihn als `data-theme` am
  `<html>`-Tag aus (`PageShell.ThemeName`).

**Verhalten:**
- `auto`: `PageShell.ThemeCss` löst das Schema clientseitig über
  `@media (prefers-color-scheme: dark)` auf — der Selektor
  `:root:not([data-theme="light"])` stellt sicher, dass eine explizite
  `light`-Wahl auch bei dunkler Systemeinstellung gewinnt. Ist keine
  Systempräferenz auslesbar, gilt die `:root`-Light-Palette (Fallback
  Light).
- `light`/`dark`: erzwingen das Schema systemunabhängig via
  `data-theme="light"` bzw. `:root[data-theme="dark"]`-Override.
- Die Einstellung gilt ab dem nächsten Seitenaufruf — server-gerendert ohne
  JavaScript, kein Live-Umschalten; die Änderung invalidiert keine Session
  (kein Security-Stamp-Eingriff).
- Ungültige Formularwerte werden abgewiesen (`Enum.TryParse` +
  `Enum.IsDefined`), die Profilseite rendert direkt mit Fehlermeldung —
  ohne Persistenz.

**Umsetzung:** `AuthEndpoints.PostProfileTheme`,
`PageShell.ThemeCss`/`DarkThemeVars`, `PageShell.BeginPage`,
`StatusPageComposer.Render`.

## Kein Recovery-Weg

**Beschreibung:** Bewusste Scope-Entscheidung: kein Passwort-Reset, keine
E-Mail, keine Recovery-Codes, kein zusätzlicher Schutz des
Registrierungsfensters.

**Verhalten:** Alle Administratoren ausgesperrt → `data`-Verzeichnis löschen,
Server neu starten, Setup-Lauf von vorn. Passwort vergessen → Konto durch
Admin löschen und neu anlegen.

**Umsetzung:** Anforderungs-Ausschluss; Absicherung gegen den unrettbaren
Zustand ist der Letzter-Admin-Schutz.

## Update-Einstellungen: Persistierte Admin-Werte gewinnen

**Beschreibung:** Kanal, Automatisierungsmodus und Installationsuhrzeit der
Update-Funktion sind anwendungsweite Admin-Einstellungen — wie die
Sitzungsdauer liegen sie in der Datenbank, nicht in `appsettings.json`.

**Bedingungen:**
- `ServerSettings`-Schlüssel `UpdateChannel` (`stable`/`prerelease`),
  `UpdateAutomationMode` (`off`/`check`/`install`), `UpdateInstallTime`
  (`HH:mm`); Defaults `stable`/`off`/`03:00`, fehlende oder korrupte Werte
  fallen darauf zurück.
- Die `appsettings`-`Update:`-Sektion liefert nur technische Parameter
  (Repository, Manifestname, Workspace, Zeitfenster, Neustart-Ziel).

**Verhalten:**
- `ApplyPersistedUpdateSettingsAsync` wendet die persistierten Werte bei
  jedem Start vor `app.Run()` auf `AutoUpdateOptions` an — die
  Bibliotheks-Hintergrunddienste lesen ihre Optionen erst beim Start und
  sehen so die Admin-Werte.
- `POST /admin/settings/update` persistiert und wendet sofort an
  (`StatusServerUpdateService.ApplySettingsAsync`), inklusive Neuaufbau der
  Update-Quelle beim Kanalwechsel — kein Neustart nötig.
- `installTime` ist Pflicht bei Modus `install` (der Scheduler feuert ohne
  `ScheduledInstallTime` nie), bei den anderen Modi optional.

**Umsetzung:** `ServerSettingsService.GetUpdateSettingsAsync`/
`SetUpdateSettingsAsync`, `StatusServerAutoUpdateOptionsMapper.ApplySettings`,
`AutoUpdateApplicationExtensions.ApplyPersistedUpdateSettingsAsync`.

## Manuelle Update-Aktionen laufen auch bei Modus „Aus"

**Beschreibung:** `AutoUpdateOptions.Enabled` ist der Master-Schalter der
Bibliothek — die Hintergrund-Automation darf bei Modus `off` nicht laufen,
ein explizit angeklickter Admin-Button aber schon.

**Bedingungen:** Modus `off` setzt `Enabled=false`; die manuellen Endpunkte
`/admin/settings/update/check` und `…/install` bleiben bedienbar.

**Verhalten:**
- `RunWithManualOverrideAsync` setzt `Enabled` für die Dauer des manuellen
  Laufs kurzzeitig auf `true` und stellt den Wert danach wieder her — die
  Hintergrunddienste bleiben deaktiviert.
- Der Override-Block läuft unter dem prozessweiten `s_manualOverrideLock`:
  zwei parallele manuelle Läufe serialisieren sich, und der
  `finally`-Restore kann keinen parallel gespeicherten Einstellungswert
  überschreiben (derselbe Lock schützt `ApplySettingsAsync`).

**Umsetzung:** `StatusServerUpdateService.RunWithManualOverrideAsync` +
`s_manualOverrideLock`.

## Separates Server-Manifest `statusserver-update.json`

**Beschreibung:** Die Update-Prüfung des Servers liest ein eigenes
Release-Asset-Manifest — das Desktop-`update.json` bleibt unverändert.

**Bedingungen:**
- Die Paketwahl (`IAutoUpdatePlatformResolver.SelectPackage`) erfolgt
  ausschließlich über `platform` + `runtimeIdentifier` — zwei `win-x64`-
  Assets (`release.zip` + `statusserver-win-x64.zip`) in einem Manifest
  wären uneindeutig.
- Die Release-Pipeline schreibt je RID eine `release-metadata.json` in die
  StatusServer-Pakete (Versionsquelle via
  `ReleaseMetadataInstalledVersionProvider`) und lädt
  `statusserver-update.json` (Rezepte-Format: `platform`,
  `runtimeIdentifier`, `assetName`, `assetUrl`, `sha256`, `sizeBytes`) als
  zusätzliches Release-Asset hoch.

**Verhalten:**
- Ohne `release-metadata.json` meldet die Seite die installierte Version
  als „unbekannt" und die Prüfung bleibt wirkungslos — Alt-Pakete sind erst
  nach einem manuell eingespielten aktuellen Release update-fähig.
- Gefundene Pakete werden per SHA-256 gegen das Manifest verifiziert, bevor
  sie zur Installation bereitliegen.

**Umsetzung:** `.github/actions/build-and-package/action.yml` (Schritte
„Write StatusServer release metadata", „Create StatusServer update
manifest"), `UpdateStatusMapper`/`IInstalledVersionProvider`.

## Datenerhalt beim Update-Dateiaustausch

**Beschreibung:** Datenbestand und lokale Konfiguration dürfen kein Update
überstehen müssen — sie werden vom Installationsskript gesichert und
restauriert.

**Bedingungen:**
- `PreserveFile("appsettings*.json")` und `PreserveFile("data/*")` (deckt
  `statusserver.db` samt `-wal`/`-shm` direkt unter `data/`).
- Ein per `Data:DatabasePath` konfigurierter SQLite-Pfad innerhalb des
  Installationsverzeichnisses, aber außerhalb der `data/*`-Abdeckung, wird
  samt `<pfad>-*`-Seitendateien zusätzlich geschützt; ein Pfad außerhalb des
  Installationsverzeichnisses wird vom Austausch ohnehin nicht berührt.

**Verhalten:** Das Skript sichert die geschützten Dateien vor dem Austausch
und restauriert sie danach — Benutzer, Tokens, `ServerSettings` (inkl. der
Update-Einstellungen) und lokale Konfigurationsanpassungen bleiben über
jedes Update erhalten.

**Umsetzung:** `AutoUpdateApplicationExtensions.SetInitialConfiguration` /
`PreserveDatabaseFiles`.

## Installations-Sperre nur bei Verwaistheit zurücksetzbar

**Beschreibung:** `update.lock` verhindert parallele Installationsläufe;
bleibt der Lock nach einem Prozessabbruch liegen, blockiert er alle
weiteren Updates dauerhaft — der Admin darf ihn aber nur zurücksetzen, wenn
er nachweislich verwaist ist.

**Bedingungen:**
- `IsLockStale` bewertet das Lock-Alter gegen
  `Update:HealthTimeoutSeconds` (Default 120 s); ohne Lock oder bei
  unverwaistem Lock schlägt der Reset fehl.
- Die UI zeigt „aktiv" / „verwaist — Reset möglich" / „keine" und blendet
  den Button **Update-Sperre zurücksetzen** nur bei `IsLockStale` ein.

**Verhalten:** `ResetLockAsync` löscht den Lock über `DeleteLockAsync` und
korrigiert den persistierten Status (`IsLocked=false`,
`LockCreatedAt=null`) → `?msg=update-lock-reset`; sonst
`?err=update-lock-reset-failed`.

**Umsetzung:** `StatusServerUpdateService.ResetLockAsync` über
`IAutoUpdatePackageStore` + `AutoUpdateStatusService`.

## Reconciliation: GitHub-Wiederzustellung primär, API-Abgleich ergänzend

**Beschreibung:** Kein valides Erstellungsereignis eines installierten Repositories
soll dauerhaft verloren gehen, nur weil der StatusServer zeitweise ausgefallen war
oder eine Delivery wegen fehlender Zuordnung verworfen werden musste. Primär nutzt
der Server die GitHub-Wiederzustellung; ergänzend gleicht der periodische
Installationsabgleich repository-bezogene Erstellungsaktivität über die GitHub-App-API
mit dem Auftragsbestand ab.

**Bedingungen:** Der API-Abgleich verwendet denselben Transformer und denselben
SCM-neutralen Store. Checkpoints werden je Anbindung/Installation/Repository erst
nach vollständigem Scan fortgeschrieben. Die erste Prüfung beginnt am serverseitigen
Erkennungszeitpunkt der Zuordnung; Scanfenster überlappen fünf Minuten.
Doppelbearbeitung wird durch Delivery-/Auftragsdeduplizierung und den eindeutigen
body-unabhängigen `EventVersionKey` verhindert. Clientseitig nimmt jeder Start- und
Periodikdurchlauf den sichtbaren Server-Puffer batchweise vollständig auf.

## Repository-Erkennung: Union mit Vorrang der expliziten Liste, konservative Defaults

**Beschreibung:** Bei aktivierter automatischer Repository-Erkennung
(`GitHub:AutoDiscover=true`) wird die effektiv angezeigte Repository-Menge
als Union aus der expliziten Konfiguration und der Erkennung gebildet. Die
Regeln verhindern, dass manuelle Einträge verloren gehen, Repositories
doppelt abgefragt werden oder private Repository-Namen unbeabsichtigt
offengelegt werden.

**Bedingungen:**
- Erkennung aktiv heißt: `AutoDiscover=true` und gültige
  Discovery-Konfiguration (Tokenform, Affiliation, Sichtbarkeit, Sortierung,
  Obergrenze, ggf. `AutoDiscoverPublicOwner`).
- GitHub-Repository-Namen sind case-insensitiv.

**Verhalten:**
- Explizit konfigurierte Repositories stehen in konfigurierter Reihenfolge
  immer zuerst; zusätzlich erkannte folgen in deterministischer
  Discovery-Sortierung (`full_name` aufsteigend im Default).
- Überschneidungen werden ordinal-ignore-case dedupliziert; der explizite
  Eintrag gewinnt Position und Abruf. Bereits explizit konfigurierte
  Repositories zählen nicht gegen `AutoDiscoverMaxRepositories`.
- Sichtbarkeit `public` (Default) blendet private Repositories zusätzlich
  serverseitig defensiv aus — selbst wenn die GitHub-Antwort sie enthielte;
  bei `all` oder `private` sind private Namen für alle seitenberechtigten
  Rollen sichtbar.
- Forks und Archive sind im Default ausgeschlossen und nur über die
  jeweiligen Include-Schalter einblendbar.
- Schlägt die Erkennung ohne verwertbaren Cache-Stand fehl, wird keine
  unvollständige Erkennungsmenge angezeigt — die expliziten Repositories
  bleiben aber immer sichtbar.
- Bei `AutoDiscover=false` gelten keine dieser Regeln: Die explizite Liste
  wird unverändert verarbeitet, inklusive etwaiger doppelt konfigurierter
  Einträge.

**Umsetzung:** `GitHubStatusService.MergeRepositories` (Union, explizite
Einträge zuerst), `GitHubStatusService.FilterAndMapDiscoveredRepositories`
(Filter/Deduplizierung) — die Entscheidung für Vorrang der expliziten Liste
stellt sicher, dass Betreiber eine Erkennung ergänzend aktivieren können,
ohne die bestehende Anzeigereihenfolge zu verlieren.

## Statistik-Adressierung über die numerische GitHub-Repository-Id

**Beschreibung:** Die Statistikseite eines Repositories ist ausschließlich
über die numerische GitHub-Repository-Id adressiert
(`GET /repositories/{id}/statistics`, `id` als `long` geroutet). Owner und
Name sind veränderliche Anzeige-Metadaten; bei einer Umbenennung entscheidet
allein die numerische Id — die Route bleibt stabil.

**Verhalten:**
- `owner/repo`-Angaben aus der Konfiguration werden einmalig numerisch
  aufgelöst; positive und negative Auflösungsergebnisse werden je 15 Minuten
  gecacht (positive bewusst nicht länger, weil ein frei gewordener Name
  später einem anderen Repository mit neuer Id gehören kann).
- Unbekannte oder nicht auflösbare Ids erzeugen eine verständliche HTML-404 —
  kein technischer Fehler und kein unzuverlässiger Link. Bereits bekannte
  Repositories bleiben über ihre numerische Route erreichbar, auch wenn das
  Repository auf GitHub inzwischen umbenannt oder entfernt wurde.

**Umsetzung:** `RepositoryStatisticsEndpoints` (`{id:long}`-Constraint),
`GitHubRepositoryIdentityResolver`,
`GitHubRepositoryIdentityResolutionCache`.

## Repository-Katalog: kumulativ-historisch, dedupliziert über die numerische Id

**Beschreibung:** Als bekannt gilt jedes Repository, das über mindestens eine
der sechs Erkennungsquellen eindeutig erkannt wurde: Konfiguration
(`Configured`), automatische Erkennung (`AutoDiscovered`),
GitHub-App-Installation (`AppInstallation`), signaturvalidiertes
Webhook-Ereignis (`Webhook`), SCM-Ereignis (`ScmEvent`) oder App-Snapshot
(`AppSnapshot`). „Einmal bekannt, immer bekannt" — der Katalog entfernt
Einträge nicht automatisch.

**Verhalten:**
- Der Katalog upsertet atomar je numerischer `RepositoryId`: Die erste
  Sichtung erzeugt den Eintrag, weitere Quellen setzen zusätzliche
  Quellen-Flags (bitweise ODER) und aktualisieren den letzten
  Sichtungszeitpunkt. Dieselbe numerische Id erscheint niemals doppelt —
  auch nicht über unterschiedliche Erkennungswege oder alte/neue Namen nach
  einer Umbenennung.
- Kanonische Metadaten (vollständiger Name, URL, Erstellungszeitpunkt) werden
  nur von vertrauenswürdigen API-/installationsbasierten Quellen übernommen.
- Die Quellen-Flags bedeuten „über mindestens eine dieser Quellen jemals
  eindeutig erkannt", nicht „aktuell von dieser Quelle getragen"; die UI
  stellt sie als historische Erkennungsquellen dar.
- Es gibt keine repositoryindividuelle ACL: Alle angemeldeten Benutzer beider
  Stufen sehen alle erkannten Repositories. Nicht eindeutig zuordenbare
  lokale Repository-Namen und nicht-`github.com`-Hosts erzeugen keinen
  Katalogeintrag und damit keinen Statistik-Link.

**Umsetzung:** `RepositoryCatalogService`, `GitHubRepositoryCatalogEntry`
(`Sources`-Flags), `RepositoryCatalogBackgroundService` (einmaliger
Webhook-Backfill plus 15-Minuten-Scan der Installations-/SCM-Bestände).

## Pull-Request-Ausschluss aus allen Statistikgrößen

**Beschreibung:** GitHub listet Pull Requests über die Issues-API mit; sie
dürfen in keiner Statistikgröße als Issue mitgezählt werden.

**Verhalten:** Einträge mit `pull_request`-Objekt in der REST-Antwort werden
vor jeder Verarbeitung ausgeschlossen — sie verändern weder Issue-Stammdaten
noch Kennzahlen, Monatswerte, Altersstruktur oder Trend. Im Fortschritt der
Synchronisation werden sie als „übersprungene Pull Requests" separat
ausgewiesen. Die Rohzählung der Paginierung erfolgt vor diesem Filter, damit
eine volle Seite mit PR-Anteil nicht fälschlich als letzte Seite gilt.

**Umsetzung:** `RepositoryStatisticsSyncRunner` (PR-Filter,
`SkippedPullRequestCount`), abgesichert durch Tests.

## Backlog als dokumentierte Näherung ohne exakte Wiedereröffnungen

**Beschreibung:** Der Backlog wird aus den synchronisierten Stammdaten
angenähert: `Backlog(t) = Anzahl Issues mit created_at ≤ t − Anzahl Issues
mit closed_at ≤ t`.

**Verhalten:**
- Wiedereröffnungen sind in dieser Berechnung nicht exakt abbildbar: Ein
  Issue, das zwischenzeitlich geschlossen und später wiedereröffnet wurde,
  zählt rückblickend so, als wäre es seit seiner Erstellung durchgehend offen
  gewesen (bis zu seiner letzten Schließung). Der historische Backlog kann
  dadurch zu hoch ausfallen. Diese
  Einschränkung ist eine bewusste, auf der Seite erkennbar gemachte
  Näherung.
- Negative Backlog-Werte zeigen unvollständig synchronisierte historische
  Daten an, keine Berechnungsfehler.
- Die Persistenz pflegt zusätzlich ereignisbasierte Zeilen (`opened`/`closed`,
  als rekonstruiert markiert), damit eine spätere exakte ereignisbasierte
  Berechnung ohne Neuentwurf möglich wird — die Berechnung selbst nutzt in
  dieser Version weiterhin den Näherungsansatz.

**Umsetzung:** `RepositoryStatisticsCalculator`,
`GitHubRepositoryIssueEvent` (`IsReconstructed`).

## Trendregel: rollierender 30-Tage-Vergleich mit 5-%-Schwelle und Mindestschwelle

**Beschreibung:** Der Backlog-Trend vergleicht in lokaler Serverzeit:
`delta = Backlog(heute) − Backlog(vor 30 Tagen)`;
`Schwelle = max(1, aufgerundet(5 % des Backlogs vor 30 Tagen))`.

**Verhalten:**
- `delta ≥ Schwelle` → wachsend (rot), `delta ≤ −Schwelle` → schrumpfend
  (grün), dazwischen → stabil (orange). Die Zustände sind zusätzlich textlich
  („▲ Wachsend", „▼ Schrumpfend", „■ Stabil") unterscheidbar — Farbe ist nie
  das einzige Merkmal.
- Liegen weniger als 30, aber mindestens 7 Tage Historie vor, wird der
  früheste vorhandene Stützpunkt verwendet und die verkürzte Historie
  deutlich gekennzeichnet; die Trendwerte sind dann mit Vorsicht zu lesen.
- Bei weniger als 7 Tagen Historie wird kein Trend berechnet, sondern ein
  Hinweis angezeigt („Der Trend wird ab einer Historie von 7 Tagen
  berechnet.").

**Umsetzung:** `RepositoryStatisticsCalculator` mit injizierbarer Zeitquelle
(deterministisch testbar), Darstellung in `RepositoryStatisticsPageComposer`.

## Zeitbasis: lokale Serverzeit, zwölfmonatiges Kalenderfenster

**Beschreibung:** Aggregationen, Monatsgrenzen, Altersklassen und
Beschriftungen der Statistikseite gelten in lokaler Serverzeit; die Zeitzone
bzw. der lokale Zeitwert ist auf der Seite erkennbar.

**Verhalten:**
- Die Aufgabenentwicklung umfasst die letzten zwölf Kalendermonate inklusive
  des aktuellen, der als laufend/unvollständig gekennzeichnet ist.
- Die Altersstruktur nutzt vier überschneidungsfreie Klassen: 0–7 Tage,
  8–30 Tage, 31–90 Tage, älter als 90 Tage.
- Interne Scan-Zeitmarken liegen dagegen in der GitHub-Zeitdomäne (HTTP-`Date`-
  Header der GitHub-Metadatenantwort), damit eine falsche Serveruhr das
  Scanfenster nicht verfälscht — diese technische Zeitbasis betrifft nur die
  Synchronisation, nicht die Anzeige.

**Umsetzung:** `RepositoryStatisticsCalculator` (lokale Monatsgrenzen),
`RepositoryStatisticsSyncRunner` (`ScanThroughUtc` aus GitHub-`Date` bzw.
konservativem lokalem Fallback).

## Frischefenster und bedarfsgesteuerte Aktualisierung

**Beschreibung:** Es gibt keinen Timer, der Repositories unaufgefordert
durchsucht. Ein Seitenaufruf löst die Synchronisation nur aus, wenn kein
erfolgreicher Stand vorliegt oder der letzte Datenstand älter ist als das
Frischefenster (`RepositoryStatistics:FreshnessMinutes`, Default 60 Minuten).

**Verhalten:**
- Bei frischem Datenstand verursacht ein Seitenaufruf keinen einzigen
  GitHub-Abruf.
- Bei fehlendem oder veraltetem Stand wird genau ein fachlich passender Scan
  angestoßen — typischerweise ein inkrementeller; ein vollständiger Scan
  erfolgt als Erstscan und beim fälligen Bestandsabgleich.
- Die manuelle Aktualisierung (POST über **Jetzt aktualisieren**) startet
  denselben fachlich passenden Scan, bleibt serialisiert und respektiert den
  Wiederanlaufzeitpunkt nach Drosselung.

**Umsetzung:** `RepositoryStatisticsSyncRequestService`,
`RepositoryStatisticsEndpoints`.

## Serialisierung: genau ein Scan je Repository

**Beschreibung:** Parallele oder mehrfache Aktualisierungen desselben
Repositories werden verhindert — die SQLite-Sync-Tabelle ist die einzige
maßgebliche Warteschlange, eine atomare befristete Lease serialisiert die
Verarbeitung.

**Verhalten:**
- Beliebig viele parallele Seitenaufrufe und manuelle Aktualisierungen
  erzeugen genau einen Hintergrundlauf; ein manueller Refresh während eines
  Laufs meldet verständlich „bereits aktiv".
- Die Verarbeitung verschiedener Repositories erfolgt sequenziell durch einen
  einzelnen Hintergrund-Worker — bewusst einfach serialisiert, um
  Rate-Limits und die SQLite-Datenbank zu schonen.
- Unterbricht ein Seiten- oder Zeitbudget den Lauf (kein Fehler), wird er
  kontrolliert wieder eingereiht und später fortgesetzt; ein Server-Neustart
  verliert keine Daten, weil jede verarbeitete Seite einzeln dauerhaft
  gespeichert ist und die Fortsetzung sich an der letzten gespeicherten
  Position neu verankert statt blind die alte Seitenzahl zu verwenden.

**Umsetzung:** `RepositoryStatisticsSyncBackgroundService`,
`GitHubRepositoryStatisticsSyncState` (Lease, Fortschrittsmarken),
`RepositoryStatisticsSyncRunner` (Neuverankerung über `ResumeAnchorUtc`).

## Retry und Backoff: persistenter Wiederanlaufzeitpunkt

**Beschreibung:** Vorübergehende Fehler führen zu automatischen Wiederholungen
mit exponentiellem Backoff (`RetryBaseSeconds` 60 bis `RetryMaxSeconds` 3600);
Rate-Limits zu einem von GitHub vorgegebenen Wiederanlaufzeitpunkt.

**Verhalten:**
- Bei Rate-Limit-Antworten gewinnen `Retry-After`/`X-RateLimit-Reset` (plus
  Sicherheitsabstand) gegenüber dem exponentiellen Backoff. Vor dem
  persistierten Wiederanlaufzeitpunkt startet **kein** GitHub-Request —
  auch nicht durch die manuelle Aktualisierung; die Schaltfläche ist dann
  gesperrt und nennt den frühestmöglichen Zeitpunkt.
- Authentifizierungs- und Nicht-gefunden-Fehler sind terminal: Die
  Aktualisierung wird nicht automatisch wiederholt, die Seite verlangt einen
  manuellen neuen Versuch.
- Läufe ohne jeden Fortschritt werden nach `MaxNoProgressFailures` (Default 8)
  als endgültig fehlgeschlagen markiert; jede erfolgreich verarbeitete Seite
  setzt diesen Zähler zurück.
- Bereits synchronisierte Daten gehen bei keinem Fehler verloren — Fehler,
  Wiederanlauf und Fortschritt werden auf der Seite in deutschen,
  tokenfreien Texten dargestellt; Tokens, Authorization-Header und
  Response-Bodies erscheinen niemals in HTML, Logs oder Fehlermeldungen.

**Umsetzung:** `RepositoryStatisticsSyncRunner` (Fehlerklassifikation),
`GitHubRepositoryStatisticsSyncState` (`NextRetryUtc`, `LastError`).

## Löschung nur nach direkter Einzelverifikation

**Beschreibung:** Lokale Issue-Stammdaten werden niemals allein deshalb
gelöscht, weil sie in einer Scan-Seite fehlen — Scan-Lücken durch mutierende
Paginierung sind kein Löschbeweis.

**Verhalten:** Am Ende eines vollständigen Scans werden Löschkandidaten
einzeln direkt bei GitHub geprüft: HTTP 200 erhält den Datensatz, nur ein
eindeutiges 404/410 entfernt ihn; 403/429 oder eine fehlgeschlagene
Repository-Metadatenprüfung zählen nicht als Löschbeweis. Das
Verifikationsbudget je Full-Scan ist begrenzt
(`MaxDeletionVerificationsPerFullScan`, Default 50).

**Umsetzung:** `RepositoryStatisticsSyncRunner` (Einzelverifikation über
`GetIssueByNumberAsync`), `GitHubRepositoryStatisticsApiClient`.

## Credential-Auswahl: Installation → PAT → anonym, fest je Scan

**Beschreibung:** Der GitHub-Zugriff der Statistik wählt zu Scanbeginn
einmalig eine Zugangsdaten-Identität: zuerst GitHub-App-Installationen mit
bekannter Repository-Zuordnung (sortiert nach Anbindung/Installation), dann
das konfigurierte `GitHub:Token` (PAT), zuletzt anonymer öffentlicher Zugriff.

**Verhalten:**
- Ein Kandidat gilt erst als verwendbar, wenn sowohl die Repository-Metadaten
  lesbar sind als auch eine leichte Issues-Endpunkt-Probe erfolgreich
  antwortet — eine App-Installation kann Metadaten ohne `Issues:read` lesen
  und wäre sonst falsch gewählt.
- Während eines Scans wird die Credential-Identität nicht gewechselt; ein
  kurz vor Ablauf stehendes Installations-Token wird innerhalb derselben
  Installation erneuert statt auf PAT/anonym zu fallen.
- Anonyme Aufrufe enthalten nachweislich keinen Authorization-Header.
- Für private Repositories ist eine GitHub-App-Installation mit `Issues:read`
  oder ein PAT mit passendem Scope erforderlich; öffentliche Repositories
  funktionieren auch anonym mit den bekannten engen Rate-Limits.

**Umsetzung:** `GitHubStatisticsAccessService` (Credential-Matrix),
`GitHubRepositoryStatisticsApiClient` (explizite Authorization je Request,
kein statischer Default im `github-statistics`-HttpClient),
`GitHubInstallationTokenCache`.
