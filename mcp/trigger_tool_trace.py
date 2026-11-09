"""Trigger a small set of real read-only bridge calls for UI trace verification."""
from __future__ import annotations

import json

import server

REFERENCE = r"E:\arcgis\gis课\Chp5\Ex1\Result\SH_result.mxd"
CALLS = [
    ("get_map_info", {}),
    ("list_layers", {}),
    ("get_layer_fields", {"layer": "区县界面"}),
    ("get_layer_style", {"layer": "区县界面"}),
    ("get_layout_style", {}),
    ("inspect_mxd_style", {"path": REFERENCE}),
    ("get_map_info", {}),
    ("get_layer_fields", {"layer": "道路"}),
    ("get_layer_style", {"layer": "道路"}),
    ("get_layout_style", {}),
    ("get_map_info", {}),
    ("list_layers", {}),
]


def main() -> None:
    results = []
    for index, (tool, arguments) in enumerate(CALLS, 1):
        try:
            server._execute(tool, arguments)
            results.append({"index": index, "tool": tool, "status": "done"})
        except Exception as exc:
            results.append({"index": index, "tool": tool, "status": "failed", "error": str(exc)})
    print(json.dumps({
        "calls": len(results),
        "done": sum(item["status"] == "done" for item in results),
        "failed": sum(item["status"] == "failed" for item in results),
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
