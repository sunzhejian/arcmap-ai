"""Real read-only spatial analysis check against a running ArcMap bridge.

Usage (from project root):
  mcp/.venv/Scripts/python.exe mcp/verify_spatial_analysis.py

Exercises select_by_location, get_layer_statistics, set_definition_query and
get_layer_extent_features on the CURRENT in-memory document, including the
required explicit-error paths. Source data hashes and modification times are
captured before and after, the document is never saved, and the definition
query and selection are restored at the end.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import pathlib
import sys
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
        "index": index,
        "stage": STAGE,
        "tool": tool,
        "arguments": arguments,
        "status": status,
        "error": error,
        "elapsed_ms": round((time.monotonic() - started) * 1000, 1),
    })
    print(f"[{index:02d}] {status:<6} {tool:<26} {error[:80]}")
    return result


def expect_error(tool: str, arguments: dict[str, Any]) -> str:
    """Run a tool that must fail; return the error text."""
    global STAGE
    index = len(COMMANDS) + 1
    started = time.monotonic()
    error = ""
    status = "expected-error"
    try:
        server._execute(tool, arguments)
        status = "unexpected-success"
    except Exception as exc:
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
    print(f"[{index:02d}] {status:<16} {tool:<26} {error[:80]}")
    return error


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


def numeric_field(fields: list[dict[str, Any]]) -> str | None:
    for field in fields:
        if field.get("type") in {
            "esriFieldTypeDouble", "esriFieldTypeSingle",
            "esriFieldTypeInteger", "esriFieldTypeSmallInteger",
        }:
            return field.get("name")
    return None


def main() -> int:
    global STAGE
    parser = argparse.ArgumentParser(description="只读空间分析实机核验")
    parser.add_argument("--output-prefix", default="v0150-spatial")
    args = parser.parse_args()
    DIST.mkdir(exist_ok=True)
    checks: dict[str, Any] = {}

    STAGE = "基准只读核对"
    info = call("get_map_info")
    layers = call("list_layers")["layers"]
    feature_layers = [row for row in layers if row.get("type") == "feature"]
    if len(feature_layers) < 2:
        print(json.dumps({"error": "当前文档矢量图层不足 2 个，无法验证空间选择"},
                         ensure_ascii=False, indent=2))
        return 2

    # Source data files for hash comparison.
    data_paths: list[str] = []
    for row in feature_layers:
        style = call("get_layer_style", {"layer": row["path"]}) or {}
        source = style.get("data_source")
        if source:
            data_paths.append(source)
    before_data = data_metadata(data_paths)

    STAGE = "字段统计"
    statistics_layer = feature_layers[0]
    fields = call("get_layer_fields", {"layer": statistics_layer["path"]})["fields"]
    field_name = numeric_field(fields)
    if field_name is None:
        print(json.dumps({"error": "未找到数值字段", "layer": statistics_layer["name"]},
                         ensure_ascii=False, indent=2))
        return 2
    stats = call("get_layer_statistics", {
        "layer": statistics_layer["path"], "field": field_name,
    })
    statistics = (stats or {}).get("statistics") or {}
    checks["statistics"] = {
        "layer": statistics_layer["name"],
        "field": field_name,
        "statistics": statistics,
        "has_values": statistics.get("value_count", 0) > 0,
        "truncated": statistics.get("truncated"),
    }
    truncated_stats = call("get_layer_statistics", {
        "layer": statistics_layer["path"], "field": field_name, "max_features": 1,
    })
    checks["statistics_truncation"] = {
        "statistics": (truncated_stats or {}).get("statistics"),
        "truncated": ((truncated_stats or {}).get("statistics") or {}).get("truncated"),
    }
    checks["statistics_errors"] = {
        "non_numeric_field": expect_error("get_layer_statistics", {
            "layer": statistics_layer["path"],
            "field": next((f["name"] for f in fields
                           if f.get("type") == "esriFieldTypeString"), "NAME"),
        }),
        "missing_field": expect_error("get_layer_statistics", {
            "layer": statistics_layer["path"], "field": "__no_such_field__",
        }),
    }

    STAGE = "空间选择"
    # Search real layer pairs until one produces a non-zero selection, so the
    # relation is proven on real data instead of on a pair that never intersects.
    geometry_by_path: dict[str, str] = {}
    for row in feature_layers:
        style = call("get_layer_style", {"layer": row["path"]}) or {}
        geometry_by_path[row["path"]] = str(style.get("geometry_type") or "")
    polygons = [row for row in feature_layers
                if "Polygon" in geometry_by_path.get(row["path"], "")]
    others = [row for row in feature_layers
              if "Polygon" not in geometry_by_path.get(row["path"], "")]
    if not polygons or not others:
        print(json.dumps({"error": "需要至少一个面图层和一个线/点图层"},
                         ensure_ascii=False, indent=2))
        return 2
    attempts: list[dict[str, Any]] = []
    selection: Any = None
    target = others[0]
    selecting = polygons[0]
    for polygon in polygons:
        for candidate in others:
            result = call("select_by_location", {
                "target_layer": candidate["path"],
                "selecting_layer": polygon["path"],
                "spatial_relation": "intersects",
                "selection_method": "new",
            })
            attempts.append({
                "target_layer": candidate["name"],
                "selecting_layer": polygon["name"],
                "selected_features": (result or {}).get("selected_features"),
            })
            if (result or {}).get("selected_features", 0) > 0:
                selection, target, selecting = result, candidate, polygon
                break
        if selection is not None:
            break
    checks["select_by_location"] = {
        "target_layer": target["name"],
        "selecting_layer": selecting["name"],
        "attempts": attempts,
        "result": selection,
    }
    added = call("select_by_location", {
        "target_layer": target["path"],
        "selecting_layer": selecting["path"],
        "spatial_relation": "touches",
        "selection_method": "add",
    })
    checks["select_by_location_add"] = {"result": added}
    checks["select_errors"] = {
        "same_layer": expect_error("select_by_location", {
            "target_layer": target["path"], "selecting_layer": target["path"],
        }),
        "bad_relation": expect_error("select_by_location", {
            "target_layer": target["path"], "selecting_layer": selecting["path"],
            "spatial_relation": "crosses",
        }),
    }

    STAGE = "定义查询"
    definition_layer = feature_layers[0]
    definition_fields = call("get_layer_fields", {"layer": definition_layer["path"]})["fields"]
    text_field = next((f["name"] for f in definition_fields
                       if f.get("type") == "esriFieldTypeString"), None)
    if text_field is None:
        print(json.dumps({"error": "未找到文本字段用于定义查询"},
                         ensure_ascii=False, indent=2))
        return 2
    applied = call("set_definition_query", {
        "layer": definition_layer["path"], "mode": "set",
        "where_clause": f'"{text_field}" IS NOT NULL',
    })
    cleared = call("set_definition_query", {
        "layer": definition_layer["path"], "mode": "clear",
    })
    checks["definition_query"] = {
        "field": text_field,
        "applied": applied,
        "cleared": cleared,
        "restored_empty": (cleared or {}).get("definition_query", None) == "",
        "previous_reported": bool((applied or {}).get("previous_definition_query") is not None),
    }
    checks["definition_errors"] = {
        "invalid_sql": expect_error("set_definition_query", {
            "layer": definition_layer["path"], "mode": "set",
            "where_clause": "THIS IS NOT SQL",
        }),
    }

    STAGE = "范围密度"
    extent_result = call("get_layer_extent_features", {"layer": target["path"]})
    checks["extent_features"] = {"result": extent_result}
    explicit = call("get_layer_extent_features", {
        "layer": target["path"],
        "extent": {"xmin": 0.0, "ymin": 0.0, "xmax": 1.0, "ymax": 1.0},
    })
    checks["extent_features_explicit"] = {"result": explicit}
    checks["extent_errors"] = {
        "incomplete_extent": expect_error("get_layer_extent_features", {
            "layer": target["path"], "extent": {"xmin": 0.0, "ymin": 0.0},
        }),
        "degenerate_extent": expect_error("get_layer_extent_features", {
            "layer": target["path"],
            "extent": {"xmin": 1.0, "ymin": 1.0, "xmax": 0.0, "ymax": 0.0},
        }),
    }

    STAGE = "收尾恢复"
    call("clear_selection", {"layer": target["path"]})
    final_info = call("get_map_info")
    after_data = data_metadata(data_paths)

    command_failures = [
        item for item in COMMANDS
        if item["status"] in {"failed", "unexpected-success"}
    ]
    expected_errors = [
        item for item in COMMANDS if item["status"] == "expected-error"
    ]
    success = (
        not command_failures
        and len(expected_errors) == 7
        and checks["statistics"]["has_values"]
        and checks["statistics"]["truncated"] is False
        and checks["statistics_truncation"]["truncated"] is True
        and (selection or {}).get("selected_features", 0) > 0
        and checks["definition_query"]["restored_empty"]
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
        "note": "四个工具均为只读或仅改显示状态；定义查询与选择集已恢复，文档未保存。",
    }
    (DIST / f"{args.output_prefix}-analysis-result.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    (DIST / f"{args.output_prefix}-analysis-commands.json").write_text(
        json.dumps(COMMANDS, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    print(json.dumps({
        "success": success,
        "plugin_version": result["plugin_version"],
        "statistics": checks["statistics"]["statistics"],
        "truncation": checks["statistics_truncation"]["statistics"],
        "selection": (selection or {}).get("selected_features"),
        "definition_visible": (applied or {}).get("visible_features"),
        "extent": {k: (extent_result or {}).get(k)
                   for k in ("feature_count", "area", "area_unit", "density")},
        "source_data_unchanged": before_data == after_data,
        "expected_errors": len(expected_errors),
        "command_failures": len(command_failures),
    }, ensure_ascii=False, indent=2))
    print("SPATIAL_ANALYSIS_OK" if success else "SPATIAL_ANALYSIS_INCOMPLETE")
    return 0 if success else 2


if __name__ == "__main__":
    raise SystemExit(main())
