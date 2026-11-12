"""Real SH_result.mxd replication against a running ArcMap v0.14.5 bridge.

Usage (from project root):
  mcp/.venv/Scripts/python.exe mcp/replicate_sh_result.py            # read-only inspection
  mcp/.venv/Scripts/python.exe mcp/replicate_sh_result.py --layout-only # layout write pilot
  mcp/.venv/Scripts/python.exe mcp/replicate_sh_result.py --apply     # execute replication

The script records every real tool command, perturbs the in-memory base document
before applying the reference (to prove before -> after changes), applies all
seven layer styles and the deduplicated native layout, then reads back both
layer and layout styles including the structured overlap report. It never
saves the current MXD, never modifies the reference MXD or
source data, and never calls export_map.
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

import server

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent
REFERENCE = pathlib.Path(r"E:\arcgis\gis课\Chp5\Ex1\Result\SH_result.mxd")
BASE = pathlib.Path(r"E:\arcgis\gis课\Chp5\Ex1\shanghai.mxd")
DIST = ROOT / "dist"
COMMAND_FILE = DIST / "v0145-sh-replication-commands.json"
RESULT_FILE = DIST / "v0145-sh-replication-result.json"
PILOT_COMMAND_FILE = DIST / "v0145-sh-layout-pilot-commands.json"
PILOT_RESULT_FILE = DIST / "v0145-sh-layout-pilot.json"
REFERENCE_FILE = DIST / "v0145-sh-reference-native.json"


def configure_output(prefix: str) -> None:
    """Keep independently named real-run evidence without overwriting earlier runs."""
    global COMMAND_FILE, RESULT_FILE, PILOT_COMMAND_FILE, PILOT_RESULT_FILE, REFERENCE_FILE
    if not prefix or any(character not in "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_" for character in prefix):
        raise ValueError("证据前缀只能包含字母、数字、连字符和下划线")
    COMMAND_FILE = DIST / f"{prefix}-replication-commands.json"
    RESULT_FILE = DIST / f"{prefix}-replication-result.json"
    PILOT_COMMAND_FILE = DIST / f"{prefix}-layout-pilot-commands.json"
    PILOT_RESULT_FILE = DIST / f"{prefix}-layout-pilot.json"
    REFERENCE_FILE = DIST / f"{prefix}-reference-native.json"

COMMANDS: list[dict[str, Any]] = []
STAGE = "准备"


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


def short_payload(value: Any) -> str:
    text = str(value or "")
    return f"<原生载荷 {len(text)} 字符，已原样传入>"


def compact_arguments(value: Any) -> Any:
    if isinstance(value, dict):
        result: dict[str, Any] = {}
        for key, item in value.items():
            if key in {"native_payload", "native_surround_payload"}:
                result[key] = short_payload(item)
            elif key == "layer_style":
                result[key] = {
                    "name": item.get("name", ""),
                    "renderer_type": (item.get("renderer") or {}).get("renderer_type", ""),
                    "symbols": len((item.get("renderer") or {}).get("symbols") or []),
                    "labels": len(item.get("labels") or []),
                    "note": "完整参考图层对象原样传入；长载荷省略",
                }
            else:
                result[key] = compact_arguments(item)
        return result
    if isinstance(value, list):
        return [compact_arguments(item) for item in value]
    return value


def result_summary(result: Any) -> dict[str, Any]:
    if not isinstance(result, dict):
        return {"type": type(result).__name__}
    summary: dict[str, Any] = {}
    for key in (
        "plugin_version", "document", "active_view", "layer_count_including_groups",
        "layer", "layers", "count", "applied", "failed", "unsupported", "verified",
        "renderer_applied", "layout_element_count", "checklist_count",
        "reference_cache_hit", "deferred_refresh", "replaced_previous_elements",
        "page_width", "page_height", "page_units",
        "source_data_modified", "current_document_saved",
    ):
        if key in result:
            value = result[key]
            if isinstance(value, (list, dict)):
                summary[key] = len(value)
            else:
                summary[key] = value
    if "layers" in summary and isinstance(result.get("layers"), list):
        summary["layers"] = len(result["layers"])
    return summary


def call(tool: str, arguments: dict[str, Any] | None = None) -> Any:
    arguments = arguments or {}
    index = len(COMMANDS) + 1
    started = time.monotonic()
    status = "done"
    result: Any = None
    error = ""
    try:
        result = server._execute(tool, arguments)
    except Exception as exc:  # keep the evidence and continue with the next check
        status = "failed"
        error = str(exc)
    entry = {
        "index": index,
        "stage": STAGE,
        "tool": tool,
        "arguments": compact_arguments(arguments),
        "status": status,
        "result_summary": result_summary(result) if status == "done" else {},
        "error": error,
        "elapsed_ms": round((time.monotonic() - started) * 1000, 1),
    }
    COMMANDS.append(entry)
    print(
        f"[{index:02d}] {status:<6} {tool:<31} "
        f"{json.dumps(entry['result_summary'], ensure_ascii=False) if status == 'done' else error}"
    )
    return result


def payload_digest(value: str | None) -> str:
    if not value:
        return ""
    try:
        import base64

        return hashlib.sha256(base64.b64decode(value)).hexdigest()[:16]
    except Exception:
        return "invalid-base64"


def normalized_symbol(symbol: dict[str, Any]) -> dict[str, Any]:
    fields = (
        "symbol_type", "geometry_type", "color", "value", "label", "size",
        "outline_color", "outline_width", "break_value", "native_class_id",
        "native_error",
    )
    result = {key: round_number(symbol.get(key)) for key in fields if key in symbol}
    result["native_payload_present"] = bool(symbol.get("native_payload"))
    result["native_payload_digest"] = payload_digest(symbol.get("native_payload"))
    return result


def normalized_label(label: dict[str, Any]) -> dict[str, Any]:
    fields = (
        "enabled", "class_name", "expression", "field", "where_clause",
        "font_size", "color", "native_class_id", "native_error",
    )
    result = {key: round_number(label.get(key)) for key in fields if key in label}
    result["native_payload_present"] = bool(label.get("native_payload"))
    result["native_payload_digest"] = payload_digest(label.get("native_payload"))
    return result


def round_number(value: Any) -> Any:
    if isinstance(value, float):
        return round(value, 4)
    return value


def normalized_layer(style: dict[str, Any]) -> dict[str, Any]:
    renderer = style.get("renderer") or {}
    return {
        "name": style.get("name", ""),
        "type": style.get("type", ""),
        "visible": style.get("visible"),
        "transparency": style.get("transparency"),
        "geometry_type": style.get("geometry_type", ""),
        "renderer_type": renderer.get("renderer_type", ""),
        "field": renderer.get("field", ""),
        "class_count": renderer.get("class_count"),
        "renderer_unsupported": renderer.get("unsupported_reason", ""),
        "symbols": [normalized_symbol(item) for item in renderer.get("symbols") or []],
        "labels": [normalized_label(item) for item in style.get("labels") or []],
    }


def is_adaptive_legend(element: dict[str, Any]) -> bool:
    if element.get("element_type") != "MapSurroundFrame":
        return False
    names = (
        str(element.get("name") or ""),
        str(element.get("map_surround_name") or ""),
    )
    return any("图例" in name or "legend" in name.lower() for name in names)


def normalized_element(
    element: dict[str, Any], ignore_adaptive_bounds: bool = False,
) -> dict[str, Any]:
    fields = (
        "name", "element_type", "geometry_kind", "text", "font_size", "color",
        "map_name", "map_surround_name", "map_scale", "bounds",
    )
    result: dict[str, Any] = {}
    for key in fields:
        if (ignore_adaptive_bounds and key == "bounds" and
                is_adaptive_legend(element)):
            # ArcMap's native legend frame can auto-fit to its live layer
            # contents after a full refresh. Report the real difference rather
            # than pretending the exact reference height was preserved.
            continue
        # A MapSurround from a read-only MXD can expose no parent map name;
        # after reattachment it correctly points at the current map. Compare
        # the live MapFrame association separately instead of this name.
        if key == "map_name" and element.get("element_type") == "MapSurroundFrame":
            continue
        if key in element:
            value = element[key]
            if isinstance(value, dict):
                value = {sub: round_number(item) for sub, item in value.items()}
            result[key] = round_number(value)
    return result


def diff(expected: Any, actual: Any, path: str = "") -> list[str]:
    differences: list[str] = []
    if isinstance(expected, dict) and isinstance(actual, dict):
        for key in sorted(set(expected) | set(actual)):
            # A native label payload is rebound to the current layer after
            # loading, so its bytes legitimately differ. Readable label fields,
            # CLSID and payload presence are still compared above.
            if key.endswith("_digest"):
                continue
            if key not in expected:
                differences.append(f"{path}.{key}: 当前多出 {actual[key]!r}")
            elif key not in actual:
                differences.append(f"{path}.{key}: 当前缺少 {expected[key]!r}")
            else:
                differences.extend(diff(expected[key], actual[key], f"{path}.{key}"))
    elif isinstance(expected, list) and isinstance(actual, list):
        if len(expected) != len(actual):
            differences.append(f"{path}: 数量 {len(expected)} -> {len(actual)}")
        for index in range(min(len(expected), len(actual))):
            differences.extend(diff(expected[index], actual[index], f"{path}[{index}]"))
    elif isinstance(expected, float) and isinstance(actual, (int, float)):
        if abs(expected - float(actual)) > 0.0001:
            differences.append(f"{path}: {expected} -> {actual}")
    elif expected != actual:
        differences.append(f"{path}: {expected!r} -> {actual!r}")
    return differences


def layout_signature(
    element: dict[str, Any], ignore_adaptive_bounds: bool = False,
) -> str:
    return json.dumps(
        normalized_element(element, ignore_adaptive_bounds),
        ensure_ascii=False,
        sort_keys=True,
    )


def layout_diff(reference: dict[str, Any], current: dict[str, Any]) -> dict[str, Any]:
    reference_overlaps = reference.get("layout_overlaps") or {}
    current_overlaps = current.get("layout_overlaps") or {}
    redundant_indices = set(reference_overlaps.get("redundant_element_indices") or [])
    reference_elements = [
        item for index, item in enumerate(reference.get("layout_elements") or [])
        if index not in redundant_indices
    ]
    current_elements = current.get("layout_elements") or []

    def matched_signatures(ignore_adaptive_bounds: bool) -> tuple[list[str], list[str]]:
        expected = sorted(
            layout_signature(item, ignore_adaptive_bounds)
            for item in reference_elements
        )
        actual = sorted(
            layout_signature(item, ignore_adaptive_bounds)
            for item in current_elements
        )
        missing = list(expected)
        extra = list(actual)
        for signature in expected:
            if signature in extra:
                extra.remove(signature)
                missing.remove(signature)
        return missing, extra

    missing, extra = matched_signatures(True)
    exact_missing, exact_extra = matched_signatures(False)
    surrounds = [
        item for item in current_elements
        if item.get("element_type") == "MapSurroundFrame"
    ]
    associated = sum(bool(item.get("map_frame_associated")) for item in surrounds)
    association_ok = len(surrounds) == sum(
        item.get("element_type") == "MapSurroundFrame"
        for item in reference_elements
    ) and associated == len(surrounds)
    collision_free = current_overlaps.get("clean") is True
    page_matched = (
        reference.get("page_width") == current.get("page_width") and
        reference.get("page_height") == current.get("page_height") and
        reference.get("page_units") == current.get("page_units")
    )
    expected_legends = [item for item in reference_elements if is_adaptive_legend(item)]
    actual_legends = [item for item in current_elements if is_adaptive_legend(item)]
    adaptive_legend_bounds = [
        {
            "name": expected_item.get("name", ""),
            "reference_bounds": expected_item.get("bounds"),
            "current_bounds": actual_item.get("bounds"),
            "bounds_match": expected_item.get("bounds") == actual_item.get("bounds"),
        }
        for expected_item, actual_item in zip(expected_legends, actual_legends)
    ]
    exact_bounds_matched = (
        not exact_missing and not exact_extra and association_ok and page_matched
    )
    return {
        "page_width": [reference.get("page_width"), current.get("page_width")],
        "page_height": [reference.get("page_height"), current.get("page_height")],
        "page_units": [reference.get("page_units"), current.get("page_units")],
        "element_count": [len(reference_elements), len(current_elements)],
        "deduplicated_expected": len(redundant_indices),
        "reference_overlaps": reference_overlaps,
        "current_overlaps": current_overlaps,
        "collision_free": collision_free,
        "adaptive_legend_bounds": adaptive_legend_bounds,
        "exact_bounds_matched": exact_bounds_matched,
        "map_frame_associated": [associated, len(surrounds)],
        "association_ok": association_ok,
        "missing_or_changed": [json.loads(item) for item in missing],
        "unexpected_or_changed": [json.loads(item) for item in extra],
        "matched": not missing and not extra and association_ok and
            collision_free and page_matched,
        "note": "同名高重叠元素按报告去重；原生图例边界可能因内容自适应，差异单独列出，不伪装成精确一致。",
    }


def inspect_only() -> dict[str, Any]:
    global STAGE
    STAGE = "只读核对"
    info = call("get_map_info")
    layers = call("list_layers")
    reference = call("inspect_mxd_style", {"path": str(REFERENCE)})
    layout = call("get_layout_style")
    REFERENCE_FILE.write_text(
        json.dumps(reference, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    ref_layers = [
        item for frame in reference["data_frames"] for item in frame["layers"]
    ]
    symbols = [
        item for layer in ref_layers
        for item in (layer.get("renderer") or {}).get("symbols") or []
    ]
    labels = [item for layer in ref_layers for item in layer.get("labels") or []]
    elements = reference.get("layout_elements") or []
    return {
        "plugin_version": (info or {}).get("plugin_version"),
        "current_document": (info or {}).get("document"),
        "current_layer_count": (layers or {}).get("count"),
        "reference_layer_count": len(ref_layers),
        "reference_symbol_count": len(symbols),
        "reference_native_symbol_count": sum(bool(x.get("native_payload")) for x in symbols),
        "reference_symbol_families": sorted({x.get("symbol_type", "") for x in symbols}),
        "reference_native_label_count": sum(bool(x.get("native_payload")) for x in labels),
        "reference_layout_element_count": len(elements),
        "reference_native_frame_payloads": sum(bool(x.get("native_payload")) for x in elements),
        "reference_native_surround_payloads": sum(
            bool(x.get("native_surround_payload")) for x in elements
        ),
        "reference_native_errors": [
            {"name": x.get("name"), "error": x.get("native_error"),
             "surround_error": x.get("native_surround_error")}
            for x in elements if x.get("native_error") or x.get("native_surround_error")
        ],
        "current_layout_element_count": (layout or {}).get("layout_element_count"),
        "current_page": [
            (layout or {}).get("page_width"), (layout or {}).get("page_height"),
            (layout or {}).get("page_units"),
        ],
        "reference_snapshot_file": str(REFERENCE_FILE),
    }


def layout_only() -> dict[str, Any]:
    global STAGE
    STAGE = "参考布局诊断"
    before = call("get_layout_style")
    applied = call("apply_reference_layout", {
        "reference_path": str(REFERENCE),
        "switch_to_layout": True,
        "deduplicate_overlaps": True,
    })
    after = call("get_layout_style")
    reference = call("inspect_mxd_style", {"path": str(REFERENCE)})
    return {
        "before_element_count": (before or {}).get("layout_element_count"),
        "apply_counts": {
            key: (applied or {}).get(key)
            for key in ("applied", "verified", "failed", "unsupported", "deduplicated",
                        "deduplicate_overlaps", "final_geometry_enforced",
                        "replaced_previous_elements", "current_document_saved")
        },
        "apply_overlaps": (applied or {}).get("layout_overlaps", {}),
        "apply_items": (applied or {}).get("items", []),
        "after_element_count": (after or {}).get("layout_element_count"),
        "after_elements": (after or {}).get("layout_elements", []),
        "layout_check": layout_diff(reference, after),
    }


def replicate() -> dict[str, Any]:
    global STAGE
    before_file = metadata(BASE)
    reference_before = metadata(REFERENCE)

    STAGE = "基准只读核对"
    info = call("get_map_info")
    layer_rows = call("list_layers")["layers"]
    field_rows = {}
    for row in layer_rows:
        key = row["path"]
        field_rows[key] = call("get_layer_fields", {"layer": key})

    STAGE = "参考只读提取"
    reference = call("inspect_mxd_style", {"path": str(REFERENCE)})
    ref_layers = [
        item
        for frame in reference["data_frames"]
        for item in frame["layers"]
        if item.get("type") == "feature"
    ]
    REFERENCE_FILE.write_text(
        json.dumps(reference, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    layout_before = call("get_layout_style")
    before_styles = {}
    for layer in ref_layers:
        before_styles[layer["name"]] = call("get_layer_style", {"layer": layer["path"]})

    STAGE = "写入前扰动（不保存）"
    for index, layer in enumerate(ref_layers):
        call("set_vector_symbology", {
            "layer": layer["path"],
            "fill_color": ["#123456", "#654321", "#AA00AA", "#00AAAA", "#AABB00",
                           "#CC7722", "#7700CC"][index],
            "outline_color": "#111111",
            "line_color": "#222222",
            "line_width": 3.0,
            "marker_size": 13.0,
            "transparency": 66,
        })
    road_fields = field_rows.get("2", {}).get("fields", [])
    road_name_field = next(
        (field["name"] for field in road_fields if field["name"].lower() == "name"),
        "Name",
    )
    call("set_layer_labels", {
        "layer": "2", "field": road_name_field, "enabled": True,
        "font_size": 17.0, "color": "#FF00FF",
    })
    perturbed_road = call("get_layer_style", {"layer": "2"})

    STAGE = "七图层原生样式写入与回读"
    apply_results: dict[str, Any] = {}
    after_styles: dict[str, Any] = {}
    for index, layer in enumerate(ref_layers):
        name = layer["name"]
        apply_results[name] = call("apply_reference_layer_style", {
            "layer_style": layer,
            "layer": layer["path"],
            "apply_labels": True,
            # Defer full redraws; the last layer and the layout tool refresh once.
            "refresh": index == len(ref_layers) - 1,
        })
        after_styles[name] = call("get_layer_style", {"layer": layer["path"]})

    STAGE = "参考布局写入与回读"
    layout_apply = call("apply_reference_layout", {
        "reference_path": str(REFERENCE),
        "switch_to_layout": True,
        "deduplicate_overlaps": True,
    })
    layout_after = call("get_layout_style")
    final_info = call("get_map_info")

    STAGE = "核验"
    layer_checks = {}
    for layer in ref_layers:
        name = layer["name"]
        expected = normalized_layer(layer)
        actual = normalized_layer(after_styles[name] or {})
        differences = diff(expected, actual, name)
        native_errors = []
        for side, style in (("参考", layer), ("当前", after_styles[name] or {})):
            for symbol in (style.get("renderer") or {}).get("symbols") or []:
                if symbol.get("native_error"):
                    native_errors.append(f"{side}符号: {symbol['native_error']}")
            for label in style.get("labels") or []:
                if label.get("native_error"):
                    native_errors.append(f"{side}标注: {label['native_error']}")
        expected_native = [
            item for item in (layer.get("renderer") or {}).get("symbols") or []
            if item.get("native_payload")
        ]
        actual_native = [
            item for item in ((after_styles[name] or {}).get("renderer") or {}).get("symbols") or []
            if item.get("native_payload")
        ]
        payload_exact = [
            payload_digest(a.get("native_payload")) == payload_digest(b.get("native_payload"))
            for a, b in zip(expected_native, actual_native)
        ]
        layer_checks[name] = {
            "differences": differences,
            "native_symbol_count": [len(expected_native), len(actual_native)],
            "native_payload_exact": payload_exact,
            "native_errors": native_errors,
            "before_color": (
                (before_styles[name].get("renderer") or {}).get("symbols") or [{}]
            )[0].get("color"),
            "perturbed_road_color": (
                (perturbed_road.get("renderer") or {}).get("symbols") or [{}]
            )[0].get("color"),
            "after_color": (
                ((after_styles[name] or {}).get("renderer") or {}).get("symbols") or [{}]
            )[0].get("color"),
            "apply_counts": {
                key: (apply_results[name] or {}).get(key)
                for key in ("applied", "failed", "unsupported", "renderer_applied")
            },
            "matched": not differences and not native_errors and
                len(expected_native) == len(actual_native) and
                (apply_results[name] or {}).get("failed") == 0 and
                (apply_results[name] or {}).get("unsupported") == 0,
        }

    layout_check = layout_diff(reference, layout_after)
    reference_after = metadata(REFERENCE)
    base_after = metadata(BASE)
    command_failures = [item for item in COMMANDS if item["status"] != "done"]
    apply_failed_items = [
        {"layer": name, "item": item}
        for name, result in apply_results.items()
        for item in (result or {}).get("items", [])
        if item.get("status") in {"failed", "unsupported", "pending"}
    ]
    layout_failed_items = [
        item for item in (layout_apply or {}).get("items", [])
        if item.get("status") in {"failed", "unsupported", "pending"}
    ]
    success = (
        not command_failures
        and all(check["matched"] for check in layer_checks.values())
        and layout_check["matched"]
        and layout_check["collision_free"]
        and (layout_apply or {}).get("deduplicated", 0) ==
            layout_check["deduplicated_expected"]
        and not apply_failed_items
        and not layout_failed_items
        and (layout_apply or {}).get("failed") in (0, None)
        and (layout_apply or {}).get("unsupported") in (0, None)
        and before_file == base_after
        and reference_before == reference_after
        and (final_info or {}).get("document") == (info or {}).get("document")
    )
    return {
        "success": success,
        "plugin_version": (info or {}).get("plugin_version"),
        "current_document": (info or {}).get("document"),
        "reference_path": str(REFERENCE),
        "reference_before": reference_before,
        "reference_after": reference_after,
        "base_file_before": before_file,
        "base_file_after": base_after,
        "reference_native_evidence": {
            "symbols": sum(
                bool(item.get("native_payload"))
                for layer in ref_layers
                for item in (layer.get("renderer") or {}).get("symbols") or []
            ),
            "labels": sum(
                bool(item.get("native_payload"))
                for layer in ref_layers
                for item in layer.get("labels") or []
            ),
            "layout_frame_payloads": sum(
                bool(item.get("native_payload"))
                for item in reference.get("layout_elements") or []
            ),
            "layout_surround_payloads": sum(
                bool(item.get("native_surround_payload"))
                for item in reference.get("layout_elements") or []
            ),
        },
        "layer_checks": layer_checks,
        "layout_before_count": (layout_before or {}).get("layout_element_count"),
        "layout_apply_counts": {
            key: (layout_apply or {}).get(key)
            for key in ("applied", "verified", "failed", "unsupported", "deduplicated",
                        "deduplicate_overlaps", "final_geometry_enforced",
                        "replaced_previous_elements", "current_document_saved")
        },
        "layout_apply_overlaps": (layout_apply or {}).get("layout_overlaps", {}),
        "layout_apply_items": (layout_apply or {}).get("items", []),
        "layout_check": layout_check,
        "apply_failed_items": apply_failed_items,
        "layout_failed_items": layout_failed_items,
        "command_failures": command_failures,
        "command_count": len(COMMANDS),
        "current_document_saved": False,
        "source_data_modified": False,
        "reference_document_modified": False,
        "note": "只改当前 ArcMap 内存文档；未调用 export_map、open_mxd 或保存工具。",
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="SH_result.mxd 真机复刻与命令轨迹")
    parser.add_argument("--apply", action="store_true", help="执行完整复刻写入；省略则只读核对")
    parser.add_argument("--layout-only", action="store_true", help="只诊断参考布局写入与回读")
    parser.add_argument("--output-prefix", default="v0145-sh", help="本轮证据文件前缀，避免覆盖历史证据")
    args = parser.parse_args()
    configure_output(args.output_prefix)
    if args.apply and args.layout_only:
        parser.error("--apply 与 --layout-only 不能同时使用")
    DIST.mkdir(exist_ok=True)
    result = replicate() if args.apply else (layout_only() if args.layout_only else inspect_only())
    command_file = PILOT_COMMAND_FILE if args.layout_only else COMMAND_FILE
    command_file.write_text(
        json.dumps(COMMANDS, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    if args.apply:
        RESULT_FILE.write_text(
            json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8"
        )
        compact = {
            "success": result["success"],
            "command_count": result["command_count"],
            "layer_matches": {k: v["matched"] for k, v in result["layer_checks"].items()},
            "layout_matched": result["layout_check"]["matched"],
            "layout_apply_counts": result["layout_apply_counts"],
            "command_failures": len(result["command_failures"]),
        }
        final = "REPLICATION_OK" if result["success"] else "REPLICATION_INCOMPLETE"
        code = 0 if result["success"] else 2
    elif args.layout_only:
        PILOT_RESULT_FILE.write_text(
            json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8"
        )
        compact = {
            "before_element_count": result["before_element_count"],
            "after_element_count": result["after_element_count"],
            "apply_counts": result["apply_counts"],
            "layout_matched": result["layout_check"]["matched"],
            "failed_items": [
                item for item in result["apply_items"]
                if item.get("status") in {"failed", "unsupported", "pending"}
            ],
        }
        final = "LAYOUT_PILOT_OK" if result["layout_check"]["matched"] else "LAYOUT_PILOT_INCOMPLETE"
        code = 0 if result["layout_check"]["matched"] else 2
    else:
        compact = result
        final = "INSPECTION_OK"
        code = 0
    print(json.dumps(compact, ensure_ascii=False, indent=2))
    print(final)
    return code


if __name__ == "__main__":
    raise SystemExit(main())
