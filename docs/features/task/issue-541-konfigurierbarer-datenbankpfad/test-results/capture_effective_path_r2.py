# Manuelle Capture-Session fuer die wirksame Pfadanzeige mit langem Pfad (Runde 2).
# Startet die App aus dem Build-Verzeichnis mit Test-Bootstrap-Konfiguration (Modus Custom,
# sehr langer Pfad), navigiert per Maus in die Einstellungen, scrollt die Pfadanzeige in
# den sichtbaren Bereich und capturet den Fensterinhalt. Beendet nur die selbst gestartete PID.
import ctypes
import json
import os
import subprocess
import sys
import time
import uuid
from ctypes import wintypes
from PIL import ImageGrab

OUT = os.path.dirname(os.path.abspath(__file__))
RAW = os.path.join(OUT, "raw-captures-manual-r2")
os.makedirs(RAW, exist_ok=True)

APP_EXE = r"D:\Repositories\softwareschmiede\cb07db64-f351-4ade-b264-9e71d18e7e2e\src\Softwareschmiede.App\bin\Debug\net11.0-windows10.0.17763.0\Softwareschmiede.App.exe"

user32 = ctypes.windll.user32
try:
    user32.SetProcessDPIAware()
except Exception:
    pass
user32.EnumWindows.argtypes = [ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM), wintypes.LPARAM]
user32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
user32.GetWindowTextLengthW.argtypes = [wintypes.HWND]
user32.IsWindowVisible.argtypes = [wintypes.HWND]
user32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]


def enum_windows():
    result = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def callback(hwnd, lparam):
        if not user32.IsWindowVisible(hwnd):
            return True
        length = user32.GetWindowTextLengthW(hwnd)
        if length == 0:
            return True
        buf = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, buf, length + 1)
        rect = wintypes.RECT()
        user32.GetWindowRect(hwnd, ctypes.byref(rect))
        pid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        box = (rect.left, rect.top, rect.right, rect.bottom)
        if box[2] > box[0] and box[3] > box[1]:
            result.append((hwnd, buf.value, box, pid.value))
        return True

    user32.EnumWindows(callback, 0)
    return result


def click(x, y):
    user32.SetCursorPos(x, y)
    time.sleep(0.1)
    user32.mouse_event(0x0002, 0, 0, 0, 0)  # LEFTDOWN
    time.sleep(0.05)
    user32.mouse_event(0x0004, 0, 0, 0, 0)  # LEFTUP


def scroll_down(x, y, clicks):
    user32.SetCursorPos(x, y)
    time.sleep(0.1)
    for _ in range(clicks):
        user32.mouse_event(0x0800, 0, 0, -120, 0)  # MOUSEEVENTF_WHEEL
        time.sleep(0.15)


def capture(box, path):
    ImageGrab.grab(bbox=box, all_screens=True).save(path)
    print("captured", path, flush=True)


def main():
    test_root = os.path.join(os.environ["TEMP"], "sws-dbpath-manualcap-" + uuid.uuid4().hex[:8])
    long_dir = os.path.join(
        test_root,
        "sehr-langer-verzeichnisname-zur-layoutpruefung-der-wirksamen-pfadanzeige",
        "noch-ein-zusaetzliches-unterverzeichnis")
    os.makedirs(long_dir, exist_ok=True)
    custom_path = os.path.join(long_dir, "softwareschmiede.db")
    print("custom path:", custom_path, "len:", len(custom_path), flush=True)

    bootstrap = os.path.join(test_root, "bootstrap.json")
    with open(bootstrap, "w", encoding="utf-8") as fh:
        json.dump({"mode": 1, "customPath": custom_path, "pendingCopy": None}, fh)

    env = dict(os.environ)
    env["SOFTWARESCHMIEDE_TEST_MODE"] = "1"
    env["SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH"] = bootstrap
    env.pop("SOFTWARESCHMIEDE_TEST_DB_PATH", None)

    proc = subprocess.Popen([APP_EXE], env=env)
    print("app pid:", proc.pid, flush=True)

    try:
        # Auf das Hauptfenster der selbst gestarteten PID warten — niemals fremde
        # Softwareschmiede-Fenster (z. B. die Host-Instanz des Anwenders) bedienen.
        main_hwnd = None
        deadline = time.time() + 40
        while time.time() < deadline:
            for hwnd, title, box, pid in enum_windows():
                if pid == proc.pid and title.startswith("Softwareschmiede"):
                    main_hwnd = (hwnd, title, box)
                    break
            if main_hwnd:
                break
            time.sleep(0.5)
        if not main_hwnd:
            print("FEHLER: Hauptfenster nicht gefunden", flush=True)
            return 1
        print("main window:", main_hwnd[1], main_hwnd[2], flush=True)
        time.sleep(4)  # Initialisierung abwarten

        hwnd, title, box = main_hwnd

        def refresh():
            for w in enum_windows():
                if w[0] == hwnd and w[3] == proc.pid:
                    return w
            return None

        def foreground():
            user32.ShowWindow(hwnd, 9)  # SW_RESTORE
            user32.SetForegroundWindow(hwnd)
            time.sleep(0.4)

        foreground()
        cur = refresh()
        if cur:
            box = cur[2]
        capture(box, os.path.join(RAW, "dashboard.png"))

        # Nav-Eintrag "Einstellungen": im 1280x800-Fenster bei etwa (+58, +227) (gemessen).
        foreground()
        click(box[0] + 58, box[1] + 227)
        time.sleep(3)

        cur = refresh()
        if cur:
            hwnd, title, box = cur[0], cur[1], cur[2]
        print("after nav title:", title, flush=True)
        capture(box, os.path.join(RAW, "settings-unscrolled.png"))

        # Scrollschritte mit Zwischen-Captures: die wirksame Pfadanzeige liegt
        # im unteren Bereich des ScrollViewers der Gruppe Datenbank.
        cx = box[0] + 640
        cy = box[1] + 420
        for step in range(1, 7):
            foreground()
            scroll_down(cx, cy, 2)
            time.sleep(0.6)
            cur = refresh()
            cur_box = cur[2] if cur else box
            capture(cur_box, os.path.join(RAW, f"scrolled-{step:02d}.png"))

        return 0
    finally:
        try:
            proc.terminate()
            proc.wait(timeout=10)
            print("app terminated", flush=True)
        except Exception as exc:
            print("terminate failed:", exc, flush=True)


if __name__ == "__main__":
    sys.exit(main())
