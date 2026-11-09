"""Measure real ArcMap bridge performance and work-loop responsiveness.

Run from project root with the MCP virtual environment:
  mcp/.venv/Scripts/python.exe mcp/performance_test.py --label v0142-baseline

Read-only calls are repeated to get mean/P95/max. One reference layer write and
one reference layout write are included to measure actual work, not just health
pings. Writes stay in the current in-memory document and are never saved.
"""
from __future__ import annotations

import argparse
import csv
import io
import json
import pathlib
import statistics
import subprocess
import time
import urllib.request
from typing import Any

import server

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent
DIST = ROOT / "dist"
REFERENCE = pathlib.Path(r"E:\arcgis\gis课\Chp5\Ex1\Result\SH_result.mxd")
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def percentile(values: list[float], fraction: float) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    index = min(len(ordered) - 1, max(0, int(len(ordered) * fraction + 0.999999) - 1))
    return round(ordered[index], 2)


def memory_mb(pid: int) -> float:
    result = subprocess.run(
        ["tasklist", "/FI", f"PID eq {pid}", "/FO", "CSV", "/NH"],
        capture_output=True, check=False,
    )
    text = result.stdout.decode("mbcs", errors="replace")
    for row in csv.reader(io.StringIO(text)):
        if len(row) >= 5:
            value = row[-1].strip(' "').replace(",", "").replace("K", "").strip()
            try:
                return round(float(value) / 1024.0, 2)
            except ValueError:
                pass
    return 0.0


def health_call() -> float:
    state = server._state()
    request = urllib.request.Request(
        f"http://{state.get('host', '127.0.0.1')}:{state['port']}/health",
        headers={"X-ArcMapAI-Token": state["token"]},
    )
    started = time.perf_counter()
    with OPENER.open(request, timeout=10) as response:
        data = json.loads(response.read().decode("utf-8"))
    elapsed = (time.perf_counter() - started) * 1000
    if not data.get("ok"):
        raise RuntimeError("health returned not ok")
    return elapsed


def measure(tool: str, arguments: dict[str, Any], count: int) -> dict[str, Any]:
    durations: list[float] = []
    bytes_values: list[int] = []
    failures: list[str] = []
    for _ in range(count):
        started = time.perf_counter()
        try:
            result = server._execute(tool, arguments)
            durations.append((time.perf_counter() - started) * 1000)
            bytes_values.append(len(json.dumps(result, ensure_ascii=False).encode("utf-8")))
        except Exception as exc:
            durations.append((time.perf_counter() - started) * 1000)
            failures.append(str(exc))
    return {
        "count": count,
        "failures": len(failures),
        "failure_sample": failures[:2],
        "mean_ms": round(statistics.mean(durations), 2) if durations else 0.0,
        "p95_ms": percentile(durations, 0.95),
        "max_ms": round(max(durations), 2) if durations else 0.0,
        "total_ms": round(sum(durations), 2),
        "mean_response_bytes": round(statistics.mean(bytes_values), 0) if bytes_values else 0,
    }


def measure_health(count: int) -> dict[str, Any]:
    durations: list[float] = []
    failures: list[str] = []
    for _ in range(count):
        try:
            durations.append(health_call())
        except Exception as exc:
            failures.append(str(exc))
    return {
        "count": count,
        "failures": len(failures),
        "failure_sample": failures[:2],
        "mean_ms": round(statistics.mean(durations), 2) if durations else 0.0,
        "p95_ms": percentile(durations, 0.95),
        "max_ms": round(max(durations), 2) if durations else 0.0,
        "total_ms": round(sum(durations), 2),
        "mean_response_bytes": 0,
    }


