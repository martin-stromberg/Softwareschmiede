# GitHub-Ereignismapping für die smarte Orchestrierung

Recherchestand: GitHub-Dokumentation „Webhook events and payloads“ (`https://docs.github.com/en/webhooks/webhook-events-and-payloads`) sowie Abgleich mit dem bestehenden Transformer und der bestehenden Absenderprüfung. Diese Datei legt die verbindliche fachliche Interpretation des im Issue geforderten Ereignisumfangs fest.

## Verbindliche Zählweise

Der Issue nennt 13 Ereignistypen. „Pull Request geschlossen“ ist dabei **ein** logischer Ereignistyp mit zwei verpflichtend getesteten Ausprägungen (`merged=true` und `merged=false`), nicht zwei getrennte Typen. „Pull-Request-Kommentar hinzugefügt“ ist ebenfalls **ein** logischer Ereignistyp, der technisch aus drei Kommentarformen entstehen kann.

| # | Logischer Ereignistyp | Verbindliche Webhook-Abbildung |
|---|---|---|
| 1 | Issue erstellt | `issues.opened`; Payloads mit `issue.pull_request` werden nicht als Issue-Ereignis behandelt |
| 2 | Issue-Kommentar hinzugefügt | `issue_comment.created`, wenn das zugehörige `issue`-Objekt **keinen** `pull_request`-Schlüssel enthält |
| 3 | Pull Request erstellt | `pull_request.opened` |
| 4 | Pull-Request-Kommentar hinzugefügt | `issue_comment.created` mit `issue.pull_request` (Conversation-Kommentar), `pull_request_review_comment.created` (Inline-Review-Kommentar) und `pull_request_review.submitted` mit nicht-leerem `body` (Review-Kommentar). Das normalisierte Ereignis trägt `commentForm` = `issueComment`/`reviewComment`/`review`. Ein `pull_request_review.submitted` mit leerem Body ist kein Kommentarereignis. |
| 5 | Issue-Assignee-Zuweisung | `issues.assigned` |
| 6 | Pull-Request-Assignee-Zuweisung | `pull_request.assigned` |
| 7 | Pull-Request-Reviewer-Zuweisung | `pull_request.review_requested`; `requested_reviewer` bzw. `requested_team` werden übernommen |
| 8 | Issue geschlossen | `issues.closed`; `state_reason` (`completed`/`not_planned`) wird übernommen |
| 9 | Pull Request geschlossen | `pull_request.closed`; verpflichtende Ausprägungen `merged=true` (mit `merged_at`, `merge_commit_sha`) und `merged=false` |
| 10 | Issue wiedereröffnet | `issues.reopened` |
| 11 | Security-Vulnerability erstellt | `dependabot_alert.created`; `reintroduced` und `auto_reopened` werden als eigenständige Wiedereröffnungsklasse desselben Security-Ereignismodells normalisiert, nicht stillschweigend als Neuerstellung |
| 12 | Security-Vulnerability geschlossen | `dependabot_alert.fixed`, `dependabot_alert.dismissed`, `dependabot_alert.auto_dismissed` und `dependabot_alert.withdrawn`; alle werden als geschlossen normalisiert, aber mit unterscheidbarem `closeReason` (`fixed`, `dismissed` inkl. `dismissed_reason`, `auto_dismissed`, `withdrawn`) |
| 13 | Action fehlgeschlagen | `workflow_run.completed` mit `conclusion` in `failure`, `timed_out`, `startup_failure` oder `action_required` |

## Security-Scope

Der v1-Scope von „Security-Vulnerability“ ist verbindlich **Dependabot Alert**. Begründung: Dependabot-Alerts sind die GitHub-Ereignisse, die unmittelbar eine verwundbare Abhängigkeit, Manifest-Datei und erste korrigierte Version beschreiben und damit zu der bereits vorhandenen Security-Issue-/Aufgabenlogik sowie zu Backlog-arbeitsfähiger Korrektur passen. Code-Scanning- und Secret-Scanning-Alerts haben andere Schließ- und Korrektursemantik und sind nicht Teil der ersten Umsetzung; das Modell erhält dennoch ein erweiterbares `alertClass`-Feld.

Pflichtfelder eines Security-Ereignisses:

- `alert.number`, `alert.state`, `alert.html_url`, `created_at`, `updated_at`,
- `dependency.package.ecosystem`, `dependency.package.name`, `dependency.manifest_path`,
- `security_advisory.ghsa_id`, `cve_id` (sofern vorhanden), `severity`, `summary`,
- `security_vulnerability.vulnerable_version_range`, `first_patched_version`,
- bei Schließereignissen `fixed_at`, `dismissed_at`, `dismissed_by`, `dismissed_reason`, `dismissed_comment`, `auto_dismissed_at` je nach Vorhandensein.

## Action-Fehlschlag-Scope

