"""Verify the collapsible tool trace panel: toggle, scrollbars and screenshots."""
from __future__ import annotations

import ctypes
import json
import os
import pathlib
import time

import win32con
import win32gui
import win32process
from pywinauto import Desktop, mouse
from pywinauto.controls.hwndwrapper import HwndWrapper

ROOT = pathlib.Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
RESULT_FILE = DIST / "v0144-tooltrace-ui-check.json"
COLLAPSED_PNG = DIST / "v0144-tooltrace-collapsed.png"
EXPANDED_PNG = DIST / "v0144-tooltrace-expanded.png"


def bridge_pid() -> int:
    root = pathlib.Path(os.environ.get("LOCALAPPDATA", str(pathlib.Path.home() / "AppData" / "Local")))
    state = json.loads((root / "ArcMapAI" / "bridge.json").read_text(encoding="utf-8-sig"))
    return int(state["process_id"])


def window_text(handle: int) -> str:
    try:
        wrapper_text = HwndWrapper(handle).window_text()
    except Exception:
        wrapper_text = ""
    try:
        length = int(win32gui.SendMessage(handle, win32con.WM_GETTEXTLENGTH, 0, 0))
        if length <= 0:
            return wrapper_text or win32gui.GetWindowText(handle)
        buffer = ctypes.create_unicode_buffer(length + 2)
        user32 = ctypes.windll.user32
        user32.SendMessageW.argtypes = [
            ctypes.c_void_p, ctypes.c_uint, ctypes.c_size_t, ctypes.c_void_p
        ]
        user32.SendMessageW.restype = ctypes.c_ssize_t
        user32.SendMessageW(
            ctypes.c_void_p(handle), win32con.WM_GETTEXT,
            len(buffer), ctypes.byref(buffer)
        )
        return buffer.value or wrapper_text or win32gui.GetWindowText(handle)
    except Exception:
        return wrapper_text or win32gui.GetWindowText(handle)


def all_controls(pid: int):
    handles = []
    seen = set()

    def add(handle: int) -> None:
        if handle and handle not in seen:
            seen.add(handle)
            handles.append(handle)

    def child(handle: int, _: object) -> None:
        add(handle)

    def top(handle: int, _: object) -> None:
        _, owner = win32process.GetWindowThreadProcessId(handle)
        if owner != pid:
            return
        add(handle)
        try:
            win32gui.EnumChildWindows(handle, child, None)
        except Exception:
            pass

    win32gui.EnumWindows(top, None)
    return handles


def find_controls(pid: int):
    toggle = 0
    details = 0
    main = 0
    best_area = 0
    for handle in all_controls(pid):
        try:
            text = window_text(handle)
            class_name = win32gui.GetClassName(handle)
        except Exception:
            continue
        if ("工具执行记录" in text and "点击" in text and
                ("WindowsForms10.BUTTON" in class_name or class_name == "Button")):
            toggle = handle
        if "WindowsForms10.EDIT" in class_name:
            detail_text = window_text(handle)
            if "工具执行记录" in detail_text or "外部工具执行记录" in detail_text:
                details = handle
        if "ArcMap" in text and win32gui.IsWindowVisible(handle):
            left, top_pos, right, bottom = win32gui.GetWindowRect(handle)
            area = max(0, right - left) * max(0, bottom - top_pos)
            if area > best_area:
                best_area = area
                main = handle
    return toggle, details, main


def state(pid: int) -> dict:
    toggle, details, main = find_controls(pid)
    toggle_text = window_text(toggle) if toggle else ""
    try:
        detail_text = window_text(details) if details else ""
    except Exception:
        detail_text = ""
    visible = bool(details and win32gui.IsWindowVisible(details))
    style = win32gui.GetWindowLong(details, win32con.GWL_STYLE) if details else 0
    return {
        "toggle_text": toggle_text,
        "expanded": "点击收起" in toggle_text or "▾" in toggle_text,
        "details_visible": visible,
        "line_count": detail_text.count("工具执行记录"),
        "vertical_scrollbar": bool(style & win32con.WS_VSCROLL),
        "horizontal_scrollbar": bool(style & win32con.WS_HSCROLL),
        "toggle_handle": hex(toggle) if toggle else "",
        "details_handle": hex(details) if details else "",
        "main_handle": hex(main) if main else "",
    }


def capture(main_handle: int, path: pathlib.Path) -> bool:
    if not main_handle:
        return False
    try:
        if win32gui.IsIconic(main_handle):
            win32gui.ShowWindow(main_handle, win32con.SW_RESTORE)
        Desktop(backend="uia").window(handle=main_handle).set_focus()
        time.sleep(0.4)
        image = HwndWrapper(main_handle).capture_as_image()
        image.save(str(path))
        return path.exists()
    except Exception:
        return False


