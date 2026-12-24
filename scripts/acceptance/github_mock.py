"""Lokaler GitHub-API-Mock fuer die reproduzierbare Live-Abnahme von Issue #551.

Nur Python-Standardbibliothek; es werden keine echten GitHub-Zugriffe ausgeloest.
Aufruf:
  python scripts/acceptance/github_mock.py --port 5081 --scenario default --request-log <pfad>

Der Mock lauscht ausschliesslich auf 127.0.0.1, liefert deterministische Daten fuer
octo/demo (123456789), zeichnet Requests ohne Authorization-Werte auf und besitzt den
lokalen Steuer-Endpunkt POST /__control/rate-limit?enabled=true&retryAfterSeconds=120.
Voraussetzung: Python 3.10+; der Serverprozess wird mit Strg+C oder vom Aufrufer beendet.
"""
import argparse
import json
import threading
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs

REPO_ID = 123456789
OWNER = "octo"
NAME = "demo"
FULL = "octo/demo"
REPO_CREATED = "2024-06-01T00:00:00Z"

rate_limit_state = {"enabled": False, "retry_after": 120}
request_log_path = None
log_lock = threading.Lock()


def iso(dt):
    return dt.strftime("%Y-%m-%dT%H:%M:%SZ")


def build_issues():
    """Erzeugt deterministische Testdaten: 130 Rohdatensaetze, davon 3 Pull Requests."""
    now = datetime.now(timezone.utc).replace(microsecond=0)
    base = now - timedelta(days=400)
    entries = []
    pr_numbers = {10, 55, 110}
    for n in range(1, 131):
        created = base + timedelta(days=(n * 3) % 400, hours=n % 24)
        is_pr = n in pr_numbers
        # ca. 60 % geschlossen
        closed = (n % 5) in (0, 2, 4)
        resolution_days = (n % 40) + 1
        closed_at = created + timedelta(days=resolution_days) if closed else None
        if closed_at and closed_at > now:
            closed_at = now - timedelta(hours=1)
        updated = closed_at or (created + timedelta(days=(n % 10)))
        if updated > now:
            updated = now - timedelta(hours=1)
        e = {
            "id": 500000 + n,
            "number": n,
            "title": ("PR" if is_pr else "Issue") + f" {n}",
            "state": "closed" if closed else "open",
            "created_at": iso(created),
            "updated_at": iso(updated),
            "closed_at": iso(closed_at) if closed_at else None,
            "html_url": f"https://github.example/{FULL}/issues/{n}",
        }
        if is_pr:
            e["pull_request"] = {"url": f"https://api.github.example/repos/{FULL}/pulls/{n}"}
        entries.append(e)
    return entries


ISSUES = build_issues()


def parse_dt(s):
    return datetime.strptime(s, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)


def repo_payload():
    return {
        "id": REPO_ID,
        "name": NAME,
        "full_name": FULL,
        "owner": {"login": OWNER},
        "html_url": f"https://github.example/{FULL}",
        "created_at": REPO_CREATED,
        "private": False,
    }


def log_request(handler, body_note=""):
    if not request_log_path:
        return
    rec = {
        "ts": datetime.now(timezone.utc).isoformat(),
        "method": handler.command,
        "path": handler.path,
        "authorization_present": handler.headers.get("Authorization") is not None,
    }
    with log_lock:
        with open(request_log_path, "a", encoding="utf-8") as f:
            f.write(json.dumps(rec) + "\n")


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def _send_json(self, obj, status=200, extra_headers=None):
        body = json.dumps(obj).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        if extra_headers:
            for k, v in extra_headers.items():
                self.send_header(k, v)
        self.end_headers()
        self.wfile.write(body)

    def _issues_page(self, query):
        state = query.get("state", ["open"])[0]
        sort = query.get("sort", ["created"])[0]
        direction = query.get("direction", ["asc"])[0]
        per_page = int(query.get("per_page", ["30"])[0])
        page = int(query.get("page", ["1"])[0])
        since = query.get("since", [None])[0]

        items = list(ISSUES)
        if state == "open":
            items = [i for i in items if i["state"] == "open" and "pull_request" not in i]
            # Statusseite: nur offene Nicht-PR-Issues, keine Paginierungslogik noetig
            start = (page - 1) * per_page
            return items[start:start + per_page]
        if since:
            since_dt = parse_dt(since)
            items = [i for i in items if parse_dt(i["updated_at"]) >= since_dt]
        key = "created_at" if sort == "created" else "updated_at"
        items.sort(key=lambda i: i[key], reverse=(direction == "desc"))
        start = (page - 1) * per_page
        return items[start:start + per_page]

    def _is_statistics_issues_path(self, path):
        return path in (f"/repositories/{REPO_ID}/issues", f"/repos/{FULL}/issues")

    def do_GET(self):
        parsed = urlparse(self.path)
        path = parsed.path
        query = parse_qs(parsed.query)
        log_request(self)

        if path == "/" or path == "":
            self._send_json({"ok": True, "mock": "github"})
            return
        if path == f"/repos/{FULL}" or path == f"/repositories/{REPO_ID}":
            self._send_json(repo_payload())
            return
        if path == f"/repos/{FULL}/pulls":
            self._send_json([])
            return
        if path == f"/repos/{FULL}/releases":
            self._send_json([])
            return
        if self._is_statistics_issues_path(path):
            state = query.get("state", ["open"])[0]
            if rate_limit_state["enabled"] and state == "all":
                self._send_json(
                    {"message": "API rate limit exceeded"},
                    status=403,
                    extra_headers={
                        "X-RateLimit-Remaining": "0",
                        "Retry-After": str(rate_limit_state["retry_after"]),
                    },
                )
                return
            self._send_json(self._issues_page(query))
            return
        # Einzelissue-Verifikation: /repos/octo/demo/issues/{number}
        prefix = f"/repos/{FULL}/issues/"
        if path.startswith(prefix):
            try:
                num = int(path[len(prefix):])
            except ValueError:
                self._send_json({"message": "Not Found"}, status=404)
                return
            for i in ISSUES:
                if i["number"] == num:
                    self._send_json(i)
                    return
            self._send_json({"message": "Not Found"}, status=404)
            return
        self._send_json({"message": "Not Found"}, status=404)

    def do_POST(self):
        parsed = urlparse(self.path)
        query = parse_qs(parsed.query)
        log_request(self)
        if parsed.path == "/__control/rate-limit":
            enabled = query.get("enabled", ["false"])[0].lower() == "true"
            rate_limit_state["enabled"] = enabled
            rate_limit_state["retry_after"] = int(query.get("retryAfterSeconds", ["120"])[0])
            self._send_json({"enabled": enabled, "retryAfterSeconds": rate_limit_state["retry_after"]})
            return
        self._send_json({"message": "Not Found"}, status=404)


def main():
    global request_log_path
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=5081)
    ap.add_argument("--scenario", default="default")
    ap.add_argument("--request-log", default=None)
    args = ap.parse_args()
    request_log_path = args.request_log
    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    print(f"Mock laeuft auf Port {args.port}", flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()
