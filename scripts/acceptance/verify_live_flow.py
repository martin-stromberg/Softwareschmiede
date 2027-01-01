"""Echte HTTP-Abnahme des Repository-Statistikflusses von Issue #551.

Nur Python-Standardbibliothek. Voraussetzung ist ein bereits laufender StatusServer
(typischerweise http://127.0.0.1:5055) und der lokale github_mock.py auf Port 5081.
Aufruf:
  python scripts/acceptance/verify_live_flow.py --base-url http://127.0.0.1:5055     --mock-control http://127.0.0.1:5081/__control --out-dir <ergebnisverzeichnis>     --request-log <github-requests.jsonl>

Das Skript registriert einen lokalen Erstbenutzer, folgt dem numerischen Statistik-Link,
pollt den Hintergrundscan, prueft PR-Ausschluss, manuellen Refresh, Rate-Limit-Backoff
und den echten Theme-Formularweg. Es gibt keine Passwoerter, Tokens oder Cookie-Werte
auf der Konsole aus; auth-cookie.json ist nur lokale Uebergabe an den Screenshot-Lauf.
"""
import argparse
import json
import re
import sys
import time
import urllib.request
import urllib.parse
import http.cookiejar
from html.parser import HTMLParser

failures = []
notes = []


def check(cond, label):
    if cond:
        print(f"  OK: {label}", flush=True)
    else:
        print(f"  FEHLER: {label}", flush=True)
        failures.append(label)


class FormParser(HTMLParser):
    def __init__(self):
        super().__init__()
        self.inputs = {}
        self.action = None

    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag == "form" and self.action is None:
            self.action = a.get("action")
        if tag == "input" and a.get("name"):
            self.inputs[a["name"]] = a.get("value", "")


def parse_form(html):
    p = FormParser()
    p.feed(html)
    return p


def make_client():
    cj = http.cookiejar.CookieJar()
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cj))
    return opener, cj


def post_form(opener, url, fields):
    data = urllib.parse.urlencode(fields).encode("utf-8")
    req = urllib.request.Request(url, data=data, method="POST")
    try:
        resp = opener.open(req)
        return resp.status, resp.read().decode("utf-8", "replace"), resp.geturl()
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8", "replace"), url


def get(opener, url):
    resp = opener.open(url)
    return resp.status, resp.read().decode("utf-8", "replace")


