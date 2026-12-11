"""CDP-Screenshot-Capture fuer die reproduzierbare Live-Abnahme von Issue #551.

Nur Python-Standardbibliothek; implementiert den minimalen WebSocket-Client fuer das
Chrome DevTools Protocol selbst. Die urspruenglich geplante PowerShell-Variante ist in
Windows PowerShell 5.1 nicht robust lauffaehig, weil System.Net.WebSockets dort nicht
zuverlaessig ladbar ist; deshalb liegt das Capture bewusst als Python-Stdlib-Skript vor.

Voraussetzungen: verify_live_flow.py wurde erfolgreich ausgefuehrt und Chrome laeuft mit
Remote-Debugging, z. B.:
  chrome.exe --headless --disable-gpu --remote-debugging-port=9222     --user-data-dir=<isolierter-temp-ordner> about:blank
Aufruf:
  python scripts/acceptance/capture_live_screenshots.py     --base-url http://127.0.0.1:5055 --cookie-file <auth-cookie.json>     --out-dir <ergebnisverzeichnis> --debug-port 9222
"""
import argparse
import base64
import json
import os
import socket
import struct
import time
import urllib.request


class Ws:
    def __init__(self, url):
        # ws://host:port/path
        rest = url[5:]
        hostport, _, path = rest.partition("/")
        host, _, port = hostport.partition(":")
        self.sock = socket.create_connection((host, int(port)), timeout=30)
        key = base64.b64encode(os.urandom(16)).decode()
        req = (f"GET /{path} HTTP/1.1\r\nHost: {hostport}\r\nUpgrade: websocket\r\n"
               f"Connection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n")
        self.sock.sendall(req.encode())
        resp = b""
        while b"\r\n\r\n" not in resp:
            resp += self.sock.recv(4096)
        if b"101" not in resp.split(b"\r\n")[0]:
            raise RuntimeError("WebSocket-Handshake fehlgeschlagen: " + resp.decode(errors="replace")[:200])
        self.buf = b""

    def send(self, payload: str):
        data = payload.encode()
        header = b"\x81"  # FIN + text
        length = len(data)
        if length < 126:
            header += bytes([0x80 | length])
        elif length < 65536:
            header += bytes([0x80 | 126]) + struct.pack(">H", length)
        else:
            header += bytes([0x80 | 127]) + struct.pack(">Q", length)
        mask = os.urandom(4)
        header += mask
        masked = bytes(b ^ mask[i % 4] for i, b in enumerate(data))
        self.sock.sendall(header + masked)

    def _read_exact(self, n):
        while len(self.buf) < n:
            chunk = self.sock.recv(65536)
            if not chunk:
                raise RuntimeError("WebSocket geschlossen")
            self.buf += chunk
        out, self.buf = self.buf[:n], self.buf[n:]
        return out

    def recv_message(self):
        # Frames zusammensetzen (keine Fragmentierung bei Chrome-Antworten erwartet, aber trivial unterstuetzt)
        data = b""
        while True:
            hdr = self._read_exact(2)
            fin = hdr[0] & 0x80
            opcode = hdr[0] & 0x0F
            length = hdr[1] & 0x7F
            if length == 126:
                length = struct.unpack(">H", self._read_exact(2))[0]
            elif length == 127:
                length = struct.unpack(">Q", self._read_exact(8))[0]
            payload = self._read_exact(length)
            if opcode == 9:  # ping -> pong
                self.sock.sendall(b"\x8a\x80" + os.urandom(4))
                continue
            data += payload
            if fin:
                return data.decode("utf-8", "replace")


