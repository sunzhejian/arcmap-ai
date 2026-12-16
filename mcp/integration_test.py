from __future__ import annotations

import json
import os
import pathlib
import sys
import tempfile
import threading
import urllib.error
import urllib.request
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any

import anyio
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


class MockBridgeHandler(BaseHTTPRequestHandler):
    token = ""
    calls: list[dict[str, Any]] = []

    def log_message(self, format: str, *args: Any) -> None:
        return

    def _json(self, status: int, payload: dict[str, Any]) -> None:
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def _authorized(self) -> bool:
        return self.headers.get("X-ArcMapAI-Token") == self.token

    def do_GET(self) -> None:
        if not self._authorized():
            self._json(401, {"ok": False, "error": "unauthorized"})
            return
        self._json(200, {"ok": True, "status": "ready", "mock": True})

    def do_POST(self) -> None:
        if not self._authorized():
            self._json(401, {"ok": False, "error": "unauthorized"})
            return
        length = int(self.headers.get("Content-Length", "0"))
        request = json.loads(self.rfile.read(length).decode("utf-8"))
        self.calls.append(request)
        tool = request["tool"]
        arguments = request.get("arguments", {})
        if tool == "export_map":
            self._json(200, {"ok": False, "error": "目标文件已存在；为防止覆盖，请换一个输出路径"})
            return
        if tool == "get_map_info":
            result = {"document": "mock_demo.mxd", "layer_count_including_groups": 2, "mock": True}
        elif tool == "set_layer_visibility":
            result = {"layer": arguments["layer"], "visible": arguments["visible"], "mock": True}
        elif tool == "select_features":
            result = {"layer": arguments["layer"], "selected_features": 3, "where_clause": arguments["where_clause"], "mock": True}
        else:
            result = {"tool": tool, "mock": True}
        self._json(200, {"ok": True, "result": result})


def _blob(result: Any) -> str:
    if result.structuredContent is not None:
        return json.dumps(result.structuredContent, ensure_ascii=False)
    texts = [getattr(item, "text", "") for item in result.content]
    return "\n".join(texts)


async def _exercise_mcp(server_path: pathlib.Path, environment: dict[str, str]) -> None:
    parameters = StdioServerParameters(command=sys.executable, args=[str(server_path)], env=environment)
    async with stdio_client(parameters) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            info = await session.call_tool("get_map_info", {})
            assert not info.isError, _blob(info)
            assert "mock_demo.mxd" in _blob(info), _blob(info)

            visibility = await session.call_tool("set_layer_visibility", {"layer": "0", "visible": False})
            assert not visibility.isError, _blob(visibility)
            assert '"visible": false' in _blob(visibility), _blob(visibility)

            selected = await session.call_tool("select_features", {
                "layer": "河流", "where_clause": "NAME = '松花江'", "selection_method": "new",
            })
            assert not selected.isError, _blob(selected)
            assert "松花江" in _blob(selected), _blob(selected)

            styled = await session.call_tool("set_raster_symbology", {
                "layer": "jieguo",
                "color_ramp": "terrain",
                "stretch_type": "min-max",
            })
            assert not styled.isError, _blob(styled)
            assert '"tool": "set_raster_symbology"' in _blob(styled), _blob(styled)

            graduated = await session.call_tool("set_graduated_colors", {
                "layer": "mosaic1",
                "field": "AREA",
                "class_count": 5,
                "method": "quantile",
            })
            assert not graduated.isError, _blob(graduated)

            unique = await session.call_tool("set_unique_value_colors", {
                "layer": "mosaic1",
                "field": "NAME",
            })
            assert not unique.isError, _blob(unique)

            export = await session.call_tool("export_map", {"output_path": "mock.png", "format": "png", "dpi": 300})
            assert export.isError, _blob(export)
            assert "已存在" in _blob(export), _blob(export)

            layout = await session.call_tool("get_layout_style", {})
            assert not layout.isError, _blob(layout)
            assert "get_layout_style" in _blob(layout), _blob(layout)

            reference_layout = await session.call_tool("apply_reference_layout", {
                "reference_path": r"C:\ref\layout.mxd",
                "switch_to_layout": True,
            })
            assert not reference_layout.isError, _blob(reference_layout)
            assert "apply_reference_layout" in _blob(reference_layout), _blob(reference_layout)

            buffer = await session.call_tool("buffer_features", {
                "layer": "道路", "distance": 0.005, "unit": "map-units",
                "output_path": r"C:\analysis\road_buffer.shp",
            })
            assert not buffer.isError, _blob(buffer)
            assert "buffer_features" in _blob(buffer), _blob(buffer)

            clip = await session.call_tool("clip_features", {
                "layer": "政府点", "clip_layer": "道路缓冲区",
                "output_path": r"C:\analysis\clipped_points.shp",
            })
            assert not clip.isError, _blob(clip)
            assert "clip_features" in _blob(clip), _blob(clip)

            joined = await session.call_tool("spatial_join_features", {
                "target_layer": "区县面", "join_layer": "裁剪点",
                "output_path": r"C:\analysis\point_counts.shp",
            })
            assert not joined.isError, _blob(joined)
            assert "spatial_join_features" in _blob(joined), _blob(joined)

            preview = await session.call_tool("intersect_layers", {
                "input_layers": ["区县面", "道路缓冲区"], "dry_run": True,
                "output_path": r"C:\analysis\相交 预检.shp",
            })
            assert not preview.isError and "intersect_layers" in _blob(preview), _blob(preview)
            invalid = await session.call_tool("intersect_layers", {
                "input_layers": ["区县面"], "output_path": r"C:\analysis\invalid.shp",
            })
            assert invalid.isError and "至少需要 2" in _blob(invalid), _blob(invalid)

            terrain = await session.call_tool("replicate_terrain", {
                "source_path": r"C:\data\高程.zip", "destination_directory": r"C:\data\新建地图",
                "reference_path": r"C:\data\参考.png", "label_mode": "elevation",
            })
            assert not terrain.isError and "replicate_terrain" in _blob(terrain), _blob(terrain)
            invalid_label = await session.call_tool("replicate_terrain", {
                "source_path": "test.tif", "destination_directory": "test", "label_mode": "unknown",
            })
            assert invalid_label.isError and "标注方式" in _blob(invalid_label), _blob(invalid_label)


