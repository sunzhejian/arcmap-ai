"""Real raster style replication check against a running ArcMap bridge.

Usage (from project root):
  mcp/.venv/Scripts/python.exe mcp/verify_raster_replication.py

It reads a raster layer style from a read-only reference MXD, perturbs the
matching raster layer in the CURRENT in-memory document, applies the reference
style through apply_reference_layer_style, then reads the layer back and
compares the raster renderer fields. It never saves the current document, never
modifies the reference MXD or the source raster, and never exports or switches
documents.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import pathlib
import sys
import time
from typing import Any

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.insert(0, str(HERE))

import server  # noqa: E402

REFERENCE = pathlib.Path(r"E:\arcgis\gis课\Chp4\Ex1\chp4_ex1_result.mxd")
BASE = pathlib.Path(r"E:\arcgis\gis课\Chp4\Ex1\chp4_ex1.mxd")
DIST = ROOT / "dist"
COMMANDS: list[dict[str, Any]] = []
STAGE = "准备"

RASTER_FIELDS = (
    "renderer_type",
    "raster_renderer_kind",
    "band_index",
    "band_count",
    "stretch_type",
    "invert",
    "standard_deviations",
    "color_ramp_kind",
    "color_ramp_colors",
)


def shared_sha256(path: pathlib.Path) -> str:
    """Hash a file ArcMap has open, requesting all Windows share modes."""
    try:
        import ctypes
        import msvcrt

        kernel32 = ctypes.windll.kernel32
        kernel32.CreateFileW.restype = ctypes.c_void_p
        handle = kernel32.CreateFileW(
            str(path), 0x80000000, 0x1 | 0x2 | 0x4, None, 3, 0x80, None
        )
        invalid = ctypes.c_void_p(-1).value
        if handle == invalid:
            raise OSError("CreateFileW failed")
        descriptor = msvcrt.open_osfhandle(handle, os.O_RDONLY | os.O_BINARY)
        with os.fdopen(descriptor, "rb") as stream:
            data = stream.read()
    except Exception:
        data = path.read_bytes()
    return hashlib.sha256(data).hexdigest().upper()


def metadata(path: pathlib.Path) -> dict[str, Any]:
    stat = path.stat()
    return {
        "sha256": shared_sha256(path),
        "size_bytes": stat.st_size,
        "mtime_utc": time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(stat.st_mtime)),
    }


def call(tool: str, arguments: dict[str, Any] | None = None) -> Any:
    arguments = arguments or {}
    index = len(COMMANDS) + 1
    started = time.monotonic()
    status = "done"
    result: Any = None
    error = ""
    try:
        result = server._execute(tool, arguments)
    except Exception as exc:
        status = "failed"
        error = str(exc)
    COMMANDS.append({
        "index": index,
        "stage": STAGE,
        "tool": tool,
        "arguments": arguments,
        "status": status,
        "error": error,
        "elapsed_ms": round((time.monotonic() - started) * 1000, 1),
    })
    print(f"[{index:02d}] {status:<6} {tool}")
    return result


def normalized(style: dict[str, Any]) -> dict[str, Any]:
    renderer = style.get("renderer") or {}
    result: dict[str, Any] = {}
    for key in RASTER_FIELDS:
        if key in renderer:
            result[key] = renderer[key]
    result["unsupported_reason"] = renderer.get("unsupported_reason", "")
    return result


def diff(expected: dict[str, Any], actual: dict[str, Any]) -> list[str]:
    differences: list[str] = []
    for key in sorted(set(expected) | set(actual)):
        if key == "unsupported_reason":
            continue
        if key not in expected:
            differences.append(f"{key}: 当前多出 {actual[key]!r}")
        elif key not in actual:
            differences.append(f"{key}: 当前缺少 {expected[key]!r}")
        elif expected[key] != actual[key]:
            differences.append(f"{key}: {expected[key]!r} -> {actual[key]!r}")
    return differences


def main() -> int:
    global STAGE
    parser = argparse.ArgumentParser(description="栅格样式复刻实机核验")
    parser.add_argument("--layer", default="dem1", help="当前文档中要复刻的栅格图层名")
    parser.add_argument("--output-prefix", default="v01412-raster")
    args = parser.parse_args()
    DIST.mkdir(exist_ok=True)

    base_before = metadata(BASE)
    reference_before = metadata(REFERENCE)

    STAGE = "基准只读核对"
    info = call("get_map_info")
    layers = call("list_layers")["layers"]
    raster_layers = [row for row in layers if row.get("type") == "raster"]
    target = next((row for row in raster_layers if row.get("name") == args.layer), None)
    if target is None:
        print(json.dumps({
            "error": "当前文档没有名为 " + args.layer + " 的栅格图层",
            "raster_layers": [row.get("name") for row in raster_layers],
        }, ensure_ascii=False, indent=2))
        return 2
    layer_path = target["path"]

    STAGE = "参考只读提取"
    reference = call("inspect_mxd_style", {"path": str(REFERENCE)})
    reference_layers = [
        item
        for frame in reference["data_frames"]
        for item in frame["layers"]
        if item.get("type") == "raster"
    ]
    reference_layer = next(
        (item for item in reference_layers if item.get("name") == args.layer), None
    )
    if reference_layer is None:
        print(json.dumps({
            "error": "参考 MXD 没有名为 " + args.layer + " 的栅格图层",
            "reference_raster_layers": [item.get("name") for item in reference_layers],
        }, ensure_ascii=False, indent=2))
        return 2

    STAGE = "写入前状态"
    before = call("get_layer_style", {"layer": layer_path})

    STAGE = "写入前扰动（不保存）"
    call("set_raster_symbology", {
        "layer": layer_path,
        "colors": ["#FF0000", "#00FF00"],
        "stretch_type": "none",
        "band_index": 0,
        "invert": True,
    })
    perturbed = call("get_layer_style", {"layer": layer_path})

    STAGE = "参考栅格样式写入"
    applied = call("apply_reference_layer_style", {
        "layer_style": reference_layer,
        "layer": layer_path,
        "apply_labels": False,
        "refresh": True,
    })

    STAGE = "回读核验"
    after = call("get_layer_style", {"layer": layer_path})
    final_info = call("get_map_info")

    expected = normalized(reference_layer)
    actual = normalized(after or {})
    differences = diff(expected, actual)
    reference_unsupported = expected.get("unsupported_reason", "")
    apply_items = (applied or {}).get("items", [])
    apply_failed = [
        item for item in apply_items
        if item.get("status") in {"failed", "unsupported", "pending"}
    ]

    base_after = metadata(BASE)
    reference_after = metadata(REFERENCE)
    command_failures = [item for item in COMMANDS if item["status"] != "done"]

    success = (
        not command_failures
        and not differences
        and not reference_unsupported
        and not apply_failed
        and (applied or {}).get("failed") in (0, None)
        and (applied or {}).get("unsupported") in (0, None)
        and base_before == base_after
        and reference_before == reference_after
        and (final_info or {}).get("document") == (info or {}).get("document")
    )

    result = {
        "success": success,
        "plugin_version": (info or {}).get("plugin_version"),
        "current_document": (info or {}).get("document"),
        "reference_path": str(REFERENCE),
        "layer": args.layer,
        "layer_path": layer_path,
        "reference_layer_name": reference_layer.get("name"),
        "reference_renderer": expected,
        "before_renderer": normalized(before or {}),
        "perturbed_renderer": normalized(perturbed or {}),
        "after_renderer": actual,
        "differences": differences,
        "reference_unsupported_reason": reference_unsupported,
        "apply_counts": {
            key: (applied or {}).get(key)
            for key in ("applied", "failed", "unsupported", "renderer_applied",
                        "deferred_refresh", "source_data_modified")
        },
        "apply_items": apply_items,
        "apply_failed_items": apply_failed,
        "base_file_before": base_before,
        "base_file_after": base_after,
        "reference_before": reference_before,
        "reference_after": reference_after,
        "command_failures": command_failures,
        "command_count": len(COMMANDS),
        "current_document_saved": False,
        "source_data_modified": False,
        "reference_document_modified": False,
        "note": "只改当前 ArcMap 内存文档；未保存、未导出、未切换文档；参考 MXD 与源栅格只读。",
    }
    (DIST / f"{args.output_prefix}-replication-result.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    (DIST / f"{args.output_prefix}-replication-commands.json").write_text(
        json.dumps(COMMANDS, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    print(json.dumps({
        "success": success,
        "layer": args.layer,
        "reference_renderer": expected,
        "perturbed_renderer": result["perturbed_renderer"],
        "after_renderer": actual,
        "differences": differences,
        "apply_counts": result["apply_counts"],
        "command_failures": len(command_failures),
    }, ensure_ascii=False, indent=2))
    print("RASTER_REPLICATION_OK" if success else "RASTER_REPLICATION_INCOMPLETE")
    return 0 if success else 2


if __name__ == "__main__":
    raise SystemExit(main())
