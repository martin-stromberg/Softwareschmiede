using System.Net;
using System.Text;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.Pages;

/// <summary>Gemeinsamer HTML-Rahmen aller server-gerenderten Seiten
/// (Doctype/Head/CSS/Footer) samt fixer Shell-Kopfzeile mit Produkt-Signet,
/// Navigation und Benutzer-Kontext (Design „Precision Operations").</summary>
internal static class PageShell
{
    /// <summary>Content-Type aller server-gerenderten HTML-Antworten.</summary>
    internal const string HtmlContentType = "text/html; charset=utf-8";

    private static readonly AsyncLocal<string?> CurrentBasePath = new();

    /// <summary><c>PathBase</c>-Praefix (z.B. <c>/softwareschmiede</c>) der aktuellen HTTP-Anfrage
    /// fuer den Reverse-Proxy-Betrieb unter einem URL-Unterpfad; leer bei Betrieb auf dem Domain-Root.
    /// Der Wert wird request-lokal per <see cref="AsyncLocal{T}"/> gefuehrt, damit sich parallele
    /// Anfragen oder mehrere Test-Serverinstanzen im selben Prozess nicht gegenseitig ueberschreiben.
    /// Er wird von allen server-gerenderten Links, Formular-Aktionen und Redirects als Praefix verwendet,
    /// da diese als literale, root-absolute Pfade gebaut werden und nicht automatisch von
    /// <see cref="Microsoft.AspNetCore.Builder.UsePathBaseExtensions.UsePathBase"/> erfasst werden.</summary>
    internal static string BasePath => CurrentBasePath.Value ?? string.Empty;

    /// <summary>Setzt den PathBase-Praefix fuer den aktuellen asynchronen Kontext bis zur
    /// Entsorgung des Rueckgabewerts.</summary>
    /// <param name="basePath">Der effektive PathBase-Praefix der aktuellen Anfrage.</param>
    /// <returns>Eine Kontextsicherung, die beim Entsorgen den vorherigen Wert wiederherstellt.</returns>
    internal static IDisposable UseBasePath(string? basePath)
    {
        var previous = CurrentBasePath.Value;
        CurrentBasePath.Value = string.IsNullOrWhiteSpace(basePath) ? null : basePath;
        return new RestoreBasePathScope(previous);
    }