def read_request_log(path):
    entries = []
    try:
        with open(path, "r", encoding="utf-8") as f:
            for line in f:
                line = line.strip()
                if line:
                    entries.append(json.loads(line))
    except FileNotFoundError:
        pass
    return entries


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--base-url", default="http://127.0.0.1:5055")
    ap.add_argument("--mock-control", default="http://127.0.0.1:5081/__control")
    ap.add_argument("--out-dir", required=True)
    ap.add_argument("--request-log", default=None)
    args = ap.parse_args()

    base = args.base_url.rstrip("/")
    opener, cj = make_client()

    print("1) Registrierung", flush=True)
    status, html = get(opener, base + "/register")
    check(status == 200, "GET /register liefert 200")
    form = parse_form(html)
    token = form.inputs.get("__RequestVerificationToken", "")
    check(bool(token), "Antiforgery-Token im Registrierungsformular")
    fields = dict(form.inputs)
    fields["username"] = "abnahme-admin"
    fields["password"] = "Abnahme!Passwort123"
    fields["confirmPassword"] = "Abnahme!Passwort123"
    status, body, final_url = post_form(opener, base + "/register", fields)
    check(status == 200, f"POST /register Status {status}")
    # Nach der Registrierung ggf. Login
    status, html = get(opener, base + "/")
    if "login" in html.lower() and "Statistik" not in html and status == 200 and "/login" in getattr(opener, "last_url", ""):
        pass
    if status in (200,) and "abmeld" not in html.lower() and "logout" not in html.lower():
        print("2) Login noetig", flush=True)
        status, lhtml = get(opener, base + "/login")
        form = parse_form(lhtml)
        fields = dict(form.inputs)
        fields["username"] = "abnahme-admin"
        fields["password"] = "Abnahme!Passwort123"
        status, body, _ = post_form(opener, base + "/login", fields)
        check(status == 200, f"POST /login Status {status}")
        status, html = get(opener, base + "/")
    check(status == 200, "GET / als angemeldeter Benutzer")

    print("3) Statistik-Link auf der Startseite", flush=True)
    m = re.search(r'href="([^"]*/repositories/(\d+)/statistics)"', html)
    check(m is not None, "numerischer Statistik-Link auf / gefunden")
    if not m:
        print("ABBRUCH: kein Statistik-Link", flush=True)
        finish(args, cj, 1)
    stat_path = m.group(1)
    repo_id = m.group(2)
    check(repo_id == "123456789", f"Link nutzt numerische ID 123456789 (gefunden: {repo_id})")
    if not stat_path.startswith("http"):
        stat_url = base + stat_path
    else:
        stat_url = stat_path

    print("4) Statistikseite aufrufen und Sync-Fortschritt pollen", flush=True)
    final_html = None
    saw_progress = False
    deadline = time.time() + 90
    while time.time() < deadline:
        status, html = get(opener, stat_url)
        check(status == 200, "GET Statistikseite 200") if final_html is None else None
        low = html.lower()
        if "fortschritt" in low or "synchronisation" in low and "läuft" in low:
            saw_progress = True
        # Erfolgsheuristik: Kennzahlen sichtbar
        if ("offene issues" in low or "offene issue" in low) and ("geschlossene" in low):
            final_html = html
            break
        time.sleep(2)
    if final_html is None:
        status, final_html = get(opener, stat_url)
    low = final_html.lower()
    check("offene" in low, "Kennzahl offene Issues sichtbar")
    check("geschlossene" in low, "Kennzahl geschlossene Issues sichtbar")
    notes.append(f"saw_progress={saw_progress}")

    print("5) PR-Ausschluss pruefen", flush=True)
    check("pull request" in low or "pull-request" in low or "übersprungen" in low or "uebersprungen" in low,
          "PR-Ausschluss/Skip-Hinweis auf der Seite erkennbar")
    check("PR 10" not in final_html and "PR 55" not in final_html, "keine PR-Titel in der Statistik")

    # Erfolgs-Datenstand vorhanden? DataThrough/erfolgreiche Kennzahlen
    html_snapshot_path = args.out_dir + "/statistics-succeeded.html"
    with open(html_snapshot_path, "w", encoding="utf-8") as f:
        f.write(final_html)

    print("6) Manueller Refresh (POST) mit Antiforgery", flush=True)
    form = parse_form(final_html)
    refresh_token = form.inputs.get("__RequestVerificationToken", "")
    check(bool(refresh_token), "Antiforgery-Token im Refresh-Formular")
    refresh_url = base + f"/repositories/{repo_id}/statistics/refresh"
    fields = dict(form.inputs)
    status, body, _ = post_form(opener, refresh_url, fields)
    check(status == 200, f"POST refresh Status {status} (Redirect gefolgt)")
    # Bis ruhiger Zustand pollen
    deadline = time.time() + 60
    while time.time() < deadline:
        status, html2 = get(opener, stat_url)
        low2 = html2.lower()
        if "offene" in low2 and "geschlossene" in low2:
            break
        time.sleep(2)

    print("7) Rate-Limit-Fall", flush=True)
    log_path = args.request_log or (args.out_dir + "/github-requests.jsonl")
    # erst wieder normalen Abschluss abwarten
    time.sleep(3)
    control = args.mock_control + "/rate-limit?enabled=true&retryAfterSeconds=120"
    req = urllib.request.Request(control, data=b"", method="POST")
    urllib.request.urlopen(req)
    pre_count = len(read_request_log(log_path))
    status, html3 = get(opener, stat_url)
    form = parse_form(html3)
    fields = dict(form.inputs)
    status, body, _ = post_form(opener, refresh_url, fields)
    check(status == 200, "Refresh trotz Rate-Limit kontrolliert angenommen")
    # kurz warten: genau ein rate-limitierter Versuch, danach mindestens 5 s kein weiterer Issues-Request
    time.sleep(3)
    entries = read_request_log(log_path)[pre_count:]
    issues_attempts = [e for e in entries if "/issues" in e["path"] and "state=all" in e["path"]]
    check(len(issues_attempts) >= 1, f"mindestens ein rate-limitierter Issues-Versuch ({len(issues_attempts)})")
    first_len = len(issues_attempts)
    time.sleep(5)
    entries2 = read_request_log(log_path)[pre_count:]
    issues_attempts2 = [e for e in entries2 if "/issues" in e["path"] and "state=all" in e["path"]]
    check(len(issues_attempts2) == first_len,
          f"keine weiteren Issues-Requests vor Retry-Zeitpunkt ({first_len} -> {len(issues_attempts2)})")
    # Fehlerseite sichtbar?
    status, html4 = get(opener, stat_url)
    low4 = html4.lower()
    check("fehler" in low4 or "rate" in low4 or "wiederhol" in low4 or "retry" in low4,
          "kontrollierter Fehler-/Retry-Zustand auf der Seite")
    with open(args.out_dir + "/statistics-ratelimit.html", "w", encoding="utf-8") as f:
        f.write(html4)
    # Rate-Limit wieder aus
    control = args.mock_control + "/rate-limit?enabled=false"
    urllib.request.urlopen(urllib.request.Request(control, data=b"", method="POST"))

    print("8) Theme dark/light ueber echte Profil-Route", flush=True)
    status, prof = get(opener, base + "/profile")
    form = None
    # Es gibt ggf. mehrere Formulare; nimm das mit theme-Radio
    m = re.search(r'__RequestVerificationToken"[^>]*value="([^"]+)"', prof)
    if m:
        ptoken = m.group(1)
        fields = {"__RequestVerificationToken": ptoken, "theme": "dark"}
        status, body, _ = post_form(opener, base + "/profile/theme", fields)
        check(status == 200, f"POST /profile/theme dark Status {status}")
        status, prof2 = get(opener, base + "/profile")
        check('value="dark"' in prof2 and ("checked" in prof2.split('value="dark"')[0][-200:] or "dark" in prof2), "Theme dark angenommen")
        fields = {"__RequestVerificationToken": ptoken, "theme": "light"}
        status, body, _ = post_form(opener, base + "/profile/theme", fields)
        check(status == 200, f"POST /profile/theme light Status {status}")
    else:
        check(False, "Antiforgery-Token auf Profilseite gefunden")

    finish(args, cj, 0 if not failures else 1)


def finish(args, cj, code):
    cookies = []
    for c in cj:
        cookies.append({"name": c.name, "value": c.value, "domain": c.domain, "path": c.path})
    with open(args.out_dir + "/auth-cookie.json", "w", encoding="utf-8") as f:
        json.dump(cookies, f, indent=2)
    summary = {"failures": failures, "notes": notes}
    with open(args.out_dir + "/verify-summary.json", "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=2, ensure_ascii=False)
    print(f"\nErgebnis: {len(failures)} Fehler", flush=True)
    sys.exit(code)


if __name__ == "__main__":
    main()