class Cdp:
    def __init__(self, ws_url):
        self.ws = Ws(ws_url)
        self.next_id = 0

    def call(self, method, params=None, timeout=30):
        self.next_id += 1
        mid = self.next_id
        self.ws.send(json.dumps({"id": mid, "method": method, "params": params or {}}))
        deadline = time.time() + timeout
        while time.time() < deadline:
            msg = json.loads(self.ws.recv_message())
            if msg.get("id") == mid:
                if "error" in msg:
                    raise RuntimeError(f"CDP-Fehler bei {method}: {msg['error']}")
                return msg.get("result", {})
        raise RuntimeError(f"CDP-Timeout bei {method}")


def navigate_and_wait(cdp, url):
    cdp.call("Page.navigate", {"url": url})
    deadline = time.time() + 15
    while time.time() < deadline:
        time.sleep(0.3)
        r = cdp.call("Runtime.evaluate", {"expression": "document.readyState", "returnByValue": True})
        if r.get("result", {}).get("value") == "complete":
            break
    time.sleep(0.6)


def capture(cdp, path, width, height):
    cdp.call("Emulation.setDeviceMetricsOverride", {
        "width": width, "height": height, "deviceScaleFactor": 1, "mobile": width < 1000})
    time.sleep(0.5)
    r = cdp.call("Page.captureScreenshot", {"format": "png"}, timeout=30)
    with open(path, "wb") as f:
        f.write(base64.b64decode(r["data"]))
    print(f"Screenshot: {path} ({width}x{height})", flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--base-url", default="http://127.0.0.1:5055")
    ap.add_argument("--cookie-file", required=True)
    ap.add_argument("--out-dir", required=True)
    ap.add_argument("--debug-port", type=int, default=9222)
    ap.add_argument("--stat-path", default="/repositories/123456789/statistics")
    ap.add_argument("--print-args", action="store_true",
                    help="nur die interpretierten Argumente als JSON ausgeben und vor Chrome beenden")
    args = ap.parse_args()
    if args.print_args:
        print(json.dumps(vars(args), sort_keys=True), flush=True)
        return

    targets = json.load(urllib.request.urlopen(f"http://127.0.0.1:{args.debug_port}/json/list"))
    page = next((t for t in targets if t.get("type") == "page"), None)
    if not page:
        raise RuntimeError("kein Page-Target gefunden")
    cdp = Cdp(page["webSocketDebuggerUrl"])
    cdp.call("Page.enable")
    cdp.call("Network.enable")

    for c in json.load(open(args.cookie_file, encoding="utf-8")):
        cdp.call("Network.setCookie", {
            "name": c["name"], "value": c["value"], "domain": "127.0.0.1",
            "path": "/", "url": args.base_url})

    stat_url = args.base_url + args.stat_path
    os.makedirs(args.out_dir, exist_ok=True)

    navigate_and_wait(cdp, stat_url)
    capture(cdp, os.path.join(args.out_dir, "statistics-desktop-light.png"), 1366, 1200)
    capture(cdp, os.path.join(args.out_dir, "statistics-tablet-light.png"), 900, 1200)

    # Dark ueber das echte Profil-Formular
    navigate_and_wait(cdp, args.base_url + "/profile")
    js = ("(function(){var r=document.querySelector('input[name=\"theme\"][value=\"dark\"]');"
          "if(!r)return 'no-radio';r.checked=true;var f=r.closest('form');if(!f)return 'no-form';"
          "f.submit();return 'submitted';})()")
    r = cdp.call("Runtime.evaluate", {"expression": js, "returnByValue": True})
    print("Theme-Submit dark:", r.get("result", {}).get("value"), flush=True)
    time.sleep(2)
    navigate_and_wait(cdp, stat_url)
    capture(cdp, os.path.join(args.out_dir, "statistics-desktop-dark.png"), 1366, 1200)

    # zurueck auf light ueber denselben echten Formularweg
    navigate_and_wait(cdp, args.base_url + "/profile")
    js2 = js.replace('"dark"', '"light"')
    cdp.call("Runtime.evaluate", {"expression": js2, "returnByValue": True})
    time.sleep(1.5)
    print("Fertig.", flush=True)


if __name__ == "__main__":
    main()
