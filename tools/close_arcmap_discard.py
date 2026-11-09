"""Gracefully close one ArcMap PID and discard unsaved in-memory changes.

Used before reinstalling an Add-in when a live replication test has modified
the current document. Never chooses "Save"; if the expected confirmation
dialog cannot be handled, it reports failure instead of forcing a save.
"""
from __future__ import annotations

import argparse
import subprocess
import time

import win32api
import win32con
import win32gui
import win32process


def process_exists(pid: int) -> bool:
    result = subprocess.run(
        ["tasklist", "/FI", f"PID eq {pid}", "/NH"],
        capture_output=True,
        check=False,
    )
    output = result.stdout.decode("mbcs", errors="replace")
    return str(pid) in output


def dialog_candidates(pid: int):
    """Only inspect visible confirmation dialogs owned by the target ArcMap PID."""
    windows = []

    def collect(hwnd, _):
        if not win32gui.IsWindow(hwnd) or not win32gui.IsWindowVisible(hwnd):
            return
        _, owner = win32process.GetWindowThreadProcessId(hwnd)
        if owner != pid:
            return
        windows.append((
            hwnd,
            win32gui.GetWindowText(hwnd),
            win32gui.GetClassName(hwnd),
        ))

    win32gui.EnumWindows(collect, None)
    for hwnd, title, class_name in windows:
        if class_name != "#32770":
            continue
        buttons = []
        try:
            def collect_child(child, _):
                if win32gui.GetClassName(child) == "Button":
                    buttons.append((child, win32gui.GetWindowText(child)))

            win32gui.EnumChildWindows(hwnd, collect_child, None)
        except Exception:
            continue
        normalized = [text.replace("&", "").strip().lower() for _, text in buttons]
        has_yes = any("是" in value or value in {"yes", "y"} for value in normalized)
        has_no = any("否" in value or value in {"no", "n"} for value in normalized)
        if has_yes and has_no:
            yield hwnd, title, buttons


def main_windows(pid: int):
    windows = []

    def collect(hwnd, _):
        if not win32gui.IsWindow(hwnd) or not win32gui.IsWindowVisible(hwnd):
            return
        _, owner = win32process.GetWindowThreadProcessId(hwnd)
        if owner != pid:
            return
        title = win32gui.GetWindowText(hwnd)
        if "ArcMap" in title:
            windows.append((hwnd, title, win32gui.GetClassName(hwnd)))

    win32gui.EnumWindows(collect, None)
    return windows


def click_discard(dialog):
    hwnd, title, buttons = dialog
    for button, text in buttons:
        normalized = text.replace("&", "").strip().lower()
        if "否" in text or normalized in {"no", "n"}:
            try:
                try:
                    win32gui.SetForegroundWindow(hwnd)
                except Exception:
                    pass
                win32gui.SendMessage(button, win32con.BM_CLICK, 0, 0)
                return f"button:{text!r}"
            except Exception as exc:
                return f"button-error:{exc}"
    # Some ArcGIS dialogs expose no native child button; use the Alt+N
    # accelerator for "否(&N)" on a standard confirmation dialog.
    try:
        win32gui.SetForegroundWindow(hwnd)
        win32api.keybd_event(win32con.VK_MENU, 0, 0, 0)
        win32api.keybd_event(ord("N"), 0, 0, 0)
        win32api.keybd_event(ord("N"), 0, win32con.KEYEVENTF_KEYUP, 0)
        win32api.keybd_event(win32con.VK_MENU, 0, win32con.KEYEVENTF_KEYUP, 0)
        return "alt-n"
    except Exception as exc:
        return f"keyboard-error:{exc}"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("pid", type=int)
    args = parser.parse_args()
    pid = args.pid
    if not process_exists(pid):
        print(f"ArcMap PID {pid} is not running")
        return 0

    close_sent = False
    clicked = ""
    deadline = time.time() + 35
    while time.time() < deadline:
        if not process_exists(pid):
            print(f"ARCMAP_CLOSED pid={pid} discard_action={clicked or 'not-needed'}")
            return 0
        dialog = next(iter(dialog_candidates(pid)), None)
        if dialog is not None and not clicked:
            clicked = click_discard(dialog)
            print(f"DISCARD_ACTION dialog={dialog[1]!r} action={clicked}")
        elif not close_sent:
            for hwnd, title, class_name in main_windows(pid):
                if class_name.startswith("Afx:"):
                    win32gui.PostMessage(hwnd, win32con.WM_CLOSE, 0, 0)
                    close_sent = True
                    print(f"CLOSE_SENT pid={pid} hwnd={hex(hwnd)} title={title!r}")
                    break
            if not close_sent:
                # Fallback only if the main ArcMap frame cannot be enumerated.
                subprocess.run(["taskkill", "/PID", str(pid)], check=False,
                               capture_output=True)
                close_sent = True
                print(f"CLOSE_SENT pid={pid} fallback=taskkill")
        time.sleep(0.5)
    print(f"ARCMAP_STILL_RUNNING pid={pid} close_sent={close_sent} discard_action={clicked}")
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
