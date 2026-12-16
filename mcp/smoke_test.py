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
                "get_cartography_guidelines", "get_map_info", "list_layers", "get_layer_fields", "zoom_to_layer",
                "zoom_to_full_extent", "zoom_to_selection", "set_layer_visibility",
                "set_raster_symbology", "set_vector_symbology", "set_layer_labels",
                "set_graduated_colors", "set_unique_value_colors",
                "compose_map_layout",
                "select_features", "clear_selection", "buffer_features", "clip_features",
                "spatial_join_features", "add_feature_layer", "remove_layer", "export_map",
                "extract_zip", "get_raster_info", "set_raster_classified_colors", "move_layer",
                "set_layer_transparency", "add_raster_layer", "create_contours", "create_hillshade",
                "select_by_location", "get_layer_statistics", "set_definition_query",
                "get_layer_extent_features", "intersect_layers", "replicate_terrain",
            }
            missing = sorted(expected - set(names))
            extra = sorted(set(names) - expected)
            if missing or extra or len(names) != len(expected):
                raise AssertionError(f"MCP 工具缺失 {missing}，多出 {extra}，共 {len(names)} 个")
            for tool in response.tools:
                if tool.name in {"buffer_features", "clip_features", "spatial_join_features", "intersect_layers"}:
                    preview = tool.inputSchema["properties"]["dry_run"]
                    assert preview["type"] == "boolean" and preview["default"] is False, tool.name
            print(json.dumps({"protocol": "ok", "tool_count": len(names), "tools": names}, ensure_ascii=False))


if __name__ == "__main__":
    anyio.run(main)
