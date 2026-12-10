from __future__ import annotations

import json
import pathlib
import sys

import anyio
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def main() -> None:
    server = pathlib.Path(__file__).with_name("server.py")
    parameters = StdioServerParameters(command=sys.executable, args=[str(server)])
    async with stdio_client(parameters) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            response = await session.list_tools()
            names = [tool.name for tool in response.tools]
            expected = {
                "list_directory", "read_text_file", "inspect_mxd", "inspect_mxd_style", "compare_mxd_style", "open_mxd",
                "inspect_map_image", "compare_map_images",
                "copy_file", "delete_file",
                "apply_reference_layer_style", "get_layer_style",
                "apply_reference_layout", "get_layout_style",
                "get_cartography_guidelines", "get_map_info", "get_layer_spatial_info", "list_layers", "get_layer_fields", "zoom_to_layer",
                "zoom_to_full_extent", "zoom_to_selection", "set_layer_visibility",
                "set_raster_symbology", "set_vector_symbology", "set_layer_labels",
                "set_graduated_colors", "set_unique_value_colors",
                "compose_map_layout",
                "select_features", "clear_selection", "buffer_features", "clip_features",
                "spatial_join_features", "add_feature_layer", "remove_layer", "export_map",
            }
            missing = sorted(expected - set(names))
            if missing:
                raise AssertionError(f"缺少 MCP 工具: {missing}")
            if len(names) != 37:
                raise AssertionError(f"MCP 工具数量应为 37，实际 {len(names)}")
            print(json.dumps({"protocol": "ok", "tool_count": len(names), "tools": names}, ensure_ascii=False))


if __name__ == "__main__":
    anyio.run(main)
