"""Print visible top-level ArcMap windows and child controls for diagnostics."""
from __future__ import annotations

import argparse

import win32gui
import win32process


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("pid", type=int)
    args = parser.parse_args()

    def print_children(parent: int) -> None:
        def child(handle: int, _: object) -> None:
            print(
                "  CHILD",
                hex(handle),
                repr(win32gui.GetWindowText(handle)),
                win32gui.GetClassName(handle),
                "visible",
                bool(win32gui.IsWindowVisible(handle)),
            )

        try:
            win32gui.EnumChildWindows(parent, child, None)
        except Exception as exc:
            print("  CHILD_ENUM_ERROR", exc)

    def top(handle: int, _: object) -> None:
        _, pid = win32process.GetWindowThreadProcessId(handle)
        if pid != args.pid:
            return
        title = win32gui.GetWindowText(handle)
        class_name = win32gui.GetClassName(handle)
        if not title and class_name != "#32770":
            return
        print(
            "WIN",
            hex(handle),
            repr(title),
            class_name,
            "visible",
            bool(win32gui.IsWindowVisible(handle)),
        )
        print_children(handle)

    win32gui.EnumWindows(top, None)


if __name__ == "__main__":
    main()