def click_toggle(pid: int) -> bool:
    toggle, _, _ = find_controls(pid)
    if not toggle:
        return False
    before = window_text(toggle)
    win32gui.SendMessage(toggle, win32con.BM_CLICK, 0, 0)
    deadline = time.time() + 2.0
    while time.time() < deadline:
        if window_text(toggle) != before:
            return True
        time.sleep(0.05)
    return False


def verify_wheel(details: int) -> dict:
    """Use real mouse-wheel input and verify the vertical position moves."""
    if not details:
        return {"changed": False, "before": 0, "after": 0}
    user32 = ctypes.windll.user32
    user32.GetScrollPos.argtypes = [ctypes.c_void_p, ctypes.c_int]
    user32.GetScrollPos.restype = ctypes.c_int
    root = win32gui.GetAncestor(details, win32con.GA_ROOT)
    old_cursor = win32gui.GetCursorPos()
    try:
        if win32gui.IsIconic(root):
            win32gui.ShowWindow(root, win32con.SW_RESTORE)
        Desktop(backend="uia").window(handle=root).set_focus()
        HwndWrapper(details).set_focus()
        left, top_pos, right, bottom = win32gui.GetWindowRect(details)
        x = left + max(5, (right - left) // 2)
        y = top_pos + max(5, (bottom - top_pos) // 2)
        user32.SetCursorPos(x, y)
        time.sleep(0.3)
        mouse.click(button="left", coords=(x, y))
        win32gui.SendMessage(details, win32con.WM_VSCROLL, win32con.SB_TOP, 0)
        time.sleep(0.1)
        before = user32.GetScrollPos(ctypes.c_void_p(details), win32con.SB_VERT)
        location = (x & 0xFFFF) | ((y & 0xFFFF) << 16)
        for _ in range(3):
            win32gui.SendMessage(details, win32con.WM_MOUSEWHEEL,
                                 0xFF880000, location)  # WHEEL_DELTA=-120
        time.sleep(0.4)
        after = user32.GetScrollPos(ctypes.c_void_p(details), win32con.SB_VERT)
        return {"changed": before != after, "before": before, "after": after,
                "direction": "down", "cursor": [x, y],
                "foreground": win32gui.GetWindowText(win32gui.GetForegroundWindow())}
    except Exception as exc:
        return {"changed": False, "before": 0, "after": 0, "error": str(exc)}
    finally:
        user32.SetCursorPos(old_cursor[0], old_cursor[1])


def main() -> None:
    DIST.mkdir(exist_ok=True)
    pid = bridge_pid()
    states = [state(pid)]
    clicks = []

    # Normalize to collapsed so the same assertions work after a prior UI run.
    if states[-1]["expanded"]:
        clicks.append(click_toggle(pid))
        states.append(state(pid))
    collapsed = states[-1] if not states[-1]["expanded"] and not states[-1]["details_visible"] else None
    if collapsed:
        capture(int(collapsed["main_handle"], 16), COLLAPSED_PNG)

    clicks.append(click_toggle(pid))
    expanded_state = state(pid)
    states.append(expanded_state)
    _, details, _ = find_controls(pid)
    wheel = verify_wheel(details) if expanded_state["details_visible"] else {
        "changed": False, "before": 0, "after": 0
    }
    expanded = expanded_state if expanded_state["expanded"] and expanded_state["details_visible"] else None
    if expanded:
        capture(int(expanded["main_handle"], 16), EXPANDED_PNG)

    clicks.append(click_toggle(pid))
    collapsed_state = state(pid)
    states.append(collapsed_state)
    final_collapsed = not collapsed_state["expanded"] and not collapsed_state["details_visible"]

    scrollable = bool(expanded and expanded["vertical_scrollbar"] and
                      expanded["horizontal_scrollbar"] and wheel["changed"])
    ok = bool(all(clicks) and expanded and collapsed and final_collapsed and
              scrollable and max(item["line_count"] for item in states) > 0)
    result = {
        "ok": ok,
        "process_id": pid,
        "toggle_clicks_changed": clicks,
        "states": states,
        "expanded_scrollable": scrollable,
        "wheel": wheel,
        "max_line_count": max(item["line_count"] for item in states),
        "screenshots": {
            "collapsed": str(COLLAPSED_PNG) if COLLAPSED_PNG.exists() else "",
            "expanded": str(EXPANDED_PNG) if EXPANDED_PNG.exists() else "",
        },
    }
    RESULT_FILE.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    compact = {
        "ok": ok,
        "collapsed_and_expanded_verified": bool(expanded and collapsed),
        "scrollable": scrollable,
        "wheel": wheel,
        "max_line_count": result["max_line_count"],
        "screenshots": result["screenshots"],
    }
    print(json.dumps(compact, ensure_ascii=False, indent=2))
    raise SystemExit(0 if ok else 1)


if __name__ == "__main__":
    main()
