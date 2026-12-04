# Enums — Bestandsaufnahme

## `UpdateChannel`
Datei: `src/Softwareschmiede/Application/Services/Updates/UpdateModels.cs:50`

| Wert | Bedeutung |
|------|-----------|
| `Stable = 0` | Ausschließlich stabile Produktivversionen werden als Update-Kandidaten berücksichtigt |
| `ReleaseCandidate = 1` | Ausschließlich Prerelease-Versionen (Release-Kandidaten) werden berücksichtigt |

Relevanz: Die Release-Art-Klassifikation der `version.json` (`UpdatePathChannelResolver.ResolveChannelForTagName`) bildet auf diesen Enum ab; `DatabasePathResolver` nutzt `== UpdateChannel.Stable` als Produktivkriterium.

## `UpdateMode`
Datei: `src/Softwareschmiede/Application/Services/Updates/UpdateModels.cs:37`

| Wert | Bedeutung |
|------|-----------|
| `Off = 0` | Update-Prüfung und -Installation deaktiviert |
| `CheckOnly = 1` | Nur prüfen; Update wird angeboten, nie automatisch installiert |
| `CheckAndRunAtStartup = 2` | Beim Programmstart prüfen und automatisch installieren |

Relevanz als Benennungs-/Persistenzkonvention: wird als Zahl in `AppSettingService` (`updates.mode`) gespeichert; die UI arbeitet mit einer Option-Wrapper-Klasse (`UpdateModeOption` mit `ForMode`/`All`/`Label`). Ein Enum für den Datenbankpfad-Modus (automatisch/spezifisch) existiert **nicht** — die in der Anforderung genannten Referenzkonventionen (`UpdateChannel`, `ScmAccountMode` in `src/Softwareschmiede/Domain/Enums/`, `ScmBackmergeMode`) folgen alle demselben Muster: Enum im Domain-/Application-Bereich + numerische Persistenz + Option-Wrapper in der UI.