def main() -> None:
    MockBridgeHandler.token = uuid.uuid4().hex
    MockBridgeHandler.calls = []
    bridge = ThreadingHTTPServer(("127.0.0.1", 0), MockBridgeHandler)
    thread = threading.Thread(target=bridge.serve_forever, daemon=True)
    thread.start()
    try:
        with tempfile.TemporaryDirectory(prefix="arcmap-ai-test-") as temporary:
            state_dir = pathlib.Path(temporary) / "ArcMapAI"
            state_dir.mkdir()
            (state_dir / "bridge.json").write_text(json.dumps({
                "schema_version": 1,
                "host": "127.0.0.1",
                "port": bridge.server_port,
                "token": MockBridgeHandler.token,
                "process_id": os.getpid(),
            }), encoding="utf-8")
            environment = os.environ.copy()
            environment["LOCALAPPDATA"] = temporary
            environment["HTTP_PROXY"] = "http://127.0.0.1:1"
            environment["HTTPS_PROXY"] = "http://127.0.0.1:1"
            environment.pop("NO_PROXY", None)
            environment.pop("no_proxy", None)
            anyio.run(_exercise_mcp, pathlib.Path(__file__).with_name("server.py"), environment)

            unauthorized = urllib.request.Request(
                f"http://127.0.0.1:{bridge.server_port}/health",
                headers={"X-ArcMapAI-Token": "wrong-token"},
            )
            try:
                urllib.request.urlopen(unauthorized, timeout=5)
                raise AssertionError("错误令牌未被拒绝")
            except urllib.error.HTTPError as exc:
                assert exc.code == 401, exc.code

        assert MockBridgeHandler.calls[0]["tool"] == "get_map_info"
        assert MockBridgeHandler.calls[1]["arguments"] == {"layer": "0", "visible": False}
        assert MockBridgeHandler.calls[2]["arguments"]["where_clause"] == "NAME = '松花江'"
        assert MockBridgeHandler.calls[3]["tool"] == "set_raster_symbology"
        assert MockBridgeHandler.calls[3]["arguments"]["color_ramp"] == "terrain"
        assert MockBridgeHandler.calls[4]["tool"] == "set_graduated_colors"
        assert MockBridgeHandler.calls[4]["arguments"]["field"] == "AREA"
        assert MockBridgeHandler.calls[5]["tool"] == "set_unique_value_colors"
        assert MockBridgeHandler.calls[6]["tool"] == "export_map"
        assert MockBridgeHandler.calls[7]["tool"] == "get_layout_style"
        assert MockBridgeHandler.calls[8]["tool"] == "apply_reference_layout"
        assert MockBridgeHandler.calls[8]["arguments"]["reference_path"] == r"C:\ref\layout.mxd"
        assert MockBridgeHandler.calls[8]["arguments"]["switch_to_layout"] is True
        assert MockBridgeHandler.calls[8]["arguments"]["deduplicate_overlaps"] is True
        assert MockBridgeHandler.calls[9]["tool"] == "buffer_features"
        assert MockBridgeHandler.calls[9]["arguments"] == {
            "layer": "道路", "distance": 0.005, "unit": "map-units",
            "output_path": r"C:\analysis\road_buffer.shp", "dry_run": False,
        }
        assert MockBridgeHandler.calls[10]["tool"] == "clip_features"
        assert MockBridgeHandler.calls[10]["arguments"] == {
            "layer": "政府点", "clip_layer": "道路缓冲区",
            "output_path": r"C:\analysis\clipped_points.shp", "dry_run": False,
        }
        assert MockBridgeHandler.calls[11]["tool"] == "spatial_join_features"
        assert MockBridgeHandler.calls[11]["arguments"] == {
            "target_layer": "区县面", "join_layer": "裁剪点",
            "output_path": r"C:\analysis\point_counts.shp", "dry_run": False,
        }
        assert len(MockBridgeHandler.calls) == 14, "非法输入不应到达本地桥"
        assert MockBridgeHandler.calls[13] == {
            "tool": "replicate_terrain", "arguments": {
                "source_path": r"C:\data\高程.zip", "destination_directory": r"C:\data\新建地图",
                "reference_path": r"C:\data\参考.png", "profile": "auto", "label_mode": "elevation",
            }
        }
        assert MockBridgeHandler.calls[12]["tool"] == "intersect_layers"
        assert MockBridgeHandler.calls[12]["arguments"] == {
            "input_layers": ["区县面", "道路缓冲区"], "join_attributes": "ALL",
            "output_path": r"C:\analysis\相交 预检.shp", "dry_run": True,
        }
        print(json.dumps({
            "integration": "ok",
            "mock_bridge": True,
            "mcp_to_http_calls": len(MockBridgeHandler.calls),
            "unicode_arguments": "ok",
            "tool_error_propagation": "ok",
            "token_rejection": 401,
        }, ensure_ascii=False))
    finally:
        bridge.shutdown()
        bridge.server_close()
        thread.join(timeout=5)


if __name__ == "__main__":
    main()