    private sealed class RestoreBasePathScope(string? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            CurrentBasePath.Value = previous;
            _disposed = true;
        }
    }

    /// <summary>Theme-Variablen beider Farbschemata als CSS Custom Properties:
    /// Light-Palette („Precision Operations", Primary <c>#2563EB</c>) als
    /// <c>:root</c>-Default, Dark-Palette bei explizitem
    /// <c>data-theme="dark"</c> sowie bei <c>data-theme="auto"</c> über die
    /// <c>prefers-color-scheme</c>-Media-Query (<c>:not([data-theme="light"])</c>,
    /// damit explizites Light auch bei dunkler Systemeinstellung gewinnt).
    /// Wird von <see cref="BeginPage"/> und <c>StatusPageComposer</c> eingebettet.</summary>
    internal const string ThemeCss = """
:root {
  color-scheme: light;
  --bg: #f8f9ff; --fg: #0b1c30; --surface: #fff;
  --surface-low: #eff4ff; --surface-mid: #e5eeff; --surface-high: #dce9ff; --surface-highest: #d3e4fe;
  --border: #c3c6d7; --border-input: #9aa0b4; --border-row: #e5eeff;
  --label: #0b1c30; --muted: #434655; --muted-faint: #737686;
  --accent: #2563eb; --accent-hover: #004ac6; --accent-soft-bg: #dbe1ff; --accent-soft-fg: #003ea8;
  --button-fg: #fff;
  --danger: #ba1a1a; --danger-strong: #ba1a1a; --danger-strong-hover: #93000a; --danger-border: #ff897d;
  --ok-bg: #c7ffca; --ok-fg: #005320; --ok-border: #62df7d55;
  --err-bg: #ffdad6; --err-fg: #93000a; --err-border: #ff897d55;
  --warn-bg: #fdf0c8; --warn-fg: #6b4a02; --warn-border: #e6b93d55; --warn-strong: #d19a00;
  --pause-bg: #d3e4fe; --pause-fg: #434655;
  --hover: #eff4ff; --shadow: rgba(11,28,48,.14);
  --badge-online-bg: #c7ffca; --badge-online-fg: #005320; --badge-online-dot: #007f36;
  --badge-offline-bg: #ffdad6; --badge-offline-fg: #93000a; --badge-offline-dot: #ba1a1a;
  --badge-stale-bg: #dae2fd; --badge-stale-fg: #5c647a; --badge-stale-dot: #565e74;
  --src-fg: #fff; --src-app: #2563eb; --src-gh: #006329;
  --pill-run-bg: #dbe1ff; --pill-run-fg: #003ea8;
  --chip-ref-bg: #dce9ff; --chip-ref-fg: #004ac6;
  --chip-type-bg: #dce9ff; --chip-type-fg: #434655;
  --chip-wait-bg: #dae2fd; --chip-wait-fg: #5c647a;
  --role-admin-bg: #2563eb; --role-admin-fg: #fff;
  --role-watcher-bg: #dae2fd; --role-watcher-fg: #5c647a;
}
:root[data-theme="dark"] {
""" + DarkThemeVars + """
}
@media (prefers-color-scheme: dark) {
  :root:not([data-theme="light"]) {
""" + DarkThemeVars + """
  }
}
""";

    /// <summary>Deklarationsblock der Dark-Palette — in <see cref="ThemeCss"/> sowohl unter
    /// <c>:root[data-theme="dark"]</c> als auch innerhalb der
    /// <c>@media (prefers-color-scheme: dark)</c>-Regel eingesetzt, damit die Palette
    /// nur an einer Stelle gepflegt wird.</summary>
    private const string DarkThemeVars = """
  color-scheme: dark;
  --bg: #0b1220; --fg: #e2e9f8; --surface: #141d2f;
  --surface-low: #182338; --surface-mid: #1d2a44; --surface-high: #233150; --surface-highest: #29395c;
  --border: #33405c; --border-input: #495672; --border-row: #222d44;
  --label: #e2e9f8; --muted: #a3adc4; --muted-faint: #75809a;
  --accent: #8faaff; --accent-hover: #b4c5ff; --accent-soft-bg: #1d3465; --accent-soft-fg: #b4c5ff;
  --button-fg: #0b1c30;
  --danger: #ff897d; --danger-strong: #ff897d; --danger-strong-hover: #ffb4ab; --danger-border: #ff897d66;
  --ok-bg: #0b3d22; --ok-fg: #7ffc97; --ok-border: #62df7d44;
  --err-bg: #5c1512; --err-fg: #ffb4ab; --err-border: #ff897d44;
  --warn-bg: #43320a; --warn-fg: #f0cd70; --warn-border: #e6b93d44; --warn-strong: #f0cd70;
  --pause-bg: #29395c; --pause-fg: #a3adc4;
  --hover: #1d2a44; --shadow: rgba(0,0,0,.5);
  --badge-online-bg: #0b3d22; --badge-online-fg: #7ffc97; --badge-online-dot: #62df7d;
  --badge-offline-bg: #5c1512; --badge-offline-fg: #ffb4ab; --badge-offline-dot: #ff897d;
  --badge-stale-bg: #3f465c; --badge-stale-fg: #c2cbe4; --badge-stale-dot: #bec6e0;
  --src-fg: #fff; --src-app: #2563eb; --src-gh: #2f9e5f;
  --pill-run-bg: #1d3465; --pill-run-fg: #b4c5ff;
  --chip-ref-bg: #1d3465; --chip-ref-fg: #b4c5ff;
  --chip-type-bg: #29395c; --chip-type-fg: #a3adc4;
  --chip-wait-bg: #3f465c; --chip-wait-fg: #c2cbe4;
  --role-admin-bg: #2563eb; --role-admin-fg: #fff;
  --role-watcher-bg: #3f465c; --role-watcher-fg: #c2cbe4;
""";

    /// <summary>Gerüst-CSS der Shell: fixe Kopfzeile (Signet, Navigation mit
    /// Administration-Gruppe, Benutzer-Kontext mit Rollen-Chip und
    /// Abmelden-Formular), Seitenkopf (<c>.page-head</c>) und Fußzeile
    /// (<c>.page-foot</c>). Separat gehalten, damit auch
    /// <c>StatusPageComposer</c> es einbetten kann.</summary>
    internal const string NavCss = """
header.shell { position: sticky; top: 0; z-index: 40; background: var(--surface);
  border-bottom: 1px solid var(--border); }
.shell-bar { max-width: 1120px; margin: 0 auto; padding: 9px 20px;
  display: flex; align-items: center; gap: 18px; flex-wrap: wrap; }
a.signet { display: inline-flex; align-items: center; gap: 9px; color: var(--fg); }
.signet-mark { width: 28px; height: 28px; border-radius: 8px; background: var(--accent);
  color: var(--button-fg); display: inline-flex; align-items: center; justify-content: center; }
.signet-mark svg { width: 17px; height: 17px; display: block; }
.signet-name { font-size: 14.5px; font-weight: 600; letter-spacing: -.01em; }
nav.shell-nav { display: flex; align-items: center; gap: 2px; flex-wrap: wrap; }
nav.shell-nav a.nav-link { color: var(--muted); font-size: 13.5px; font-weight: 500;
  padding: 5px 10px; border-radius: 7px; }
nav.shell-nav a.nav-link:hover { background: var(--hover); color: var(--fg); }
.nav-group { position: relative; display: inline-flex; }
.nav-group-menu { display: none; position: absolute; top: 100%; left: 0; z-index: 50;
  flex-direction: column; min-width: 170px; padding: 4px; background: var(--surface);
  border: 1px solid var(--border); border-radius: 9px; box-shadow: 0 8px 20px var(--shadow); }
.nav-group:hover .nav-group-menu, .nav-group:focus-within .nav-group-menu { display: flex; }
.nav-group-menu a { display: block; padding: 6px 12px; border-radius: 6px;
  color: var(--muted); font-size: 13px; }
.nav-group-menu a:hover { background: var(--hover); color: var(--fg); }
.shell-user { margin-left: auto; display: flex; align-items: center; gap: 10px; }
.shell-user .user-name { font-size: 13px; font-weight: 500; color: var(--fg); }
/* inline-block + overflow-wrap normal: der Chip bricht nicht mitten im Wort
   um (td setzt overflow-wrap:anywhere, das in den Chip hinein vererbt wuerde).
   nowrap bleibt fuer den Mobil-Umbruch weiterhin verboten. */
.role-chip { font-size: 10.5px; font-weight: 700; text-transform: uppercase;
  letter-spacing: .05em; padding: 2px 8px; border-radius: 5px;
  display: inline-block; overflow-wrap: normal; }
.role-chip.admin { background: var(--role-admin-bg); color: var(--role-admin-fg); }
.role-chip.watcher { background: var(--role-watcher-bg); color: var(--role-watcher-fg); }
form.nav-logout { display: inline; }
form.nav-logout button { background: none; border: 1px solid var(--border-input);
  border-radius: 7px; color: var(--muted); font-size: 12.5px; padding: 4px 11px; cursor: pointer; }
form.nav-logout button:hover { background: var(--err-bg); color: var(--err-fg);
  border-color: var(--danger-border); }
.page-head { margin: 20px 0 4px; }
.page-head .crumb { font-size: 12px; color: var(--muted-faint); margin-bottom: 5px; }
.page-head .title-row { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; }
.page-head h1 { font-size: 22px; font-weight: 600; letter-spacing: -.01em; }
footer.page-foot { margin-top: 34px; font-size: 11.5px; color: var(--muted-faint);
  display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
footer.page-foot a.reload { color: var(--muted); font-weight: 600; }
footer.page-foot a.reload:hover { color: var(--accent); }
""";

    private const string Css = """
* { box-sizing: border-box; margin: 0; }
body { font-family: "Segoe UI", system-ui, sans-serif; background: var(--bg); color: var(--fg); }
.page { max-width: 1080px; margin: 0 auto; padding: 4px 20px 60px; }
section { background: var(--surface); border: 1px solid var(--border); border-radius: 10px;
  padding: 16px 20px; margin-bottom: 16px; margin-top: 16px; }
section h1, section h2 { font-size: 17px; font-weight: 600; margin-bottom: 10px; }
section h3 { font-size: 13px; font-weight: 600; margin-bottom: 6px; }
.muted { color: var(--muted); font-size: 13px; margin-bottom: 12px; }
.msg { background: var(--ok-bg); border: 1px solid var(--ok-border); color: var(--ok-fg);
  font-size: 13px; border-radius: 8px; padding: 8px 14px; margin-bottom: 14px; }
.msg.err { background: var(--err-bg); border-color: var(--err-border); color: var(--err-fg); }
.msg.info { background: var(--accent-soft-bg); border-color: var(--accent); color: var(--accent-soft-fg); }
.msg.warn { background: var(--warn-bg); border-color: var(--warn-border); color: var(--warn-fg); }
form label { display: block; font-size: 13px; font-weight: 600; color: var(--label); margin-bottom: 10px; }
form input[type="text"], form input[type="password"], form input[type="number"],
form input[type="time"], form select {
  display: block; width: 100%; max-width: 380px; margin-top: 4px; padding: 7px 10px;
  font-size: 14px; border: 1px solid var(--border-input); border-radius: 6px;
  background: var(--surface); color: var(--fg); }
form button { background: var(--accent); border: 0; border-radius: 6px; color: var(--button-fg);
  font-size: 13.5px; font-weight: 600; padding: 8px 16px; cursor: pointer; }
form button:hover { background: var(--accent-hover); }
form button[disabled] { background: var(--muted-faint); cursor: not-allowed; }
form.inline { display: inline; }
form.inline button { font-size: 12px; padding: 4px 10px; margin: 2px 4px 2px 0; }
a.action-link { display: inline-block; font-size: 12px; font-weight: 600;
  padding: 4px 10px; margin: 2px 4px 2px 0; background: var(--surface);
  border: 1px solid var(--border-input); border-radius: 6px; color: var(--label); }
a.action-link:hover { background: var(--hover); }
a.action-link.danger { color: var(--danger); border-color: var(--danger-border); }
a.action-link.danger:hover { background: var(--err-bg); }
form button.danger { background: var(--danger-strong); }
form button.danger:hover { background: var(--danger-strong-hover); }
table { width: 100%; border-collapse: collapse; font-size: 13.5px; }
td, th { text-align: left; padding: 7px 8px; border-top: 1px solid var(--border-row); overflow-wrap: anywhere; }
tr:first-child th { border-top: 0; }
.pill { display: inline-block; font-size: 11px; font-weight: 600; padding: 1px 8px; border-radius: 999px; }
.pill.done { background: var(--ok-bg); color: var(--ok-fg); }
.pill.err { background: var(--err-bg); color: var(--err-fg); }
.pill.pause { background: var(--pause-bg); color: var(--pause-fg); }
.pill.wait { background: var(--warn-bg); color: var(--warn-fg); }
.chip { display: inline-block; font-size: 11px; font-weight: 600; padding: 1px 8px; border-radius: 5px; }
.chip.ref { background: var(--chip-ref-bg); color: var(--chip-ref-fg); }
.chip.type { background: var(--chip-type-bg); color: var(--chip-type-fg); }
.chip.ok { background: var(--ok-bg); color: var(--ok-fg); }
.chip.err { background: var(--err-bg); color: var(--err-fg); }
.chip.wait { background: var(--chip-wait-bg); color: var(--chip-wait-fg); }
a { color: var(--accent); text-decoration: none; }
/* Aktionsrelevante Inline-Links sind unabhaengig von der Farbe als interaktiv erkennbar
   (Dark Theme: Linkblau vs. Text hat nur ca. 1,8:1 Kontrast). Dezente Unterstreichung
   fuer Links in Fliesstext sowie die Statistik-/Kontextlinks der Statistikseite. */
p a:not(.action-link):not(.btn), a.ext-link, a.stat-link { text-decoration: underline; text-underline-offset: 2px; }
.token-once { background: var(--warn-bg); border: 1px solid var(--warn-border); color: var(--warn-fg);
  border-radius: 8px; padding: 12px 16px; margin-bottom: 16px; font-size: 13px; }
.token-once code { display: block; background: var(--surface); border: 1px dashed var(--warn-strong);
  border-radius: 6px; padding: 8px 10px; margin-top: 8px; font-size: 14px;
  color: var(--fg); overflow-wrap: anywhere; }
.empty { color: var(--muted); font-size: 13px; padding: 10px 4px; }
/* Zentrierte Auth-/Fehlerseiten: Brand-Block über einer schmalen Karte
   (anonyme Seiten Login/Registrierung) bzw. zentrierte Fehler-Karte. */
.auth-wrap { max-width: 460px; margin: 0 auto; padding-top: 46px; }
.brand { text-align: center; margin-bottom: 18px; }
.brand .signet-mark { width: 44px; height: 44px; border-radius: 11px; }
.brand .signet-mark svg { width: 25px; height: 25px; }
.brand-title { font-size: 19px; font-weight: 700; letter-spacing: -.01em; margin-top: 10px; }
.brand-sub { font-size: 11px; font-weight: 600; color: var(--muted-faint);
  letter-spacing: .14em; text-transform: uppercase; margin-top: 4px; }
.brand-note { max-width: 340px; margin: 8px auto 0; font-size: 12.5px; color: var(--muted); }
.chip-tag { display: inline-block; font-size: 10.5px; font-weight: 700; letter-spacing: .07em;
  text-transform: uppercase; padding: 2px 9px; border-radius: 5px;
  background: var(--accent-soft-bg); color: var(--accent-soft-fg); }
section.auth-card { padding: 22px 24px; }
section.auth-card h1 { font-size: 19px; font-weight: 600; margin-bottom: 4px; }
.auth-card .card-sub { font-size: 13px; color: var(--muted); margin-bottom: 16px; }
.auth-card form input[type="text"], .auth-card form input[type="password"] { max-width: none; }
.auth-card form button[type="submit"] { width: 100%; padding: 10px 16px; margin-top: 6px; }
/* Hinweis-Block im Karteninneren (z. B. „Einmaliger Initialvorgang"). */
.note { background: var(--surface-low); border: 1px solid var(--border-row); border-radius: 8px;
  padding: 10px 14px; font-size: 12.5px; color: var(--muted); margin: 12px 0; }
.note strong { color: var(--fg); font-weight: 600; }
/* Zentrierte Fehler-/Statuskarte (403, abgelaufenes Formular). */
section.error-card { max-width: 640px; margin: 26px auto; text-align: center; padding: 30px 26px; }
.error-icon { width: 56px; height: 56px; margin: 0 auto 14px; border-radius: 14px;
  background: var(--err-bg); border: 1px solid var(--err-border); color: var(--err-fg);
  display: flex; align-items: center; justify-content: center; }
.error-icon svg { width: 28px; height: 28px; }
.error-card h1 { font-size: 21px; font-weight: 700; font-family: Consolas, monospace; margin-bottom: 10px; }
.error-card h1 .err-num { color: var(--danger); }
.error-card p { font-size: 13.5px; color: var(--muted); max-width: 470px; margin: 0 auto 12px; }
.error-card .note { text-align: left; }
/* Sicherheitsdiagnose-Block (Zugriff verweigert). */
.diag { text-align: left; background: var(--surface-low); border: 1px solid var(--border-row);
  border-radius: 8px; padding: 12px 14px; margin: 14px 0 18px; }
.diag-head { display: flex; justify-content: space-between; gap: 10px; font-size: 11px; font-weight: 700;
  text-transform: uppercase; letter-spacing: .05em; color: var(--muted);
  border-bottom: 1px solid var(--border-row); padding-bottom: 7px; margin-bottom: 8px; }
.diag-head .diag-ref { color: var(--muted-faint); font-weight: 500; }
.diag-row { display: flex; justify-content: space-between; align-items: center; gap: 10px;
  padding: 3px 0; font-size: 12.5px; flex-wrap: wrap; }
.diag-row .diag-label { color: var(--muted-faint); }
.diag-row .diag-value { font-weight: 600; }
.diag-pill { font-size: 11px; font-weight: 600; padding: 1px 8px; border-radius: 5px;
  background: var(--accent-soft-bg); color: var(--accent-soft-fg); }
/* Aktions-Zeile auf Fehler-/Erklärungskarten. */
.actions { display: flex; gap: 10px; justify-content: center; flex-wrap: wrap; margin-top: 8px; }
a.btn { display: inline-block; font-size: 13px; font-weight: 600; padding: 8px 18px;
  border-radius: 7px; background: var(--accent); color: var(--button-fg); }
a.btn:hover { background: var(--accent-hover); }
a.btn.secondary { background: var(--surface-high); color: var(--fg); border: 1px solid var(--border-input); }
a.btn.secondary:hover { background: var(--hover); }
/* Key-Value-Gitter für Karteninhalte (z. B. Kontoinformation). */
.kv-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 8px;
  background: var(--surface-low); border-radius: 8px; padding: 10px 12px; }
.kv { display: flex; flex-direction: column; gap: 3px; }
.kv-label { font-size: 11px; color: var(--muted); text-transform: uppercase; letter-spacing: .03em; }
.kv-value { font-size: 13.5px; font-weight: 500; }
/* Optionskarten (radio-gesteuert, JS-frei) — z. B. Farbschema-Auswahl im Profil.
   Die Auswahl ist über das native Radio sichtbar; :has(:checked) hebt die Karte
   zusaetzlich hervor (Progressive Enhancement, kein JS). */
.opt-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
  gap: 12px; margin: 4px 0 14px; }
form label.opt-card { border: 1px solid var(--border); border-radius: 9px; padding: 12px 14px;
  background: var(--surface-low); cursor: pointer; font-weight: 500; margin-bottom: 0; }
form label.opt-card:hover { background: var(--surface-mid); }
label.opt-card .opt-head { display: flex; align-items: center; gap: 8px; margin-bottom: 4px; }
label.opt-card input[type="radio"] { accent-color: var(--accent); width: 15px; height: 15px; margin: 0; }
label.opt-card .opt-name { font-size: 13.5px; font-weight: 600; }
label.opt-card .opt-desc { display: block; font-size: 12px; font-weight: 400; color: var(--muted); }
form label.opt-card:has(input[type="radio"]:checked) { border-color: var(--accent);
  background: var(--accent-soft-bg); }
/* Untertitel unter dem Seitentitel (Kurzbeschreibung der Ansicht). */
.page-sub { font-size: 13px; color: var(--muted); margin-top: 4px; max-width: 640px; }
/* Kennzahlen-Zeile (Zähler-Chips, z. B. registriert/aktiv/gesperrt). */
.counts { display: flex; gap: 10px; flex-wrap: wrap; margin: 14px 0 18px; }
.count-chip { background: var(--surface-low); border: 1px solid var(--border-row);
  border-radius: 8px; padding: 8px 14px; min-width: 104px; }
.count-chip .count-num { font-size: 20px; font-weight: 700; letter-spacing: -.01em; }
.count-chip .count-label { font-size: 11px; color: var(--muted); text-transform: uppercase;
  letter-spacing: .04em; margin-top: 2px; }
/* Karten-Kopf mit rechtsbündigem Element (z. B. Status-Pill neben dem Titel). */
.card-head { display: flex; align-items: center; justify-content: space-between;
  gap: 10px; margin-bottom: 10px; flex-wrap: wrap; }
.card-head h2 { margin-bottom: 0; }
/* Pflichtbestätigungs-Checkbox (unwiderrufliche Aktionen). */
form label.check { display: flex; gap: 8px; align-items: flex-start; font-weight: 400;
  font-size: 13px; color: var(--fg); margin: 10px 0 14px; }
form label.check input[type="checkbox"] { margin-top: 2px; accent-color: var(--accent);
  width: 15px; height: 15px; flex-shrink: 0; }
.danger-card label.check input[type="checkbox"] { accent-color: var(--danger-strong); }
/* Zentrierte Bestätigungskarte für destruktive Aktionen (Löschen/Widerrufen):
   rotes Kopfband, Profil-/Metadaten-Gitter, Konsequenz-Callout. */
section.danger-card { max-width: 640px; margin: 26px auto; padding: 0 0 24px; overflow: hidden; }
.danger-band { height: 4px; background: var(--danger-strong); }
.danger-inner { padding: 20px 26px 0; }
.danger-icon { width: 52px; height: 52px; margin: 0 auto 12px; border-radius: 14px;
  background: var(--err-bg); border: 1px solid var(--err-border); color: var(--err-fg);
  display: flex; align-items: center; justify-content: center;
  font-size: 24px; font-weight: 700; }
.danger-card h1 { font-size: 19px; font-weight: 600; text-align: center; margin-bottom: 14px; }
.danger-card .consequence { background: var(--err-bg); border: 1px solid var(--err-border);
  color: var(--err-fg); border-radius: 8px; padding: 10px 14px; font-size: 13px; margin: 14px 0; }
.danger-card .consequence strong { display: block; margin-bottom: 3px; }
.danger-card .actions { justify-content: flex-start; }
.danger-card .alt-strip { display: flex; align-items: center; justify-content: space-between;
  gap: 12px; flex-wrap: wrap; margin-top: 18px; padding-top: 14px;
  border-top: 1px solid var(--border-row); font-size: 13px; color: var(--muted); }
.danger-card .alt-strip form { margin: 0; }
.danger-card .alt-strip button { font-size: 12.5px; padding: 6px 12px; }
/* Warnkarte (z. B. verwaiste Update-Sperre). */
.warn-card { background: var(--warn-bg); border: 1px solid var(--warn-border);
  color: var(--warn-fg); border-radius: 8px; padding: 10px 14px; font-size: 13px;
  margin: 14px 0; display: flex; align-items: center; justify-content: space-between;
  gap: 12px; flex-wrap: wrap; }
.warn-card form { margin: 0; }
.warn-card form button { font-size: 12.5px; padding: 6px 12px; }
/* Zentrierte Ergebnis-/Statuskarte (Update-Installation läuft). */
section.status-card { max-width: 640px; margin: 26px auto; text-align: center; padding: 30px 26px; }
.status-card h1 { font-size: 21px; font-weight: 600; margin-bottom: 10px; }
.status-card p { font-size: 13.5px; color: var(--muted); max-width: 470px; margin: 0 auto 12px; }
.done-icon { width: 56px; height: 56px; margin: 0 auto 14px; border-radius: 14px;
  background: var(--ok-bg); border: 1px solid var(--ok-border); color: var(--ok-fg);
  display: flex; align-items: center; justify-content: center;
  font-size: 26px; font-weight: 700; }
/* Zweispalten-Raster für geführte Leer-Zustände (Erklärkarte + Formular). */
.duo { display: grid; grid-template-columns: 1.15fr .85fr; gap: 16px; align-items: start;
  margin: 16px 0; }
.duo section { margin: 0; }
@media (max-width: 820px) { .duo { grid-template-columns: 1fr; } }
ul.tips { margin: 8px 0 0; padding-left: 18px; font-size: 13px; color: var(--muted); }
ul.tips li { margin-bottom: 6px; }
""";

    /// <summary>Beginnt ein HTML-Dokument (Doctype, Head, CSS, Shell-Kopfzeile,
    /// öffnender Seiten-Container).</summary>
    /// <param name="sb">Der Ausgabepuffer.</param>
    /// <param name="title">Der Seitentitel.</param>
    /// <param name="theme">Das wirksame Farbschema — landet als <c>data-theme</c>-Attribut
    /// am <c>&lt;html&gt;</c>-Tag; <see cref="ThemePreference.Auto"/> überlässt die Wahl
    /// der <c>prefers-color-scheme</c>-Media-Query (anonyme Seiten).</param>
    /// <param name="user">Der Benutzerkontext für Navigation und Benutzer-Block;
    /// <c>null</c> rendert die anonyme Variante der Kopfzeile (nur Signet).</param>
    /// <param name="metaRefreshSeconds">Optionales Meta-Refresh-Intervall in Sekunden
    /// (JavaScript-freies automatisches Nachladen); <c>null</c> erzeugt keinen Refresh.</param>
    /// <param name="metaRefreshUrl">Optionales explizites Ziel des Meta-Refreshs. Ohne Angabe
    /// lädt der Browser die aktuelle URL inklusive Query erneut; mit Angabe kann eine Seite
    /// gezielt auf ihre kanonische, einmalparameterfreie Adresse zurückkehren.</param>
    public static void BeginPage(StringBuilder sb, string title,
        ThemePreference theme = ThemePreference.Auto, PageUserContext? user = null,
        int? metaRefreshSeconds = null, string? metaRefreshUrl = null)
    {
        sb.Append("<!doctype html><html lang=\"de\" data-theme=\"").Append(ThemeName(theme)).Append("\">");
        sb.Append("<head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        if (metaRefreshSeconds is { } refreshSeconds && refreshSeconds > 0)
        {
            sb.Append("<meta http-equiv=\"refresh\" content=\"").Append(refreshSeconds);
            if (!string.IsNullOrWhiteSpace(metaRefreshUrl))
            {
                sb.Append("; url=").Append(E(metaRefreshUrl));
            }

            sb.Append("\">");
        }

        sb.Append("<title>").Append(E(title)).Append("</title><style>");
        sb.Append(ThemeCss).Append(Css).Append(NavCss);
        sb.Append("</style></head><body>");
        AppendShellHeader(sb, user);
        sb.Append("<div class=\"page\">");
    }

    /// <summary>Liefert den <c>data-theme</c>-Attributwert einer Theme-Einstellung
    /// (<c>auto</c>/<c>light</c>/<c>dark</c>).</summary>
    internal static string ThemeName(ThemePreference theme)
        => theme switch
        {
            ThemePreference.Light => "light",
            ThemePreference.Dark => "dark",
            _ => "auto",
        };

    /// <summary>Rendert die fixe Shell-Kopfzeile: Produkt-Signet
    /// „Softwareschmiede Status", bei angemeldetem <paramref name="user"/> zusätzlich
    /// die Navigation (Status, Profil, Administration-Gruppe nur für
    /// <c>Administration</c>) und den Benutzer-Block (Anzeigename, Rollen-Chip,
    /// Abmelden-POST-Formular mit Antiforgery-Feld). Anonyme Seiten erhalten
    /// nur das Signet.</summary>
    public static void AppendShellHeader(StringBuilder sb, PageUserContext? user)
    {
        sb.Append("<header class=\"shell\"><div class=\"shell-bar\">");
        sb.Append("<a class=\"signet\" href=\"").Append(BasePath).Append("/\">");
        AppendSignetMark(sb);
        sb.Append("<span class=\"signet-name\">Softwareschmiede Status</span></a>");
        if (user is null)
        {
            sb.Append("</div></header>");
            return;
        }

        sb.Append("<nav class=\"shell-nav\" aria-label=\"Seitennavigation\">");
        sb.Append("<a class=\"nav-link\" href=\"").Append(BasePath).Append("/\">Status</a>");
        sb.Append("<a class=\"nav-link\" href=\"").Append(BasePath).Append("/profile\">Profil</a>");
        if (user.IsAdmin)
        {
            // CSS-only-Dropdown: :hover/:focus-within öffnet das Menü; der Label-Link
            // führt ohne JS direkt in die Benutzerverwaltung.
            sb.Append("<div class=\"nav-group\"><a class=\"nav-link nav-group-label\" href=\"")
                .Append(BasePath).Append("/admin/users\">Administration</a>");
            sb.Append("<span class=\"nav-group-menu\">");
            sb.Append("<a href=\"").Append(BasePath).Append("/admin/users\">Benutzer</a>");
            sb.Append("<a href=\"").Append(BasePath).Append("/admin/tokens\">Tokens</a>");
            sb.Append("<a href=\"").Append(BasePath).Append("/admin/events/errors\">Ereignis-Fehler</a>");
            sb.Append("<a href=\"").Append(BasePath).Append("/admin/settings\">Einstellungen</a>");
            sb.Append("</span></div>");
        }

        sb.Append("</nav><div class=\"shell-user\">");
        sb.Append("<span class=\"user-name\">").Append(E(user.UserName)).Append("</span>");
        AppendRoleChip(sb, user.IsAdmin);
        sb.Append("<form class=\"nav-logout\" method=\"post\" action=\"").Append(BasePath).Append("/logout\">");
        AppendHiddenToken(sb, user.AntiforgeryFieldName, user.AntiforgeryToken);
        sb.Append("<button type=\"submit\">Abmelden</button></form>");
        sb.Append("</div></div></header>");
    }

    /// <summary>Rendert das Produkt-Signet (Inline-SVG-Markenzeichen) — in der
    /// Shell-Kopfzeile verlinkt, auf anonymen Seiten zusätzlich als großes
    /// Brand-Element über der Karte (<c>.brand</c>).</summary>
    /// <param name="sb">Der Ausgabepuffer.</param>
    internal static void AppendSignetMark(StringBuilder sb)
    {
        sb.Append("<span class=\"signet-mark\" aria-hidden=\"true\"><svg viewBox=\"0 0 16 16\" fill=\"none\">");
        sb.Append("<rect x=\"1.5\" y=\"2.4\" width=\"13\" height=\"4.8\" rx=\"1.2\" stroke=\"currentColor\"/>");
        sb.Append("<rect x=\"1.5\" y=\"8.8\" width=\"13\" height=\"4.8\" rx=\"1.2\" stroke=\"currentColor\"/>");
        sb.Append("<circle cx=\"4.4\" cy=\"4.8\" r=\".95\" fill=\"currentColor\"/>");
        sb.Append("<circle cx=\"4.4\" cy=\"11.2\" r=\".95\" fill=\"currentColor\"/>");
        sb.Append("</svg></span>");
    }

    /// <summary>Rendert das Rollen-Badge der Berechtigungsstufe
    /// (<c>.role-chip.admin</c> bzw. <c>.role-chip.watcher</c>) mit deutschem
    /// Anzeigenamen — in Shell-Kopfzeile, Profil und Diagnose-Karte.</summary>
    /// <param name="sb">Der Ausgabepuffer.</param>
    /// <param name="isAdmin">Ob die Stufe <c>Administration</c> angezeigt wird.</param>
    internal static void AppendRoleChip(StringBuilder sb, bool isAdmin)
        => sb.Append(isAdmin
            ? "<span class=\"role-chip admin\">" + E(StatusRoles.DisplayName(StatusRoles.Administration)) + "</span>"
            : "<span class=\"role-chip watcher\">" + E(StatusRoles.DisplayName(StatusRoles.Ueberwacher)) + "</span>");

    /// <summary>Rendert den Seitenkopf im Inhaltsbereich: optionale
    /// Kontext-/Breadcrumb-Zeile (<paramref name="context"/>, z. B.
    /// „Administration / Benutzerverwaltung") und die Seiten-Überschrift.</summary>
    public static void AppendPageHead(StringBuilder sb, string title, string? context = null)
    {
        sb.Append("<div class=\"page-head\">");
        if (!string.IsNullOrEmpty(context))
            sb.Append("<div class=\"crumb\">").Append(E(context)).Append("</div>");
        sb.Append("<h1>").Append(E(title)).Append("</h1></div>");
    }

    /// <summary>Rendert eine Status-/Fehlermeldung, falls vorhanden.</summary>
    public static void AppendMessage(StringBuilder sb, string? message, bool isError = false)
    {
        if (!string.IsNullOrEmpty(message))
        {
            sb.Append("<div class=\"msg").Append(isError ? " err" : string.Empty)
                .Append("\">").Append(E(message)).Append("</div>");
        }
    }

    /// <summary>Rendert eine Statusmeldung mit semantischer Gestaltung.</summary>
    /// <param name="sb">Der Ausgabepuffer.</param>
    /// <param name="message">Die Meldung.</param>
    /// <param name="severity">Die Semantik (<c>success</c>, <c>info</c>, <c>warning</c> oder <c>error</c>).</param>
    public static void AppendSemanticMessage(StringBuilder sb, string? message, string? severity)
    {
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        var cssClass = severity switch
        {
            "error" => " err",
            "info" => " info",
            "warning" => " warn",
            _ => string.Empty,
        };
        sb.Append("<div class=\"msg").Append(cssClass)
            .Append("\">").Append(E(message)).Append("</div>");
    }

    /// <summary>Rendert das Antiforgery-Hidden-Feld für ein Formular.</summary>
    public static void AppendHiddenToken(StringBuilder sb, string fieldName, string token)
        => sb.Append("<input type=\"hidden\" name=\"").Append(E(fieldName))
            .Append("\" value=\"").Append(E(token)).Append("\">");

    /// <summary>Schließt den Seiten-Container inkl. Fußzeile (Produkthinweis
    /// und Reload-Link) und Dokument.</summary>
    public static void EndPage(StringBuilder sb)
        => sb.Append("<footer class=\"page-foot\"><span>softwareschmiede-status · server-gerendert</span>")
            .Append("<a class=\"reload\" href=\"\">Seite neu laden</a></footer>")
            .Append("</div></body></html>");

    /// <summary>HTML-encodiert einen Text.</summary>
    public static string E(string? value)
        => WebUtility.HtmlEncode(value ?? string.Empty);
}
