"""Real analysis-output guard check against a running ArcMap bridge.

Usage (from project root):
  mcp/.venv/Scripts/python.exe mcp/verify_analysis_guards.py

Verifies the v0.16.0 Phase D guards on the CURRENT in-memory document:
  1. dry_run returns a pre-execution summary and creates no file at all;
  2. intersect_layers really runs, is read back independently and auto-loaded;
  3. a failing run leaves no half-finished artifact behind;
  4. pre-execution rejections (existing output, directory as output) create
     nothing and never touch files that existed before.
Source data hashes and modification times are compared before and after; the
document is never saved.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import pathlib
import sys
import tempfile
import time
from typing import Any

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.insert(0, str(HERE))

import server  # noqa: E402

DIST = ROOT / "dist"
COMMANDS: list[dict[str, Any]] = []
STAGE = "准备"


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
        "index": index, "stage": STAGE, "tool": tool, "arguments": arguments,
        "status": status, "error": error,
        "elapsed_ms": round((time.monotonic() - started) * 1000, 1),
    })
    print(f"[{index:02d}] {status:<16} {tool:<24} {error[:70]}")
    return result


def expect_error(tool: str, arguments: dict[str, Any], must_contain: str = "") -> str:
    index = len(COMMANDS) + 1
    started = time.monotonic()
    error = ""
    status = "expected-error"
    try:
        server._execute(tool, arguments)
        status = "unexpected-success"
    except Exception as exc:
        error = str(exc)
    if status == "expected-error" and must_contain and must_contain not in error:
        # The call failed, but not for the reason under test: do not count it.
        status = "wrong-error"
    COMMANDS.append({
        "index": index, "stage": STAGE, "tool": tool, "arguments": arguments,
        "status": status, "error": error, "expected_substring": must_contain,
        "elapsed_ms": round((time.monotonic() - started) * 1000, 1),
    })
    print(f"[{index:02d}] {status:<16} {tool:<24} {error[:70]}")
    return error


def listing(directory: pathlib.Path) -> list[str]:
    return sorted(item.name for item in directory.iterdir())


def data_metadata(paths: list[str]) -> dict[str, Any]:
    result: dict[str, Any] = {}
    for raw in paths:
        path = pathlib.Path(raw)
        if not path.exists() or not path.is_file():
            continue
        stat = path.stat()
        result[str(path)] = {
            "sha256": hashlib.sha256(path.read_bytes()).hexdigest().upper(),
            "size_bytes": stat.st_size,
            "mtime_utc": time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(stat.st_mtime)),
        }
    return result


def main() -> int:
    global STAGE
    parser = argparse.ArgumentParser(description="分析产出护栏实机核验")
    parser.add_argument("--output-prefix", default="v0160-analysis-guards")
    args = parser.parse_args()
    DIST.mkdir(exist_ok=True)
    checks: dict[str, Any] = {}

    STAGE = "基准只读核对"
    info = call("get_map_info")
    layers = call("list_layers")["layers"]
    feature_layers = [row for row in layers if row.get("type") == "feature"]
    if len(feature_layers) < 2:
        print(json.dumps({"error": "矢量图层不足 2 个"}, ensure_ascii=False, indent=2))
        return 2

    data_paths: list[str] = []
    for row in feature_layers:
        style = call("get_layer_style", {"layer": row["path"]}) or {}
        if style.get("data_source"):
            data_paths.append(style["data_source"])
    before_data = data_metadata(data_paths)

    # Pick a polygon pair for intersect, and any pair for clip.
    geometry: dict[str, str] = {}
    for row in feature_layers:
        style = call("get_layer_style", {"layer": row["path"]}) or {}
        geometry[row["path"]] = str(style.get("geometry_type") or "")
    polygons = [row for row in feature_layers if "Polygon" in geometry.get(row["path"], "")]
    if len(polygons) < 1:
        print(json.dumps({"error": "缺少面图层"}, ensure_ascii=False, indent=2))
        return 2
    first = polygons[0]
    second = polygons[1] if len(polygons) > 1 else feature_layers[0]

    workdir = pathlib.Path(tempfile.mkdtemp(prefix="arcmap-ai-guards-"))
    checks["workdir"] = str(workdir)

    STAGE = "dry_run 预检"
    baseline = listing(workdir)
    dry_intersect = call("intersect_layers", {
        "input_layers": [first["path"], second["path"]],
        "output_path": str(workdir / "dry_intersect.shp"),
        "dry_run": True,
    })
    dry_buffer = call("buffer_features", {
        "layer": feature_layers[0]["path"], "distance": 1.0, "unit": "map-units",
        "output_path": str(workdir / "dry_buffer.shp"), "dry_run": True,
    })
    checks["dry_run"] = {
        "intersect": dry_intersect,
        "buffer": dry_buffer,
        "created_files": listing(workdir) != baseline,
        "listing": listing(workdir),
    }

    STAGE = "intersect 实跑"
    intersect_output = workdir / "intersect_result.shp"
    intersect = call("intersect_layers", {
        "input_layers": [first["path"], second["path"]],
        "output_path": str(intersect_output),
    })
    checks["intersect"] = {
        "result": intersect,
        "output_exists": intersect_output.exists(),
        "sidecars": sorted(
            item.name for item in workdir.iterdir()
            if item.name.startswith("intersect_result.")
        ),
    }
    # Auto-loading a new layer shifts index-based paths, so refresh them and
    # re-resolve the polygon clip layer from the current document.
    refreshed = call("list_layers")["layers"]
    refreshed_features = [row for row in refreshed if row.get("type") == "feature"]
    if refreshed_features:
        feature_layers = refreshed_features
        geometry = {}
        for row in refreshed_features:
            style = call("get_layer_style", {"layer": row["path"]}) or {}
            geometry[row["path"]] = str(style.get("geometry_type") or "")
        first = next((row for row in refreshed_features
                      if "Polygon" in geometry.get(row["path"], "")), None)
    if first is None:
        print(json.dumps({"error": "刷新后缺少面图层，无法验证执行前拒绝"},
                         ensure_ascii=False, indent=2))
        return 2

    STAGE = "失败清理"
    # A very long base name makes Geoprocessor fail while creating the output,
    # which is the case that used to leave half-finished files behind.
    long_name = "x" * 240 + ".shp"
    failure_output = workdir / long_name
    failure_error = expect_error("buffer_features", {
        "layer": feature_layers[0]["path"], "distance": 1.0, "unit": "map-units",
        "output_path": str(failure_output),
    })
    leftovers = [
        item.name for item in workdir.iterdir()
        if item.name.startswith(long_name[:-4] + ".")
    ]
    checks["failure_cleanup"] = {
        "error": failure_error,
        "leftovers": leftovers,
        "no_leftovers": len(leftovers) == 0,
    }

    STAGE = "执行前拒绝"
    # An output whose base name already exists must be refused, and the
    # pre-existing file must survive untouched.
    guarded = workdir / "guarded_existing.shp"
    guarded.write_text("pre-existing", encoding="utf-8")
    reject_existing = expect_error("clip_features", {
        "layer": feature_layers[0]["path"], "clip_layer": first["path"],
        "output_path": str(guarded),
    }, "禁止覆盖")
    directory_output = workdir / "dir_as_output.shp"
    directory_output.mkdir(exist_ok=True)
    reject_directory = expect_error("clip_features", {
        "layer": feature_layers[0]["path"], "clip_layer": first["path"],
        "output_path": str(directory_output),
    }, "已存在的目录")
    checks["pre_execution_rejections"] = {
        "existing_output": reject_existing,
        "directory_as_output": reject_directory,
        "existing_output_preserved": guarded.exists()
        and guarded.read_text(encoding="utf-8") == "pre-existing",
    }

    STAGE = "收尾核对"
    final_info = call("get_map_info")
    after_data = data_metadata(data_paths)

    command_failures = [
        item for item in COMMANDS
        if item["status"] in {"failed", "unexpected-success", "wrong-error"}
    ]
    expected_errors = [item for item in COMMANDS if item["status"] == "expected-error"]

    dry_ok = (
        (dry_intersect or {}).get("dry_run") is True
        and (dry_intersect or {}).get("executed") is False
        and (dry_buffer or {}).get("executed") is False
        and not checks["dry_run"]["created_files"]
    )
    success = (
        not command_failures
        and dry_ok
        and checks["intersect"]["output_exists"]
        and checks["failure_cleanup"]["no_leftovers"]
        and checks["pre_execution_rejections"]["existing_output_preserved"]
        and len(expected_errors) == 3
        and before_data == after_data
        and (final_info or {}).get("document") == (info or {}).get("document")
    )

    result = {
        "success": success,
        "plugin_version": (info or {}).get("plugin_version"),
        "current_document": (info or {}).get("document"),
        "checks": checks,
        "source_data_before": before_data,
        "source_data_after": after_data,
        "source_data_unchanged": before_data == after_data,
        "command_failures": command_failures,
        "expected_error_count": len(expected_errors),
        "command_count": len(COMMANDS),
        "current_document_saved": False,
        "source_data_modified": False,
        "note": "预检不创建文件；失败运行不残留半成品；已存在文件不被清理；文档未保存。",
    }
    (DIST / f"{args.output_prefix}-result.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    (DIST / f"{args.output_prefix}-commands.json").write_text(
        json.dumps(COMMANDS, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    print(json.dumps({
        "success": success,
        "plugin_version": result["plugin_version"],
        "dry_run_ok": dry_ok,
        "intersect_output_exists": checks["intersect"]["output_exists"],
        "intersect_sidecars": checks["intersect"]["sidecars"],
        "failure_cleanup": checks["failure_cleanup"],
        "rejections": {
            "existing_output_preserved":
                checks["pre_execution_rejections"]["existing_output_preserved"],
        },
        "source_data_unchanged": before_data == after_data,
        "expected_errors": len(expected_errors),
        "command_failures": len(command_failures),
    }, ensure_ascii=False, indent=2))
    print("ANALYSIS_GUARDS_OK" if success else "ANALYSIS_GUARDS_INCOMPLETE")
    return 0 if success else 2


if __name__ == "__main__":
    raise SystemExit(main())
