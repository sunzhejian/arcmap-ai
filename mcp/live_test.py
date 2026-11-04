"""Run opt-in checks against the real, running ArcMap AI bridge.

Usage: .venv/Scripts/python.exe live_test.py
Requires ArcMap to be open. This test only changes the current in-memory map.
"""
from __future__ import annotations

import asyncio
import json
import pathlib

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


def load_data(result):
    text = result.content[0].text
    if result.isError:
        raise AssertionError(text)
    return json.loads(text)


async def main() -> None:
    params = StdioServerParameters(
        command=str(pathlib.Path(__file__).parent / ".venv" / "Scripts" / "python.exe"),
        args=[str(pathlib.Path(__file__).parent / "server.py")],
    )
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            info = load_data(await session.call_tool("get_map_info", {}))
            print(json.dumps({"live_arcmap": info}, ensure_ascii=False))
            layers = load_data(await session.call_tool("list_layers", {}))["layers"]
            if info["layer_count_including_groups"] != len(layers):
                raise AssertionError("图层计数与列表不一致")
            if info["document"] or any(layer["name"] != "test_cities" for layer in layers):
                print("EXISTING_MAP_READ_ONLY: skipped modifications")
                return
            for layer in layers:
                load_data(await session.call_tool("remove_layer", {"layer": layer["path"]}))
            info = load_data(await session.call_tool("get_map_info", {}))
            print(json.dumps({"live_arcmap_after_cleanup": info}, ensure_ascii=False))
            no_layer = await session.call_tool("list_layers", {})
            assert not no_layer.isError
            failure = await session.call_tool("zoom_to_layer", {"layer": "__not_a_layer__"})
            assert failure.isError and "找不到图层" in failure.content[0].text
            print("ERROR_PROPAGATION: ok")
            data = pathlib.Path(__file__).parent / "test_data"
            shapefile = data / "test_cities.shp"
            if shapefile.exists():
                added = load_data(await session.call_tool("add_feature_layer", {"data_path": str(shapefile)}))
                assert added["added"]
                selected = load_data(await session.call_tool("select_features", {"layer": added["layer"], "where_clause": "NAME = '测试城'"}))
                assert selected["selected_features"] == 1
                zoomed = load_data(await session.call_tool("zoom_to_selection", {}))
                assert zoomed["selected_features"] == 1
                hidden = load_data(await session.call_tool("set_layer_visibility", {"layer": added["layer"], "visible": False}))
                assert not hidden["visible"]
                fields = load_data(await session.call_tool("get_layer_fields", {"layer": added["layer"]}))
                assert any(field["name"] == "NAME" for field in fields["fields"])
                cleared = load_data(await session.call_tool("clear_selection", {}))
                assert cleared["cleared"] == "all"
                output = data / "live_test_export.png"
                if output.exists():
                    output.unlink()
                exported = load_data(await session.call_tool("export_map", {"output_path": str(output), "format": "png", "dpi": 96}))
                assert output.exists() and output.stat().st_size > 0
                removed = load_data(await session.call_tool("remove_layer", {"layer": added["layer"]}))
                assert removed["removed_from_document"] and not removed["disk_data_deleted"]
                print(json.dumps({
                    "add_select_zoom_visibility": "ok",
                    "fields_clear_export_remove": "ok",
                    "export_bytes": exported["bytes"],
                    "source_data_preserved": shapefile.exists(),
                }, ensure_ascii=False))


if __name__ == "__main__":
    asyncio.run(main())