Verbindlich ist ausschließlich `workflow_run` mit Action `completed`. `check_run` und `check_suite` werden in v1 nicht abonniert, weil sie job- bzw. check-suite-granular zusätzliches Rauschen und Drittanbieter-Checks erzeugen. Das normalisierte Ereignis enthält mindestens:

- `workflow_run.id`, `name`, `run_number`, `run_attempt`, `html_url`, `conclusion`, `event`,
- `head_branch`, `head_sha`, `actor`, `created_at`, `updated_at`,
- `pull_requests[]` soweit im Payload vorhanden,
- `previous_attempt_url` bei Re-Runs.

`workflow_run.id` plus `run_attempt` gehören in den Ereignis-/Dedup-Schlüssel. `head_branch` und das auslösende `event` werden nicht hart weggefiltert, sondern an die Orchestrierung übergeben; sie kann Staging-/Pre-Release-Bezüge fachlich bewerten.

## Benötigte GitHub-App-Berechtigungen und Subscriptions

Mindestzielkonfiguration zusätzlich zum Bestand:

- `Issues` (read) und Webhook `Issues` — bestehend,
- `Pull requests` (read) und Webhook `Pull request` — bestehend, zusätzlich für Assignee/Reviewer/Close,
- Webhook `Issue comment` — bestehend,
- Webhook `Pull request review` und `Pull request review comment` sowie die zugehörige Pull-Request-Lesefähigkeit,
- `Dependabot alerts` (read) und Webhook `Dependabot alert`,
- `Actions` (read) und Webhook `Workflow run`.

`Checks` ist für v1 nicht erforderlich.

## Verifizierbarer Absenderkreis

Die Webhook-Authentizität bleibt HMAC/`X-Hub-Signature-256`; die fachliche Absenderberechtigung ist davon getrennt. Jede normalisierte Beobachtung muss `sender.node_id`, `sender.id`, `sender.login`, `sender.type`, `repository.owner.node_id/login/type` und `installation.id` enthalten.

Zugelassen sind ausschließlich:

1. `sender.node_id == repository.owner.node_id` (User-Owner oder Organisationskonto selbst),
2. die eigene GitHub-App bzw. ihr Bot-Login `<app-slug>[bot]`, soweit über Installations-/App-Metadaten verifizierbar,
3. GitHub-Automatisierungskonten aus einer versionierten, dokumentierten Allowlist mit verifizierbarem `sender.type == "Bot"`: mindestens `github-actions[bot]`, `app/github-actions`, `dependabot[bot]`, `github-advanced-security[bot]`.

Organisationsmitglieder ohne Owner-Gleichheit sind in v1 **nicht** automatisch zugelassen. Eine spätere Erweiterung müsste Mitgliedschaft/Rolle über verifizierbare GitHub-API-Nachschläge prüfen; frei wählbare Logins oder Anzeigenamen reichen nie.

## Mindestdatenvertrag normalisierter Ereignisse

Jedes normalisierte Ereignis enthält mindestens:

- `eventKey`, serverseitige Sequenz/Eventmarke und `deliveryId` (`X-GitHub-Delivery`),
- rohes `eventType` (`event.action`) plus normalisierten `kind` und typspezifische Diskriminatoren (`commentForm`, `merged`, `closeReason`, `alertClass`, `conclusion`),
- `repository.node_id`, numerische Repository-ID, `full_name`, `owner` mit Node-ID/Login/Type, `default_branch`,
- `installation.id`,
- `sender` mit Node-ID, numerischer ID, Login und Type,
- `reference` mit `kind` (`Issue`, `PullRequest`, `SecurityAlert`, `WorkflowRun`), Nummer bzw. Run-/Alert-Identität, Node-/Objekt-ID, `html_url`, Titel/Name,
- `occurredAt` aus dem jeweils fachlich passenden Payload-Zeitpunkt,
- typspezifische Akteure (`assignee`, `requested_reviewer`, `dismissed_by`, `actor`),
- Inhaltstext bzw. vollständige Rohpayload bzw. trunkierte Rohpayload mit Trunkierungsflag und vollständigem Hash,
- typspezifische Kontextfelder für Backlog-, Staging- und Pre-Release-Bewertung: bei PRs `head/base.ref`, `draft`, `merged`, `merge_commit_sha`; bei Security-Alerts Advisory/Paket/Manifest/Patch-Version; bei Workflow-Runs Branch, SHA, Auslöser, Versuch und verknüpfte PRs.

## Reconciliation-Konsequenz

Für die neuen Typen reicht der bisherige Erstellungs-/Kommentarscan nicht. Die Reconciliation benötigt API-Pendants mindestens für Issues/PR-Zustände, Dependabot-Alerts und Workflow-Runs und muss ihre Ergebnisse durch denselben Transformer in webhook-äquivalente Ereignisse überführen.