def trace_summary(path: pathlib.Path) -> dict[str, Any]:
    if not path.exists():
        return {"available": False, "path": str(path)}
    rows = json.loads(path.read_text(encoding="utf-8"))
    durations = [float(row.get("elapsed_ms", 0)) for row in rows]
    return {
        "available": True,
        "path": str(path),
        "command_count": len(rows),
        "failed_commands": sum(row.get("status") != "done" for row in rows),
        "total_ms": round(sum(durations), 2),
        "mean_ms": round(statistics.mean(durations), 2) if durations else 0.0,
        "p95_ms": percentile(durations, 0.95),
        "max_ms": round(max(durations), 2) if durations else 0.0,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="ArcMap AI 实机性能测量")
    parser.add_argument("--label", default="performance")
    parser.add_argument("--trace", default="dist/v0142-sh-replication-commands.json")
    parser.add_argument("--defer-refresh", action="store_true",
                        help="连续图层写入时仅最后一次刷新视图")
    parser.add_argument("--layout-repeats", type=int, default=1,
                        help="重复布局写入次数，用于验证幂等性和稳定耗时")
    args = parser.parse_args()
    DIST.mkdir(exist_ok=True)
    state = server._state()
    pid = int(state.get("process_id", 0))
    info = server._execute("get_map_info")
    bridge_health = server._request("GET", "health")
    memory_before = memory_mb(pid)
    started = time.perf_counter()

    scenarios: dict[str, Any] = {}
    scenarios["health"] = measure_health(10)
    scenarios["get_map_info"] = measure("get_map_info", {}, 50)
    scenarios["list_layers"] = measure("list_layers", {}, 10)
    scenarios["get_layer_style"] = measure("get_layer_style", {"layer": "区县界面"}, 14)
    scenarios["get_layout_style"] = measure("get_layout_style", {}, 10)
    scenarios["inspect_mxd_style"] = measure(
        "inspect_mxd_style", {"path": str(REFERENCE)}, 10
    )

    reference = server._execute("inspect_mxd_style", {"path": str(REFERENCE)})
    layers = [
        item for frame in reference["data_frames"] for item in frame["layers"]
        if item.get("type") == "feature"
    ]
    write_durations: list[float] = []
    write_failures = 0
    write_counts: list[int] = []
    for index, layer in enumerate(layers):
        call_started = time.perf_counter()
        refresh = not args.defer_refresh or index == len(layers) - 1
        try:
            result = server._execute("apply_reference_layer_style", {
                "layer_style": layer,
                "layer": layer["path"],
                "apply_labels": True,
                "refresh": refresh,
            })
            write_durations.append((time.perf_counter() - call_started) * 1000)
            write_counts.append(int(result.get("applied", 0)))
            if result.get("failed") or result.get("unsupported"):
                write_failures += 1
        except Exception:
            write_durations.append((time.perf_counter() - call_started) * 1000)
            write_failures += 1
    scenarios["apply_reference_layer_style_7"] = {
        "count": len(layers),
        "deferred_refresh": bool(args.defer_refresh),
        "failures": write_failures,
        "applied_total": sum(write_counts),
        "mean_ms": round(statistics.mean(write_durations), 2) if write_durations else 0.0,
        "p95_ms": percentile(write_durations, 0.95),
        "max_ms": round(max(write_durations), 2) if write_durations else 0.0,
        "total_ms": round(sum(write_durations), 2),
    }
    layout_durations: list[float] = []
    layout_failures = 0
    layout_replaced: list[int] = []
    layout_last: dict[str, Any] = {}
    for _ in range(max(1, args.layout_repeats)):
        layout_started = time.perf_counter()
        layout_result = server._execute("apply_reference_layout", {
            "reference_path": str(REFERENCE),
            "switch_to_layout": False,
        })
        layout_durations.append((time.perf_counter() - layout_started) * 1000)
        layout_last = layout_result
        layout_replaced.append(int(layout_result.get("replaced_previous_elements", 0)))
        layout_failures += int(layout_result.get("failed", 0)) + int(
            layout_result.get("unsupported", 0))
    scenarios["apply_reference_layout"] = {
        "count": len(layout_durations),
        "failures": layout_failures,
        "applied": layout_last.get("applied"),
        "verified": layout_last.get("verified"),
        "replaced_previous_elements_per_run": layout_replaced,
        "mean_ms": round(statistics.mean(layout_durations), 2) if layout_durations else 0.0,
        "p95_ms": percentile(layout_durations, 0.95),
        "max_ms": round(max(layout_durations), 2) if layout_durations else 0.0,
        "total_ms": round(sum(layout_durations), 2),
    }
    after_layout = server._execute("get_layout_style")
    final_info = server._execute("get_map_info")
    final_health = server._request("GET", "health")
    memory_after = memory_mb(pid)
    result = {
        "label": args.label,
        "plugin_version": info.get("plugin_version"),
        "tool_count": bridge_health.get("tool_count"),
        "process_id": pid,
        "document": info.get("document"),
        "wall_clock_ms": round((time.perf_counter() - started) * 1000, 2),
        "working_set_mb": [memory_before, memory_after],
        "scenarios": scenarios,
        "final_layout_element_count": after_layout.get("layout_element_count"),
        "document_path_unchanged": info.get("document") == final_info.get("document"),
        "bridge_performance": final_health.get("performance"),
        "reference_cache": final_health.get("reference_cache"),
        "replication_trace": trace_summary((ROOT / args.trace).resolve()),
    }
    output = DIST / f"{args.label}.json"
    output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    compact = {
        "output": str(output),
        "plugin_version": result["plugin_version"],
        "wall_clock_ms": result["wall_clock_ms"],
        "working_set_mb": result["working_set_mb"],
        "scenarios": {
            name: {
                "mean_ms": value["mean_ms"],
                "p95_ms": value["p95_ms"],
                "max_ms": value["max_ms"],
                "failures": value["failures"],
            }
            for name, value in scenarios.items()
        },
        "final_layout_element_count": result["final_layout_element_count"],
    }
    print(json.dumps(compact, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
