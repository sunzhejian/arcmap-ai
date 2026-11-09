"""Verify that external MCP tool records are visible in the ArcMap AI panel."""
from __future__ import annotations

import ctypes
import json
import os
import pathlib

import win32con
import win32gui
import win32process
from pywinauto.controls.hwndwrapper import HwndWrapper


def bridge_pid() -> int:
    root = pathlib.Path(os.environ.get("LOCALAPPDATA", str(pathlib.Path.home() / "AppData" / "Local")))
    state = json.loads((root / "ArcMapAI" / "bridge.json").read_text(encoding="utf-8-sig"))
    return int(state["process_id"])


def read_text(handle: int) -> str:
    try:
        wrapper_text = HwndWrapper(handle).window_text()
    except Exception:
        wrapper_text = ""
    try:
        length = int(win32gui.SendMessage(handle, win32con.WM_GETTEXTLENGTH, 0, 0))
        if length <= 0:
            return wrapper_text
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
        return buffer.value or wrapper_text
    except Exception:
        return wrapper_text


def main() -> None:
    pid = bridge_pid()
    found: dict[int, tuple[str, int, str]] = {}

    def inspect(handle: int) -> None:
        if handle in found:
            return
        class_name = win32gui.GetClassName(handle)
        visible = bool(win32gui.IsWindowVisible(handle))
        is_history = "RichEdit" in class_name and visible
        is_details = ("WindowsForms10.EDIT" in class_name or class_name == "Edit")
        if not (is_history or is_details):
            return
        try:
            text = read_text(handle)
            found[handle] = (
                class_name,
                text.count("外部工具执行记录"),
                text[-300:],
            )
        except Exception as exc:
            found[handle] = (class_name, 0, repr(exc))

    def child(handle: int, _: object) -> None:
        inspect(handle)

    def top(handle: int, _: object) -> None:
        _, owner = win32process.GetWindowThreadProcessId(handle)
        if owner != pid:
            return
        inspect(handle)
        try:
            win32gui.EnumChildWindows(handle, child, None)
        except Exception:
            pass

    win32gui.EnumWindows(top, None)
    for handle, (class_name, count, tail) in found.items():
        print(json.dumps({
            "handle": hex(handle),
            "class": class_name,
            "external_trace_count": count,
            "tail": tail if count == 0 else "[omitted]",
        }, ensure_ascii=False))
    total = sum(int(item[1]) for item in found.values())
    history_total = sum(int(item[1]) for item in found.values()
                        if "RichEdit" in item[0])
    details_total = sum(int(item[1]) for item in found.values()
                        if "EDIT" in item[0].upper())
    ok = details_total > 0 and history_total == 0
    print(json.dumps({
        "panel_external_trace_records": total,
        "collapsible_details_records": details_total,
        "conversation_history_records": history_total,
        "ok": ok,
    }, ensure_ascii=False))
    raise SystemExit(0 if ok else 1)


if __name__ == "__main__":
    main()
