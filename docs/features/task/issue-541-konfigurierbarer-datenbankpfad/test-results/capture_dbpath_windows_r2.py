import ctypes
import os
import threading
import time
from ctypes import wintypes
from PIL import ImageGrab

OUT = os.path.dirname(os.path.abspath(__file__))
RAW = os.path.join(OUT, "raw-captures")
os.makedirs(RAW, exist_ok=True)

user32 = ctypes.windll.user32
# DPI-bewusst arbeiten: GetWindowRect und ImageGrab müssen denselben physikalischen
# Pixelraum verwenden, sonst entstehen bei skalierten Displays verzerrte/falsche Bildausschnitte.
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
        title = buf.value
        rect = wintypes.RECT()
        user32.GetWindowRect(hwnd, ctypes.byref(rect))
        box = (rect.left, rect.top, rect.right, rect.bottom)
        if box[2] > box[0] and box[3] > box[1]:
            result.append((hwnd, title, box))
        return True

    user32.EnumWindows(callback, 0)
    return result


def capture(box, path):
    # Negative Koordinaten/Mehrmonitor-Überläufe werden von PIL ebenfalls akzeptiert.
    ImageGrab.grab(bbox=box, all_screens=True).save(path)


def capture_dialog_series(hwnd, initial_box, index):
    # Der Test bestätigt den Dialog sehr schnell. Daher mehrere sehr frühe Stichproben
    # parallel zum weiterlaufenden Monitor — ohne den Dialog künstlich offen zu halten.
    started = time.time()
    for sample, target_time in enumerate((0.0, 0.06, 0.14, 0.24), start=1):
        remaining = target_time - (time.time() - started)
        if remaining > 0:
            time.sleep(remaining)
        refreshed = [w for w in enum_windows() if w[0] == hwnd]
        box = refreshed[0][2] if refreshed else initial_box
        path = os.path.join(RAW, f"dialog-{index:02d}-{sample}.png")
        try:
            capture(box, path)
            print(f"captured {path}", flush=True)
        except Exception as exc:
            print(f"dialog capture failed: {exc}", flush=True)


def main():
    deadline = time.time() + 300
    settings_index = 0
    dialog_index = 0
    last_settings_capture = 0.0
    recent_settings_file = None
    copied_pre_dialog = False
    seen_dialog_hwnds = set()

    while time.time() < deadline:
        windows = enum_windows()
        settings_windows = [w for w in windows if w[1].startswith("Softwareschmiede") and w[1].endswith("Settings")]
        dialogs = [w for w in windows if w[1] == "Datenbankübernahme"]
        now = time.time()

        if settings_windows and now - last_settings_capture >= 0.25:
            # Bei mehreren Treffern das flächenmäßig größte Fenster verwenden.
            hwnd, title, box = max(settings_windows, key=lambda w: (w[2][2] - w[2][0]) * (w[2][3] - w[2][1]))
            settings_index += 1
            path = os.path.join(RAW, f"settings-{settings_index:03d}.png")
            try:
                capture(box, path)
                recent_settings_file = path
                last_settings_capture = now
            except Exception as exc:
                print(f"settings capture failed: {exc}", flush=True)

        current_dialog_hwnds = {w[0] for w in dialogs}
        for hwnd, title, box in dialogs:
            if hwnd in seen_dialog_hwnds:
                continue
            seen_dialog_hwnds.add(hwnd)
            dialog_index += 1
            threading.Thread(
                target=capture_dialog_series,
                args=(hwnd, box, dialog_index),
                daemon=True).start()

            if dialog_index == 1 and not copied_pre_dialog and recent_settings_file:
                target = os.path.join(RAW, "settings-unmittelbar-vor-erstem-dialog.png")
                try:
                    with open(recent_settings_file, "rb") as src, open(target, "wb") as dst:
                        dst.write(src.read())
                    copied_pre_dialog = True
                    print(f"pre-dialog settings frame: {recent_settings_file}", flush=True)
                except Exception as exc:
                    print(f"pre-dialog copy failed: {exc}", flush=True)

        # Window-Handles können von Windows recycelt werden: Sobald ein Dialog weg ist,
        # darf derselbe Handle bei einem späteren Dialog erneut als neu erkannt werden.
        seen_dialog_hwnds.intersection_update(current_dialog_hwnds)
        time.sleep(0.05)

    print(f"done: {settings_index} settings frames, {dialog_index} dialogs", flush=True)


if __name__ == "__main__":
    main()
