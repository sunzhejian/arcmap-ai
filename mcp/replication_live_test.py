"""Opt-in end-to-end high-fidelity replication check against a running ArcMap.

Usage (from mcp/): .venv/Scripts/python.exe replication_live_test.py

Requires:
  - ArcMap AI panel open (bridge running)
  - current document is the BASE MXD (chp4_ex1.mxd)
  - reference MXD (chp4_ex1_result.mxd) available on disk

The current in-memory document is modified but never saved; the reference MXD
is only read. Output is written to dist/v0141-replication-live-result.json.
"""
from __future__ import annotations

import asyncio
import json
import pathlib

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent
REFERENCE = r"E:\arcgis\gis课\Chp4\Ex1\chp4_ex1_result.mxd"
OUTPUT = ROOT / "dist" / "v0141-replication-live-result.json"


def load(result):
    text = result.content[0].text
    if result.isError:
        raise AssertionError(text)
    return json.loads(text)


def symbol_of(style):
    renderer = style.get("renderer") or {}
    symbols = renderer.get("symbols") or []
    return renderer, (symbols[0] if symbols else {})


async def main() -> None:
    params = StdioServerParameters(
        command=str(HERE / ".venv" / "Scripts" / "python.exe"),
        args=[str(HERE / "server.py")],
    )
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            info = load(await session.call_tool("get_map_info", {}))

            # Deliberately perturb the in-memory current document first. Without
            # this step the course MXD already matches the reference color, so
            # "matched" would not prove that anything was actually applied.
            # These changes are never saved and are discarded when ArcMap closes.
            load(await session.call_tool("set_vector_symbology", {
                "layer": "vector",
                "fill_color": "#123456",
                "outline_color": "#111111",
                "line_color": "#123456",
                "line_width": 2.0,
                "marker_size": 6.0,
                "transparency": 77,
            }))
            load(await session.call_tool("set_layer_visibility", {
                "layer": "vector", "visible": True,
            }))
            load(await session.call_tool("set_layer_labels", {
                "layer": "vector", "field": "NAME", "enabled": True,
                "font_size": 14.0, "color": "#FF0000",
            }))

            before = load(await session.call_tool("get_layer_style", {"layer": "vector"}))
            reference = load(await session.call_tool("inspect_mxd_style", {"path": REFERENCE}))
            frames = reference["data_frames"]
            vector_styles = [
                layer
                for frame in frames
                for layer in frame["layers"]
                if layer["name"] == "vector" and layer["type"] == "feature"
            ]
            if not vector_styles:
                raise AssertionError("参考 MXD 中没有名为 vector 的矢量图层")
            reference_style = vector_styles[0]

            applied = load(await session.call_tool("apply_reference_layer_style", {
                "layer_style": reference_style,
                "layer": "vector",
            }))
            after = load(await session.call_tool("get_layer_style", {"layer": "vector"}))

            ref_renderer, ref_symbol = symbol_of(reference_style)
            _, before_symbol = symbol_of(before)
            after_renderer, after_symbol = symbol_of(after)
            ref_labels = reference_style.get("labels") or []
            after_labels = after.get("labels") or []

            checks = {
                "renderer_type": (
                    ref_renderer.get("renderer_type"), after_renderer.get("renderer_type")),
                "fill_color": (ref_symbol.get("color"), after_symbol.get("color")),
                "outline_color": (ref_symbol.get("outline_color"), after_symbol.get("outline_color")),
                "outline_width": (ref_symbol.get("outline_width"), after_symbol.get("outline_width")),
                "visibility": (reference_style.get("visible"), after.get("visible")),
                "transparency": (reference_style.get("transparency"), after.get("transparency")),
                "label_field": (
                    (ref_labels[0].get("field") if ref_labels else None),
                    (after_labels[0].get("field") if after_labels else None)),
                "label_font_size": (
                    (ref_labels[0].get("font_size") if ref_labels else None),
                    (after_labels[0].get("font_size") if after_labels else None)),
                "label_color": (
                    (ref_labels[0].get("color") if ref_labels else None),
                    (after_labels[0].get("color") if after_labels else None)),
            }
            matched = {key: expected == actual for key, (expected, actual) in checks.items()}
            assert all(matched.values()), f"属性回读未逐项一致: {checks}"
            # Prove that the comparison is a real before -> after change.
            assert before_symbol.get("color") != ref_symbol.get("color"), "扰动后颜色应与参考不同"
            assert before.get("transparency") != reference_style.get("transparency"), "扰动后透明度应与参考不同"
            assert (before.get("labels") or [{}])[0].get("font_size") != (
                ref_labels[0].get("font_size") if ref_labels else None), "扰动后字号应与参考不同"
            assert after_symbol.get("color") == ref_symbol.get("color") != before_symbol.get("color"), "颜色必须真正被写回参考值"

            # Raster renderers are honestly unsupported and must not be applied.
            raster_styles = [
                layer
                for frame in frames
                for layer in frame["layers"]
                if layer["type"] == "raster"
            ]
            if raster_styles:
                raster_result = load(await session.call_tool("apply_reference_layer_style", {
                    "layer_style": raster_styles[0],
                    "layer": "dem1",
                }))
                assert raster_result["renderer_applied"] is False
                assert raster_result["unsupported"] >= 1
            else:
                raster_result = {}

            after_info = load(await session.call_tool("get_map_info", {}))
            summary = {
                "plugin_version": info.get("plugin_version"),
                "current_document": info.get("document"),
                "reference_mxd": REFERENCE,
                "perturbation": {
                    "fill_color": before_symbol.get("color"),
                    "transparency": before.get("transparency"),
                    "label_font_size": (before.get("labels") or [{}])[0].get("font_size"),
                },
                "before_fill_color": before_symbol.get("color"),
                "reference_fill_color": ref_symbol.get("color"),
                "after_fill_color": after_symbol.get("color"),
                "checks": checks,
                "matched": matched,
                "apply_items": applied["items"],
                "apply_counts": {
                    "applied": applied["applied"],
                    "failed": applied["failed"],
                    "unsupported": applied["unsupported"],
                },
                "raster_unsupported_counts": {
                    "applied": raster_result.get("applied"),
                    "failed": raster_result.get("failed"),
                    "unsupported": raster_result.get("unsupported"),
                } if raster_result else {},
                "document_path_unchanged": info.get("document") == after_info.get("document"),
                "source_data_modified": applied["source_data_modified"],
                "reference_document_modified": applied["reference_document_modified"],
            }
            OUTPUT.parent.mkdir(parents=True, exist_ok=True)
            OUTPUT.write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
            print(json.dumps(summary, ensure_ascii=False, indent=2))
            print("REPLICATION_LIVE_OK")


if __name__ == "__main__":
    asyncio.run(main())
