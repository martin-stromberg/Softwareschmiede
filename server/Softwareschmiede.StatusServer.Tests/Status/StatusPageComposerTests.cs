using FluentAssertions;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Pages;
using Softwareschmiede.StatusServer.Status;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Status;

/// <summary>Tests für <see cref="StatusPageComposer"/> (HTML-Rendern aller Sektionen).</summary>
public sealed class StatusPageComposerTests
{
    private static StatusPageComposer CreateSut(TestTimeProvider time) => new(time);

    private static PageUserContext UserContext(bool isAdmin = true, ThemePreference theme = ThemePreference.Auto)
        => new("tester", isAdmin, "token-value", "__RequestVerificationToken", theme);

    private static InstanceSnapshotView OnlineInstance()
        => new(
            "inst-1234567890",
            "Martin-PC",
            new StatusSnapshot
            {
                InstanceId = "inst-1234567890",
                InstanceName = "Martin-PC",
                CreatedUtc = new DateTimeOffset(2026, 1, 1, 11, 59, 0, TimeSpan.Zero),
                ProtocolVersion = RelayProtocolVersion.Current,
                AppVersion = "2.4.0",
                RunningAutomationsCount = 1,
                WorkItems =
                [
                    new StatusSnapshotWorkItem
                    {
                        Title = "Laufende Aufgabe",
                        Status = "Started",
                        RunStatus = "Running",
                        IssueNumber = 479,
                        IssueUrl = "https://github.com/o/r/issues/479",
                        RepositoryName = "repo",
                        HasActiveRun = true,
                        PullRequests = [new StatusSnapshotPullRequest(12, "PR-Titel", "https://github.com/o/r/pull/12", "Open", "o/r")],
                    },
                    new StatusSnapshotWorkItem
                    {
                        Title = "Wartende Aufgabe",
                        Status = "Started",
                        RunStatus = "WaitingForInput",
                        IssueNumber = 478,
                        IssueUrl = "https://github.com/o/r/issues/478",
                    },
                ],
                ScmEvents =
                [
                    new StatusSnapshotScmEvent
                    {
                        Status = "Verarbeitet",
                        Reason = "Run gestartet",
                        ReceivedUtc = new DateTimeOffset(2026, 1, 1, 11, 58, 0, TimeSpan.Zero),
                        ReferenceDisplay = "IssueComment #478",
                        Url = "https://github.com/o/r/issues/478#comment-1",
                    },
                ],
            },
            Connected: true,
            RegisteredUtc: new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero),
            LastSeenUtc: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero),
            IsStale: false);

    private static IReadOnlyList<GitHubRepositoryStatus> GitHubRepos()
        =>
        [
            new GitHubRepositoryStatus(
                "owner/repo",
                "https://github.com/owner/repo",
                [new GitHubPullRequestView(482, "Backmerge", "https://github.com/owner/repo/pull/482")],
                [new GitHubReleaseView("Hotfix", "v2.3.1", "https://github.com/owner/repo/releases/v2.3.1",
                    new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))],
                5,
                new DateTimeOffset(2026, 1, 1, 11, 59, 30, TimeSpan.Zero),
                null,
                null),
        ];

    /// <summary>Die Seite enthält alle Kernsektionen, Meta-Refresh und außer dem
    /// Abmelde-Button der Navigation keine Aktionsbuttons (read-only).</summary>
    [Fact]
    public void Render_OnlineInstance_ContainsAllSectionsAndNoButtons()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext());

        html.Should().Contain("meta http-equiv=\"refresh\" content=\"15\"");
        html.Should().Contain("name=\"viewport\"");
        html.Should().Contain("App-Instanzen");
        html.Should().Contain("Aktuelle Aufgaben");
        html.Should().Contain("Letzte SCM-Ereignisse");
        html.Should().Contain("Offene Pull Requests");
        html.Should().Contain("Letzte Releases");
        html.Should().Contain("badge online");
        html.Should().Contain("Martin-PC");
        var withoutLogoutButton = html.Replace("<button type=\"submit\">Abmelden</button>", string.Empty);
        withoutLogoutButton.Should().NotContain("<button");
    }

    /// <summary>Die Shell-Kopfzeile trägt das Produkt-Signet und die
    /// Hauptnavigation (Status, Profil).</summary>
    [Fact]
    public void Render_ShellHeader_ShowsSignetAndNav()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext());

        html.Should().Contain("<header class=\"shell\">");
        html.Should().Contain("class=\"signet\"");
        html.Should().Contain("signet-name\">Softwareschmiede Status</span>");
        html.Should().Contain("<nav class=\"shell-nav\"");
        html.Should().Contain("class=\"nav-link\" href=\"/\">Status</a>");
        html.Should().Contain("class=\"nav-link\" href=\"/profile\">Profil</a>");
    }

    /// <summary>Die Navigation enthält das Abmelde-Formular mit Antiforgery-Feld,
    /// den Benutzernamen, das Admin-Rollen-Badge und die gruppierte
    /// Administration-Einheit mit den drei Admin-Links.</summary>
    [Fact]
    public void Render_Navigation_AdminShowsAdminGroupAndLogoutForm()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext(isAdmin: true));

        html.Should().Contain("action=\"/logout\"");
        html.Should().Contain("name=\"__RequestVerificationToken\" value=\"token-value\"");
        html.Should().Contain("method=\"post\" action=\"/logout\"");
        html.Should().Contain("href=\"/profile\"");
        html.Should().Contain("class=\"nav-group\"");
        html.Should().Contain("nav-group-label\" href=\"/admin/users\">Administration</a>");
        html.Should().Contain("href=\"/admin/users\">Benutzer</a>");
        html.Should().Contain("href=\"/admin/tokens\">Tokens</a>");
        html.Should().Contain("href=\"/admin/settings\">Einstellungen</a>");
        html.Should().Contain("class=\"role-chip admin\">Administration</span>");
        html.Should().Contain("user-name\">tester</span>");
    }

    /// <summary>Ein Überwacher sieht in der Navigation keine Admin-Links,
    /// aber ebenfalls ein Rollen-Badge (Überwacher).</summary>
    [Fact]
    public void Render_Navigation_WatcherHidesAdminLinks()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext(isAdmin: false));

        html.Should().Contain("action=\"/logout\"");
        html.Should().Contain("class=\"role-chip watcher\">&#220;berwacher</span>");
        html.Should().NotContain("/admin/users");
        html.Should().NotContain("/admin/tokens");
        html.Should().NotContain("/admin/settings");
        html.Should().NotContain("Administration");
        html.Should().NotContain("class=\"nav-group\"");
    }

    /// <summary>Referenzierte Objekte werden als klickbare GitHub-Links gerendert.</summary>
    [Fact]
    public void Render_References_RenderedAsGitHubLinks()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext());

        html.Should().Contain("href=\"https://github.com/o/r/issues/479\"");
        html.Should().Contain("href=\"https://github.com/o/r/pull/12\"");
        html.Should().Contain("href=\"https://github.com/owner/repo/pull/482\"");
        html.Should().Contain("href=\"https://github.com/owner/repo/releases/v2.3.1\"");
        html.Should().Contain("href=\"https://github.com/o/r/issues/478#comment-1\"");
    }

    /// <summary>Eine getrennte Instanz erhält die Offline-Warnzeile in der
    /// Instanzkarte; der Gesamtstatus und die GitHub-Sektionen bleiben normal.</summary>
    [Fact]
    public void Render_DisconnectedInstance_ShowsOfflineNote()
    {
        var time = new TestTimeProvider();
        var offline = OnlineInstance() with { Connected = false, IsStale = true };
        var html = CreateSut(time).Render([offline], GitHubRepos(), 15, UserContext());

        html.Should().Contain("class=\"card-warn\"");
        html.Should().Contain("offline seit");
        html.Should().Contain("badge offline");
        html.Should().Contain("Offene Pull Requests");
    }

    /// <summary>Ohne Instanzdaten wird der geführte Leer-Zustand als
    /// Onboarding-Karte mit den drei Einrichtungsschritten gerendert; der
    /// Admin sieht den Link in die Token-Verwaltung.</summary>
    [Fact]
    public void Render_NoInstances_ShowsOnboardingCard()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([], [], 15, UserContext());

        html.Should().Contain("badge offline");
        html.Should().Contain("keine Daten");
        html.Should().Contain("class=\"onboard\"");
        html.Should().Contain("Keine App-Instanzen registriert");
        html.Should().Contain("Token erstellen");
        html.Should().Contain("Token hinterlegen");
        html.Should().Contain("Verbindung prüfen");
        html.Should().Contain("Remote-Übersicht");
        html.Should().Contain("href=\"/admin/tokens\"");
    }

    /// <summary>Ein Überwacher sieht im Leer-Zustand die Onboarding-Karte,
    /// aber keinen Link in die Admin-Token-Verwaltung.</summary>
    [Fact]
    public void Render_NoInstances_Watcher_HidesTokenLink()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([], [], 15, UserContext(isAdmin: false));

        html.Should().Contain("class=\"onboard\"");
        html.Should().NotContain("href=\"/admin/tokens\"");
        html.Should().Contain("Token-Verwaltung");
    }

    /// <summary>Ein GitHub-Abruffehler wird als Error-Card mit Fehlertext,
    /// Zeitstempel und „Erneut prüfen"-Reload-Link angezeigt.</summary>
    [Fact]
    public void Render_GitHubError_ShowsErrorCard()
    {
        var time = new TestTimeProvider();
        var repos = new List<GitHubRepositoryStatus>
        {
            new("owner/repo", "https://github.com/owner/repo", [], [], null, null,
                "403 rate limit", new DateTimeOffset(2026, 1, 1, 11, 59, 0, TimeSpan.Zero)),
        };
        var html = CreateSut(time).Render([OnlineInstance()], repos, 15, UserContext());

        html.Should().Contain("class=\"err-card\"");
        html.Should().Contain("GitHub-Daten konnten nicht abgerufen werden");
        html.Should().Contain("403 rate limit");
        html.Should().Contain("Erneut prüfen");
    }

    /// <summary>HTML-relevante Zeichen in Benutzerinhalten werden escaped.</summary>
    [Fact]
    public void Render_UserContent_IsHtmlEncoded()
    {
        var time = new TestTimeProvider();
        var instance = OnlineInstance();
        var snapshot = instance.Snapshot! with
        {
            WorkItems =
            [
                new StatusSnapshotWorkItem
                {
                    Title = "<script>alert(1)</script>",
                    Status = "Started",
                },
            ],
        };
        var html = CreateSut(time).Render([instance with { Snapshot = snapshot }], [], 15, UserContext());

        html.Should().NotContain("<script>alert(1)</script>");
        html.Should().Contain("&lt;script&gt;");
    }

    /// <summary>Null-Listen im Snapshot (WorkItems, ScmEvents, PullRequests) werden als leere
    /// Sektionen gerendert, statt das Rendern mit einer NRE abzubrechen (M4).</summary>
    [Fact]
    public void Render_NullCollections_RenderEmptySections()
    {
        var time = new TestTimeProvider();
        var instance = OnlineInstance();
        var snapshot = instance.Snapshot! with
        {
            // Absichtlich null trotz non-nullable Deklaration: Kabel-/Deserialisierungsfälle (M4).
            WorkItems = null!,
            ScmEvents = null!,
        };
        var html = CreateSut(time).Render([instance with { Snapshot = snapshot }], [], 15, UserContext());

        html.Should().Contain("Aktuelle Aufgaben");
        html.Should().Contain("Letzte SCM-Ereignisse");
        html.Should().Contain("Keine aktiven Aufgaben");
        html.Should().Contain("Keine Ereignisse");
    }

    /// <summary>Nicht-http(s)-URLs werden nicht als href ausgegeben, sondern nur als Text —
    /// Whitelist gegen javascript:-/data:-Links (M5).</summary>
    [Fact]
    public void Render_NonHttpScheme_UrlRenderedAsTextOnly()
    {
        var time = new TestTimeProvider();
        var instance = OnlineInstance();
        var snapshot = instance.Snapshot! with
        {
            WorkItems =
            [
                new StatusSnapshotWorkItem
                {
                    Title = "Aufgabe",
                    Status = "Started",
                    RunStatus = "Running",
                    IssueNumber = 1,
                    IssueUrl = "javascript:alert(1)",
                    HasActiveRun = true,
                },
            ],
            ScmEvents =
            [
                new StatusSnapshotScmEvent
                {
                    Status = "Verarbeitet",
                    ReceivedUtc = new DateTimeOffset(2026, 1, 1, 11, 58, 0, TimeSpan.Zero),
                    ReferenceDisplay = "Ereignis",
                    Url = "file:///etc/passwd",
                },
            ],
        };
        var html = CreateSut(time).Render([instance with { Snapshot = snapshot }], [], 15, UserContext());

        html.Should().NotContain("href=\"javascript:");
        html.Should().NotContain("href=\"file:");
        html.Should().Contain("#1");
        html.Should().Contain("Ereignis");
    }

    /// <summary>Die aggregierten Bereiche tragen den Instanzbezug: Instanzkarte,
    /// „Instanz"-Spalte der Aufgaben-Tabelle und Quell-Instanz im SCM-Feed.</summary>
    [Fact]
    public void Render_AggregatedSections_CarryInstanceReference()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext());

        html.Should().Contain("class=\"inst-card\"");
        html.Should().Contain("inst-name\">Martin-PC");
        html.Should().Contain("<th>Instanz</th>");
        html.Should().Contain("class=\"feed-meta\"");
        html.Should().Contain("class=\"inst\">Martin-PC");
    }

    /// <summary>Die Instanzkarte zeigt ausschließlich Felder mit Datenquelle:
    /// Status-Chip, App-Version, letzten Kontakt (relativ) und die Zahl aktiver
    /// Automatisierungen; quellen-lose Entwurfs-Felder fehlen (OF-1).</summary>
    [Fact]
    public void Render_InstanceCard_ShowsOnlyFieldsWithDataSource()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext());

        html.Should().Contain("class=\"inst-card\"");
        html.Should().Contain("inst-name\">Martin-PC");
        html.Should().Contain("badge online");
        html.Should().Contain("chip ver\">2.4.0");
        html.Should().Contain("Letzter Kontakt");
        html.Should().Contain("Aktive Automatisierungen");
        html.Should().Contain("kv-value\">1");
        html.Should().Contain("vor ");
        // Felder ohne Datenquelle erscheinen nicht.
        html.Should().NotContain("Host:");
        html.Should().NotContain("PID:");
        html.Should().NotContain("Laufzeit");
        html.Should().NotContain("PROD");
    }

    /// <summary>Die Tabelle „Aktuelle Aufgaben" aggregiert die WorkItems aller
    /// Instanzen mit allen Entwurfs-Spalten, Instanzbezug je Zeile, Art/Zweck
    /// inkl. Purpose, Issue-/PR-Chips (PR-Status als Chip, PR-Titel als Tooltip)
    /// und „pausiert bis"-Substatus; es gibt weder TSK-ID noch Filter (OF-2/OF-3).</summary>
    [Fact]
    public void Render_TasksTable_AggregatesInstancesWithAllColumns()
    {
        var time = new TestTimeProvider();
        var second = OnlineInstance() with
        {
            InstanceId = "inst-999",
            InstanceName = "Build-Server",
            Snapshot = OnlineInstance().Snapshot! with
            {
                InstanceId = "inst-999",
                WorkItems =
                [
                    new StatusSnapshotWorkItem
                    {
                        Title = "Pausierte Aufgabe",
                        Status = "Gestartet",
                        RunStatus = "Running",
                        Kind = "Instruction",
                        Purpose = "IssueAufbereitung",
                        PausedUntilUtc = new DateTimeOffset(2026, 1, 1, 14, 30, 0, TimeSpan.Zero),
                        LastHeartbeatUtc = new DateTimeOffset(2026, 1, 1, 11, 13, 0, TimeSpan.Zero),
                    },
                ],
            },
        };
        var html = CreateSut(time).Render([OnlineInstance(), second], [], 15, UserContext());

        html.Should().Contain("<th>Aufgabe</th><th>Status</th><th>Substatus</th><th>Art / Zweck</th>");
        html.Should().Contain("<th>Instanz</th><th>Repository</th><th>Referenzen</th>");
        html.Should().Contain("Letzter Heartbeat");
        html.Should().Contain("chip ref\" href=\"https://github.com/o/r/issues/479\">#479");
        html.Should().Contain("Laufende Aufgabe");
        html.Should().Contain("Wartende Aufgabe");
        html.Should().Contain("Pausierte Aufgabe");
        // Purpose erstmals dargestellt (Kind / Purpose).
        html.Should().Contain("Instruction / IssueAufbereitung");
        // Instanzbezug je Zeile.
        html.Should().Contain("td class=\"muted\">Martin-PC");
        html.Should().Contain("td class=\"muted\">Build-Server");
        // PR-Chip mit Titel-Tooltip und Status-Chip.
        html.Should().Contain("PR #12");
        html.Should().Contain("title=\"PR-Titel\"");
        html.Should().Contain("chip type\">Open");
        // Substatus mit „pausiert bis".
        html.Should().Contain("pausiert bis 14:30:00");
        // Heartbeat relativ formatiert.
        html.Should().Contain("vor 47 Min.");
        // Kein Filter/Suchfeld.
        html.Should().NotContain("filtern");
        html.Should().NotContain("<input type=\"text\"");
    }

    /// <summary>Der Feed „Letzte SCM-Ereignisse" aggregiert die Ereignisse aller
    /// Instanzen (neueste zuerst) mit Status-Badge, Typ-Chip aus der
    /// ReferenceDisplay, verlinkter Referenz und Quell-Instanz je Zeile.</summary>
    [Fact]
    public void Render_ScmFeed_AggregatesAcrossInstancesNewestFirst()
    {
        var time = new TestTimeProvider();
        var second = OnlineInstance() with
        {
            InstanceId = "inst-999",
            InstanceName = "Build-Server",
            Snapshot = OnlineInstance().Snapshot! with
            {
                InstanceId = "inst-999",
                ScmEvents =
                [
                    new StatusSnapshotScmEvent
                    {
                        Status = "Wartend",
                        Reason = "Wartet auf Freigabe",
                        ReceivedUtc = new DateTimeOffset(2026, 1, 1, 11, 59, 30, TimeSpan.Zero),
                        ReferenceDisplay = "PullRequest #510",
                        Url = "https://github.com/o/r/pull/510",
                    },
                ],
            },
        };
        var html = CreateSut(time).Render([OnlineInstance(), second], [], 15, UserContext());

        // Neueres Ereignis (11:59:30, Build-Server) vor älterem (11:58:00, Martin-PC).
        var idxNew = html.IndexOf("Wartet auf Freigabe", StringComparison.Ordinal);
        var idxOld = html.IndexOf("Run gestartet", StringComparison.Ordinal);
        idxNew.Should().BeGreaterThanOrEqualTo(0);
        idxOld.Should().BeGreaterThan(idxNew);
        // Typ-Chips aus ReferenceDisplay und verlinkte Referenz-Chips.
        html.Should().Contain("chip type\">IssueComment");
        html.Should().Contain("chip type\">PullRequest");
        html.Should().Contain("chip ref\" href=\"https://github.com/o/r/pull/510\">#510");
        // Quell-Instanz je Feed-Zeile.
        html.Should().Contain("class=\"inst\">Build-Server");
        html.Should().Contain("class=\"inst\">Martin-PC");
    }

    /// <summary>Das eingebettete CSS enthält keine nowrap-/Fixbreiten-Regeln, die auf
    /// Mobilgeräten den Umbruch verhindern (Usability-Fix).</summary>
    [Fact]
    public void Render_Css_AllowsWrappingForMobile()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext());

        // nowrap ist ausschließlich für die kurzen Einzel-Token-Spalten erlaubt
        // (Heartbeat-/Datums-Werte wie „vor 47 Min.“ oder „01.01.2026“, die nie umbrechen müssen).
        var cssExcludingAllowed = html
            .Replace("td.hb { white-space: nowrap; }", string.Empty)
            .Replace(".gh-date { font-size: 12px; color: var(--muted); white-space: nowrap; }", string.Empty);
        cssExcludingAllowed.Should().NotContain("white-space: nowrap");
        cssExcludingAllowed.Should().NotContain("white-space:nowrap");
        html.Should().Contain("name=\"viewport\"");
    }

    /// <summary>Ein Benutzer mit Dark-Einstellung erhält <c>data-theme="dark"</c>
    /// am selbst gebauten <c>&lt;html&gt;</c>-Tag der Status-Seite.</summary>
    [Fact]
    public void Render_DarkTheme_SetsDataThemeOnHtmlTag()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext(theme: ThemePreference.Dark));

        html.Should().Contain("<html lang=\"de\" data-theme=\"dark\">");
    }

    /// <summary>Das eingebettete CSS definiert die Theme-Variablen beider Schemata:
    /// Custom Properties auf <c>:root</c>, <c>data-theme="dark"</c>-Override und die
    /// <c>prefers-color-scheme</c>-Media-Query mit dem
    /// <c>:not([data-theme="light"])</c>-Selektor (explizites Light gewinnt gegen
    /// dunkle Systemeinstellung) samt <c>color-scheme</c> für native Controls.</summary>
    [Fact]
    public void Render_Css_DefinesThemeVariablesAndMediaQuery()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext());

        html.Should().Contain("--bg:");
        html.Should().Contain(":root[data-theme=\"dark\"]");
        html.Should().Contain("@media (prefers-color-scheme: dark)");
        html.Should().Contain(":root:not([data-theme=\"light\"])");
        html.Should().Contain("color-scheme: dark");
        html.Should().Contain("color-scheme: light");
        // Keine fest verdrahteten Hex-Farben in den Seiten-CSS-Blöcken außerhalb
        // der Variablendefinitionen — alle Regeln referenzieren var(--…).
        html.Should().NotContain("background: #f4f5f7");
    }

    /// <summary>Das gerenderte Markup enthält keine <c>style=</c>-Attribute mehr —
    /// Regressionsschutz für die durch Klassen ersetzten Inline-Styles
    /// (Instanz-Tag im Header, „Letzte Releases"-Überschrift).</summary>
    [Fact]
    public void Render_NoInlineStyles()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext());

        html.Should().NotContain("style=");
        html.Should().Contain("class=\"inst\">Martin-PC");
        html.Should().Contain("class=\"count-chip\"");
    }

    /// <summary>Die eingebetteten Theme-Variablen tragen die
    /// „Precision Operations"-Palette (Primary #2563EB, Surface-Stufen)
    /// und die Chip-/Rollen-Token des neuen Badge-Systems; Literal-Farben
    /// stehen nur in den Variablendefinitionen.</summary>
    [Fact]
    public void Render_Css_UsesPrecisionOperationsPalette()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext());

        html.Should().Contain("--accent: #2563eb");
        html.Should().Contain("--bg: #f8f9ff");
        html.Should().Contain("--surface-low:");
        html.Should().Contain("--role-admin-bg:");
        html.Should().Contain("--role-watcher-bg:");
        html.Should().Contain("--chip-ref-bg:");
        // Dark-Palette deckt dieselben Token-Familien ab.
        html.Should().Contain("--role-watcher-fg:");
        html.Should().Contain("--chip-wait-fg:");
    }

    /// <summary>Die Fußzeile trägt den Produkt-Hinweis und den
    /// Reload-Link (GET auf die aktuelle URL).</summary>
    [Fact]
    public void Render_Footer_ShowsProductNoteAndReloadLink()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], [], 15, UserContext());

        html.Should().Contain("class=\"page-foot\"");
        html.Should().Contain("server-gerendert");
        html.Should().Contain("class=\"reload\" href=\"\"");
    }

    /// <summary>Discovery-Fehler erscheinen als repository-übergreifende Fehlerkarte
    /// mit Zeitpunkt und Reload-Link.</summary>
    [Fact]
    public void Render_GitHubDiscoveryError_ShowsGlobalErrorCard()
    {
        var time = new TestTimeProvider();
        var discovery = new GitHubRepositoryDiscoveryStatus(
            "user-token", 0, false, null, false, null,
            "HTTP 403 – Zugriff verweigert.", new DateTimeOffset(2026, 1, 1, 11, 59, 0, TimeSpan.Zero));
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext(), discovery);

        html.Should().Contain("GitHub Repository-Erkennung");
        html.Should().Contain("class=\"err-card\"");
        html.Should().Contain("Die automatische Repository-Erkennung ist fehlgeschlagen");
        html.Should().Contain("HTTP 403");
        html.Should().Contain("11:59:00");
        html.Should().Contain("Erneut prüfen");
    }

    /// <summary>Kappung wird verständlich als Hinweis gerendert.</summary>
    [Fact]
    public void Render_GitHubDiscoveryTruncated_ShowsWarning()
    {
        var time = new TestTimeProvider();
        var discovery = new GitHubRepositoryDiscoveryStatus(
            "user-token", 1, true, 1, false, new DateTimeOffset(2026, 1, 1, 11, 59, 0, TimeSpan.Zero), null, null);
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext(), discovery);

        html.Should().Contain("GitHub Repository-Erkennung");
        html.Should().Contain("class=\"card-warn\"");
        html.Should().Contain("AutoDiscoverMaxRepositories");
        html.Should().Contain("weitere erkannte Repositories werden nicht angezeigt");
    }

    /// <summary>Ein erfolgreiches, aber leeres Discovery-Ergebnis erzeugt einen
    /// erklärenden statt still leeren Zustand.</summary>
    [Fact]
    public void Render_GitHubDiscoveryEmpty_ShowsExplanation()
    {
        var time = new TestTimeProvider();
        var discovery = new GitHubRepositoryDiscoveryStatus(
            "public-owner", 0, false, null, false, new DateTimeOffset(2026, 1, 1, 11, 59, 0, TimeSpan.Zero), null, null);
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext(), discovery);

        html.Should().Contain("GitHub Repository-Erkennung");
        html.Should().Contain("keine zusätzlichen Repositories gefunden");
    }

    /// <summary>Ohne Discovery-Objekt bleibt das bisherige HTML ohne Discovery-Abschnitt.</summary>
    [Fact]
    public void Render_NoDiscovery_DoesNotRenderDiscoverySection()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext());

        html.Should().NotContain("GitHub Repository-Erkennung");
    }

    /// <summary>Bei Stale-Nutzung wird der veraltete Datenstand mit Zeitpunkt erkennbar.</summary>
    [Fact]
    public void Render_GitHubDiscoveryStale_ShowsStaleHint()
    {
        var time = new TestTimeProvider();
        var discovery = new GitHubRepositoryDiscoveryStatus(
            "user-token", 2, false, null, true, new DateTimeOffset(2026, 1, 1, 11, 30, 0, TimeSpan.Zero),
            "HTTP 500 – GitHub-Abruf fehlgeschlagen.", new DateTimeOffset(2026, 1, 1, 11, 59, 0, TimeSpan.Zero));
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext(), discovery);

        html.Should().Contain("GitHub Repository-Erkennung");
        html.Should().Contain("Erkennungsdaten sind veraltet");
        html.Should().Contain("Datenstand");
    }
    /// <summary>Kontextuelle Statistik-Links erscheinen in Aufgabenzeilen (per exaktem
    /// Vollnamen) und im SCM-Feed (per URL-Präfix), sobald das Repository im Katalog bekannt ist.</summary>
    [Fact]
    public void Render_KontextLinksInAufgabenUndScmFeedBeiBekanntemRepository()
    {
        var time = new TestTimeProvider();
        var instance = OnlineInstance() with
        {
            Snapshot = new StatusSnapshot
            {
                InstanceId = "inst-1234567890",
                InstanceName = "Martin-PC",
                CreatedUtc = new DateTimeOffset(2026, 1, 1, 11, 59, 0, TimeSpan.Zero),
                ProtocolVersion = RelayProtocolVersion.Current,
                WorkItems =
                [
                    new StatusSnapshotWorkItem
                    {
                        Title = "Aufgabe",
                        Status = "Started",
                        RunStatus = "Running",
                        RepositoryName = "o/r",
                        HasActiveRun = true,
                    },
                ],
                ScmEvents =
                [
                    new StatusSnapshotScmEvent
                    {
                        Status = "Verarbeitet",
                        Reason = "Run gestartet",
                        ReceivedUtc = new DateTimeOffset(2026, 1, 1, 11, 58, 0, TimeSpan.Zero),
                        ReferenceDisplay = "IssueComment #478",
                        Url = "https://github.com/o/r/issues/478",
                    },
                ],
            },
        };
        var catalog = new[]
        {
            new GitHubRepositoryCatalogEntry
            {
                RepositoryId = 777,
                Owner = "o",
                Name = "r",
                FullName = "o/r",
                FullNameNormalized = "o/r",
                HtmlUrl = "https://github.com/o/r",
                Sources = (int)RepositoryDiscoverySource.Configured,
                FirstSeenUtc = time.GetUtcNow(),
                LastSeenUtc = time.GetUtcNow(),
                UpdatedUtc = time.GetUtcNow(),
            },
        };

        var html = CreateSut(time).Render([instance], [], 60, UserContext(), catalogEntries: catalog);

        var occurrences = System.Text.RegularExpressions.Regex.Matches(html, "/repositories/777/statistics").Count;
        occurrences.Should().BeGreaterThanOrEqualTo(3,
            "Katalogabschnitt, Aufgabenzeile und SCM-Feed verlinken jeweils auf dieselbe Statistikseite");
    }

    /// <summary>Unbekannte Repositories erzeugen keine geratenen Statistik-Links.</summary>
    [Fact]
    public void Render_UnbekanntesRepositoryErzeugtKeinenKontextLink()
    {
        var time = new TestTimeProvider();
        var instance = OnlineInstance();
        var html = CreateSut(time).Render([instance], GitHubRepos(), 60, UserContext(), catalogEntries: []);
        html.Should().NotContain("/statistics");
        html.Should().Contain("numerische Repository-ID wird noch aufgelöst",
            "der Grund eines fehlenden Statistik-Links ist sichtbar und nicht nur im Tooltip versteckt");
    }

    /// <summary>U5: Die Statistik-Einstiege der Statusübersicht sind über das eingebettete
    /// CSS mit Padding und einer komfortablen Mindesthöhe als Touch-Ziele ausgelegt.</summary>
    [Fact]
    public void Render_StatistikLinksHabenTouchGeeignetesPadding()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext());

        html.Should().Contain(".stat-link { display: inline-block; padding:",
            "die Statistik-Einstiege erhalten Touch-geeignetes Padding");
        html.Should().Contain("min-height: 24px",
            "die Statistik-Einstiege erreichen die komfortable Mindesthöhe");
    }

    /// <summary>U8: Die Statistik-Links der Statusübersicht tragen eine dauerhafte
    /// Unterstreichung, damit sie unabhängig von der Farbe (insbesondere im Dark Theme
    /// mit nur ca. 1,8:1 Link-/Textkontrast) als interaktiv erkennbar sind.</summary>
    [Fact]
    public void Render_StatistikLinksSindFarbunabhaengigUnterstrichen()
    {
        var time = new TestTimeProvider();
        var html = CreateSut(time).Render([OnlineInstance()], GitHubRepos(), 15, UserContext());

        html.Should().Contain(".stat-link { display: inline-block; padding: 6px 7px; margin: -6px -4px; min-height: 24px; text-decoration: underline",
            "die Statistik-Einstiege erhalten eine dauerhafte nichtfarbliche Interaktionsmarkierung");
    }

}
