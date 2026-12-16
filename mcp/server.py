from __future__ import annotations

import json
import os
import pathlib
import urllib.error
import urllib.request
from typing import Any

from mcp.server.fastmcp import FastMCP

mcp = FastMCP("arcmap-ai")
REQUEST_TIMEOUT_SECONDS = 180
# The bridge is strictly loopback-only. A system proxy can intercept localhost
# and return 502 even though ArcMap is healthy, so bypass it for every request.
_LOOPBACK_OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def _state_path() -> pathlib.Path:
    if os.name == "nt":
        root = pathlib.Path(os.environ.get("LOCALAPPDATA", str(pathlib.Path.home() / "AppData" / "Local")))
    else:
        root = pathlib.Path(os.environ.get("XDG_STATE_HOME", str(pathlib.Path.home() / ".local" / "state")))
    return root / "ArcMapAI" / "bridge.json"


def _state() -> dict[str, Any]:
    path = _state_path()
    if not path.exists():
        raise RuntimeError("未检测到 ArcMap AI 桥。请启动 ArcMap，确认插件已加载并打开一张地图。")
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except Exception as exc:
        raise RuntimeError(f"无法读取 ArcMap AI 桥状态 {path}: {exc}") from exc


def _request(method: str, route: str, payload: dict[str, Any] | None = None) -> Any:
    state = _state()
    host = state.get("host", "127.0.0.1")
    port = state["port"]
    token = state["token"]
    process_id = state.get("process_id")
    if os.name == "nt" and isinstance(process_id, int):
        try:
            import ctypes

            synchronize = 0x00100000
            handle = ctypes.windll.kernel32.OpenProcess(synchronize, False, process_id)
            if handle:
                ctypes.windll.kernel32.CloseHandle(handle)
            else:
                raise RuntimeError(
                    f"ArcMap AI 桥状态已过期：进程 PID {process_id} 不存在。"
                    "请重新启动 ArcMap 并打开 AI 面板；不会连接到旧状态中的端口。"
                )
        except RuntimeError:
            raise
        except Exception as exc:
            raise RuntimeError(f"无法验证 ArcMap AI 桥所属进程 PID {process_id}: {exc}") from exc
    body = None if payload is None else json.dumps(payload, ensure_ascii=False).encode("utf-8")
    request = urllib.request.Request(
        f"http://{host}:{port}/{route.lstrip('/')}",
        data=body,
        method=method,
        headers={
            "X-ArcMapAI-Token": token,
            "Content-Type": "application/json; charset=utf-8",
            "Accept": "application/json",
        },
    )
    try:
        timeout = 900 if (payload or {}).get("tool") == "replicate_terrain" else REQUEST_TIMEOUT_SECONDS
        with _LOOPBACK_OPENER.open(request, timeout=timeout) as response:
            data = json.loads(response.read().decode("utf-8"))
    except urllib.error.HTTPError as exc:
        detail = exc.read().decode("utf-8", errors="replace")
        raise RuntimeError(f"ArcMap AI 桥 HTTP {exc.code}: {detail}") from exc
    except urllib.error.URLError as exc:
        raise RuntimeError(f"无法连接 ArcMap AI 桥；请确认对应 ArcMap 进程仍在运行: {exc.reason}") from exc
    except TimeoutError as exc:
        raise RuntimeError("ArcMap 工具执行超时，请检查 ArcMap 是否显示模态对话框或正忙。") from exc
    if not data.get("ok"):
        raise RuntimeError(str(data.get("error", "ArcMap 工具执行失败。")))
    return data.get("result", data)


def _execute(tool: str, arguments: dict[str, Any] | None = None) -> Any:
    return _request("POST", "v1/execute", {"tool": tool, "arguments": arguments or {}})


@mcp.tool()
def get_cartography_guidelines() -> dict[str, Any]:
    """读取内置通用制图准则。制作地图、选择配色或评审成图前使用，包含设计原则、配色/分级、地图要素、标注、栅格与导出检查清单。"""
    return _execute("get_cartography_guidelines")


@mcp.tool()
def list_directory(path: str, search_pattern: str = "*", max_items: int = 200) -> dict[str, Any]:
    """列出目录中的子目录和文件，用于浏览路径、查找 MXD/数据/文档；仅读取，不修改文件。"""
    if not 1 <= max_items <= 1000:
        raise ValueError("max_items 必须在 1-1000 之间")
    return _execute("list_directory", {"path": path, "search_pattern": search_pattern, "max_items": max_items})


@mcp.tool()
def read_text_file(path: str, max_chars: int = 20000) -> dict[str, Any]:
    """读取文本文件，支持 txt/md/csv/json/xml/py/cs/sql/log 等；MXD 用 inspect_mxd。"""
    if not 100 <= max_chars <= 100000:
        raise ValueError("max_chars 必须在 100-100000 之间")
    return _execute("read_text_file", {"path": path, "max_chars": max_chars})


@mcp.tool()
def inspect_mxd(path: str) -> dict[str, Any]:
    """不切换当前 ArcMap 文档，读取指定 MXD 的数据框、图层、类型、可见性和文件元数据。"""
    return _execute("inspect_mxd", {"path": path})


@mcp.tool()
def inspect_mxd_style(path: str) -> dict[str, Any]:
    """只读提取参考 MXD 的高保真样式：数据框、图层顺序、renderer/符号颜色与尺寸、标注、透明度、
    页面和布局元素，并生成结构化复刻清单。高保真复刻参考 MXD 时必须优先调用；
    不切换当前文档、不修改参考文件。"""
    return _execute("inspect_mxd_style", {"path": path})


@mcp.tool()
def inspect_map_image(path: str, crop: dict[str, float] | None = None) -> dict[str, Any]:
    """只读分析参考照片/截图的主色、内容颜色、内容边界和尺寸。

    crop 可传 {x,y,width,height} 归一化值（0-1），用于排除 ArcMap 界面，
    只分析地图区域；结果为复刻配色和布局判断提供结构化证据。
    """
    if not path.strip():
        raise ValueError("path 不能为空")
    return _execute("inspect_map_image", {"path": path, "crop": crop})


@mcp.tool()
def compare_map_images(
    reference_path: str,
    candidate_path: str,
    reference_crop: dict[str, float] | None = None,
    candidate_crop: dict[str, float] | None = None,
) -> dict[str, Any]:
    """只读比较参考照片与复刻导出图的相似度和 8×8 区域色差。

    返回 MAE/RMSE/相似度、变化网格、主色和内容边界；两种 crop 分别用于
    对齐参考与候选图。数值相似不代表地图语义或文字完全一致。
    """
    if not reference_path.strip() or not candidate_path.strip():
        raise ValueError("reference_path 和 candidate_path 不能为空")
    return _execute("compare_map_images", {
        "reference_path": reference_path,
        "candidate_path": candidate_path,
        "reference_crop": reference_crop,
        "candidate_crop": candidate_crop,
    })


@mcp.tool()
def compare_mxd_style(
    reference_path: str,
    candidate_path: str = "",
    deduplicate_overlaps: bool = False,
    compare_data_sources: bool = False,
) -> dict[str, Any]:
    """只读比较两个 MXD，或比较参考 MXD 与当前内存文档，输出逐项值差异。

    每项包含 category/target/field/reference_value/candidate_value 和
    different/missing/extra/warning/unsupported 状态；用于复刻前差异清单及
    应用后的精准核验。candidate_path 省略时读取当前文档，不修改任何文件。
    与 apply_reference_layout 默认去重规则核验时传 deduplicate_overlaps=True。
    """
    if not reference_path.strip():
        raise ValueError("reference_path 不能为空")
    return _execute("compare_mxd_style", {
        "reference_path": reference_path,
        "candidate_path": candidate_path,
        "deduplicate_overlaps": deduplicate_overlaps,
        "compare_data_sources": compare_data_sources,
    })


@mcp.tool()
def get_layer_style(layer: str) -> dict[str, Any]:
    """只读读取当前文档指定图层的真实显示样式（renderer、符号颜色与尺寸、标注、透明度、可见性）。

    输出格式与 inspect_mxd_style 的图层对象一致；应用参考样式后用它逐项回读核验。
    """
    return _execute("get_layer_style", {"layer": layer})


@mcp.tool()
def apply_reference_layer_style(
    layer_style: dict[str, Any],
    layer: str = "",
    apply_labels: bool = True,
    refresh: bool = True,
) -> dict[str, Any]:
    """把 inspect_mxd_style 返回的单个图层样式对象应用到当前文档对应图层。

    应用可见性、透明度、simple/unique-values/class-breaks renderer 的逐类参考颜色与尺寸、
    原生符号、标注及过滤条件；逐项返回 applied/failed/unsupported。
    连续写入多个图层时，可对前面的调用传 refresh=False，用最后一次写入或布局工具统一刷新。
    只改当前 MXD 显示，不修改源数据与参考文件。
    """
    if not isinstance(layer_style, dict) or not layer_style:
        raise ValueError("layer_style 必须是 inspect_mxd_style 返回的单个图层样式对象")
    payload: dict[str, Any] = {
        "layer_style": layer_style,
        "apply_labels": apply_labels,
        "refresh": refresh,
    }
    if layer:
        payload["layer"] = layer
    return _execute("apply_reference_layer_style", payload)


@mcp.tool()
def get_layout_style() -> dict[str, Any]:
    """只读读取当前 ArcMap 内存中的 PageLayout：页面尺寸、单位和每个元素的类型、边界、文字、字号、颜色、比例、地图关联。

    用于 apply_reference_layout 之后回读核验；不是从磁盘上的基准 MXD 读取。
    """
    return _execute("get_layout_style")


@mcp.tool()
def apply_reference_layout(
    reference_path: str,
    switch_to_layout: bool = False,
    deduplicate_overlaps: bool = True,
) -> dict[str, Any]:
    """按参考 MXD 原生布局载荷复刻当前文档：核对页面、保留当前主图框并恢复参考边界/比例，补齐整饰元素。

    默认跳过同名且高重叠的重复地图环绕元素以避免叠压；传 deduplicate_overlaps=False 可严格逐元素复制。
    地图环绕元素重新关联当前地图；逐项返回 applied/verified/failed/unsupported/deduplicated。
    原生图例可能按内容自适应，边界差异由 get_layout_style 如实报告，不伪装成完全一致。
    只改当前 MXD 内存显示，不保存文档、不修改参考 MXD 或源数据。
    """
    if not reference_path.strip():
        raise ValueError("reference_path 不能为空")
    return _execute("apply_reference_layout", {
        "reference_path": reference_path,
        "switch_to_layout": switch_to_layout,
        "deduplicate_overlaps": deduplicate_overlaps,
    })


@mcp.tool()
def open_mxd(path: str) -> dict[str, Any]:
    """在当前 ArcMap 中打开指定 MXD；不自动保存当前文档，仅用户明确要求时调用。"""
    return _execute("open_mxd", {"path": path})


@mcp.tool()
def copy_file(source_path: str, destination_path: str) -> dict[str, Any]:
    """复制文件到新路径，禁止覆盖已有文件，目标目录必须已存在。"""
    return _execute("copy_file", {"source_path": source_path, "destination_path": destination_path})


@mcp.tool()
def delete_file(path: str) -> dict[str, Any]:
    """把单个文件移入 Windows 回收站，不是永久删除；必须先获得用户对具体路径的明确确认。"""
    return _execute("delete_file", {"path": path})


@mcp.tool()
def get_map_info() -> dict[str, Any]:
    """读取当前 ArcMap 文档、活动视图、坐标系、范围和图层数量。操作地图前优先调用。"""
    return _execute("get_map_info")


@mcp.tool()
def list_layers() -> dict[str, Any]:
    """列出当前地图全部图层（含图层组），返回 path、名称、类型、可见性；后续工具优先用 path 定位。"""
    return _execute("list_layers")


@mcp.tool()
def get_layer_fields(layer: str) -> dict[str, Any]:
    """读取矢量图层字段名、别名和类型。layer 为图层名称或 list_layers 返回的 path。"""
    return _execute("get_layer_fields", {"layer": layer})


@mcp.tool()
def zoom_to_layer(layer: str) -> dict[str, Any]:
    """缩放当前视图到指定图层完整范围。layer 为图层名称或 path。"""
    return _execute("zoom_to_layer", {"layer": layer})


@mcp.tool()
def zoom_to_full_extent() -> dict[str, Any]:
    """缩放当前视图到地图全图范围。"""
    return _execute("zoom_to_full_extent")


@mcp.tool()
def zoom_to_selection() -> dict[str, Any]:
    """缩放到当前选中要素；无选中要素时返回明确错误。"""
    return _execute("zoom_to_selection")


@mcp.tool()
def set_layer_visibility(layer: str, visible: bool) -> dict[str, Any]:
    """设置图层显示或隐藏，不删除数据。layer 为图层名称或 path。"""
    return _execute("set_layer_visibility", {"layer": layer, "visible": visible})


@mcp.tool()
def set_raster_symbology(
    layer: str,
    color_ramp: str = "viridis",
    colors: list[str] | None = None,
    stretch_type: str = "min-max",
    band_index: int = 0,
    invert: bool = False,
) -> dict[str, Any]:
    """修改栅格图层的显示色带与拉伸，不修改源数据。把黑白单波段结果图改为彩色时优先使用。

    color_ramp 可选 viridis、blues、yl-or-rd、blue-red、brbg、terrain、warm、cool、grayscale、spectral；
    colors 可传 2-8 个十六进制颜色来自定义色带，优先于 color_ramp；
    stretch_type 可选 min-max、std-dev、histogram、none。
    """
    valid_ramps = {"viridis", "blues", "yl-or-rd", "blue-red", "brbg", "terrain", "warm", "cool", "grayscale", "spectral"}
    if not colors and color_ramp not in valid_ramps:
        raise ValueError(f"color_ramp 必须为 {sorted(valid_ramps)} 之一；如使用 colors 可忽略")
    if colors is not None and not 2 <= len(colors) <= 8:
        raise ValueError("colors 需要 2-8 个十六进制颜色")
    if stretch_type not in {"min-max", "std-dev", "histogram", "none"}:
        raise ValueError("stretch_type 必须为 min-max、std-dev、histogram 或 none")
    return _execute("set_raster_symbology", {
        "layer": layer,
        "color_ramp": color_ramp,
        "colors": colors,
        "stretch_type": stretch_type,
        "band_index": band_index,
        "invert": invert,
    })


@mcp.tool()
def set_vector_symbology(
    layer: str,
    fill_color: str = "#4E79A7",
    outline_color: str = "#FFFFFF",
    line_color: str = "#4E79A7",
    line_width: float = 1.0,
    marker_size: float = 6.0,
    transparency: int = 0,
) -> dict[str, Any]:
    """把矢量图层设为单色符号，可改填充色、描边色、线宽、点大小和透明度；不修改源数据。"""
    if not 0.1 <= line_width <= 20:
        raise ValueError("line_width 必须在 0.1-20 之间")
    if not 2 <= marker_size <= 50:
        raise ValueError("marker_size 必须在 2-50 之间")
    if not 0 <= transparency <= 100:
        raise ValueError("transparency 必须在 0-100 之间")
    return _execute("set_vector_symbology", {
        "layer": layer,
        "fill_color": fill_color,
        "outline_color": outline_color,
        "line_color": line_color,
        "line_width": line_width,
        "marker_size": marker_size,
        "transparency": transparency,
    })


@mcp.tool()
def set_graduated_colors(
    layer: str,
    field: str,
    class_count: int = 5,
    method: str = "quantile",
    color_ramp: str = "viridis",
    colors: list[str] | None = None,
    outline_color: str = "#FFFFFF",
    line_width: float = 0.6,
    marker_size: float = 6.0,
) -> dict[str, Any]:
    """按数值字段做分级配色专题图。先用 get_layer_fields 确认数值字段；不修改源数据。

    method 可选 quantile（分位数）或 equal-interval（等间距）；
    color_ramp 可选 viridis、blues、yl-or-rd、blue-red、brbg、terrain、warm、cool、grayscale、spectral；
    colors 可传 2-8 个十六进制颜色来自定义分级色带。
    """
    if not 2 <= class_count <= 10:
        raise ValueError("class_count 必须在 2-10 之间")
    if method not in {"quantile", "equal-interval"}:
        raise ValueError("method 必须为 quantile 或 equal-interval")
    valid_ramps = {"viridis", "blues", "yl-or-rd", "blue-red", "brbg", "terrain", "warm", "cool", "grayscale", "spectral"}
    if not colors and color_ramp not in valid_ramps:
        raise ValueError(f"color_ramp 必须为 {sorted(valid_ramps)} 之一")
    if colors is not None and not 2 <= len(colors) <= 8:
        raise ValueError("colors 需要 2-8 个十六进制颜色")
    return _execute("set_graduated_colors", {
        "layer": layer,
        "field": field,
        "class_count": class_count,
        "method": method,
        "color_ramp": color_ramp,
        "colors": colors,
        "outline_color": outline_color,
        "line_width": line_width,
        "marker_size": marker_size,
    })


@mcp.tool()
def set_unique_value_colors(
    layer: str,
    field: str,
    colors: list[str] | None = None,
    outline_color: str = "#FFFFFF",
    line_width: float = 0.5,
    marker_size: float = 6.0,
) -> dict[str, Any]:
    """按分类字段为每个唯一值自动分配 Dark2 定性色带颜色，制作唯一值专题图；不修改源数据。"""
    if colors is not None and not 2 <= len(colors) <= 8:
        raise ValueError("colors 需要 2-8 个十六进制颜色")
    return _execute("set_unique_value_colors", {
        "layer": layer,
        "field": field,
        "colors": colors,
        "outline_color": outline_color,
        "line_width": line_width,
        "marker_size": marker_size,
    })


@mcp.tool()
def set_layer_labels(
    layer: str,
    field: str = "",
    enabled: bool = True,
    font_size: float = 10.0,
    color: str = "#333333",
) -> dict[str, Any]:
    """开启或关闭矢量图层标注，可按字段设置颜色和字号；不修改源数据。"""
    if enabled and not field.strip():
        raise ValueError("开启标注时必须提供 field")
    if not 4 <= font_size <= 72:
        raise ValueError("font_size 必须在 4-72 之间")
    return _execute("set_layer_labels", {
        "layer": layer,
        "field": field,
        "enabled": enabled,
        "font_size": font_size,
        "color": color,
    })


@mcp.tool()
def compose_map_layout(
    title: str = "",
    source: str = "",
    legend_title: str = "图例",
    add_legend: bool = True,
    add_scale_bar: bool = True,
    add_north_arrow: bool = True,
    switch_to_layout: bool = True,
) -> dict[str, Any]:
    """在当前 PageLayout 添加标题、图例、比例尺、指北针和来源说明，可切换到布局视图。

    布局中必须已有当前地图的数据框。重跑会替换同名 ArcMapAI 元素，不修改源数据。
    """
    return _execute("compose_map_layout", {
        "title": title,
        "source": source,
        "legend_title": legend_title,
        "add_legend": add_legend,
        "add_scale_bar": add_scale_bar,
        "add_north_arrow": add_north_arrow,
        "switch_to_layout": switch_to_layout,
    })


@mcp.tool()
def select_features(layer: str, where_clause: str = "", selection_method: str = "new") -> dict[str, Any]:
    """按 ArcObjects SQL where 子句选择矢量要素。空条件选择全部；selection_method 可选 new/add/subtract。"""
    if selection_method not in {"new", "add", "subtract"}:
        raise ValueError("selection_method 必须为 new、add 或 subtract")
    return _execute("select_features", {
        "layer": layer,
        "where_clause": where_clause,
        "selection_method": selection_method,
    })


@mcp.tool()
def clear_selection(layer: str = "") -> dict[str, Any]:
    """清除指定图层选择集；layer 为空时清除整个地图的选择集。"""
    return _execute("clear_selection", {"layer": layer})


@mcp.tool()
def select_by_location(
    target_layer: str,
    selecting_layer: str,
    spatial_relation: str = "intersects",
    selection_method: str = "new",
    max_features: int = 100000,
) -> dict[str, Any]:
    """按空间关系用 selecting_layer 的几何选择 target_layer 要素；只读，不修改源数据。"""
    if spatial_relation not in {"intersects", "within", "contains", "touches"}:
        raise ValueError("spatial_relation 必须为 intersects、within、contains 或 touches")
    if selection_method not in {"new", "add", "subtract"}:
        raise ValueError("selection_method 必须为 new、add 或 subtract")
    if max_features <= 0:
        raise ValueError("max_features 必须为正整数")
    return _execute("select_by_location", {
        "target_layer": target_layer,
        "selecting_layer": selecting_layer,
        "spatial_relation": spatial_relation,
        "selection_method": selection_method,
        "max_features": max_features,
    })


@mcp.tool()
def get_layer_statistics(
    layer: str,
    field: str,
    where_clause: str = "",
    max_features: int = 100000,
) -> dict[str, Any]:
    """只读统计矢量图层数值字段；扫描达到 max_features 时截断并标记 truncated。"""
    if max_features <= 0:
        raise ValueError("max_features 必须为正整数")
    return _execute("get_layer_statistics", {
        "layer": layer, "field": field, "where_clause": where_clause,
        "max_features": max_features,
    })


@mcp.tool()
def set_definition_query(layer: str, mode: str = "set", where_clause: str = "") -> dict[str, Any]:
    """设置或清除图层定义查询；只改显示过滤，不修改源数据，返回 previous_definition_query 可恢复。"""
    if mode not in {"set", "clear"}:
        raise ValueError("mode 必须为 set 或 clear")
    return _execute("set_definition_query", {
        "layer": layer, "mode": mode, "where_clause": where_clause,
    })


@mcp.tool()
def get_layer_extent_features(
    layer: str,
    extent: dict[str, float] | None = None,
    where_clause: str = "",
) -> dict[str, Any]:
    """只读统计范围内要素数与密度；默认使用图层范围，可显式传入 extent。"""
    arguments: dict[str, Any] = {"layer": layer, "where_clause": where_clause}
    if extent is not None:
        missing = [key for key in ("xmin", "ymin", "xmax", "ymax") if key not in extent]
        if missing:
            raise ValueError("extent 缺少字段: " + ", ".join(missing))
        arguments["extent"] = {key: float(extent[key]) for key in ("xmin", "ymin", "xmax", "ymax")}
    return _execute("get_layer_extent_features", arguments)


@mcp.tool()
def buffer_features(
    layer: str,
    distance: float,
    output_path: str,
    unit: str = "map-units",
    dry_run: bool = False,
) -> dict[str, Any]:
    """执行固定 FULL/ROUND/NONE 矢量缓冲；完整要素类输入，输出新 Shapefile 并自动加载。

    dry_run=True 时只返回执行前预检（输入、输出路径、坐标系、参数摘要），不创建任何文件。
    """
    return _execute("buffer_features", {
        "layer": layer, "distance": distance, "output_path": output_path,
        "unit": unit, "dry_run": dry_run,
    })


@mcp.tool()
def clip_features(
    layer: str,
    clip_layer: str,
    output_path: str,
    dry_run: bool = False,
) -> dict[str, Any]:
    """以面图层裁剪完整矢量要素类，输出新 Shapefile 并自动加载；零要素结果合法。

    dry_run=True 时只返回执行前预检，不创建任何文件。
    """
    return _execute("clip_features", {
        "layer": layer, "clip_layer": clip_layer, "output_path": output_path,
        "dry_run": dry_run,
    })


@mcp.tool()
def spatial_join_features(
    target_layer: str,
    join_layer: str,
    output_path: str,
    dry_run: bool = False,
) -> dict[str, Any]:
    """执行一对一 KEEP_ALL/INTERSECT 空间连接，输出 Join_Count/TARGET_FID 并自动加载。

    dry_run=True 时只返回执行前预检，不创建任何文件。
    """
    return _execute("spatial_join_features", {
        "target_layer": target_layer, "join_layer": join_layer, "output_path": output_path,
        "dry_run": dry_run,
    })


@mcp.tool()
def intersect_layers(
    input_layers: list[str],
    output_path: str,
    join_attributes: str = "ALL",
    dry_run: bool = False,
) -> dict[str, Any]:
    """对 2-8 个完整矢量要素类执行固定 Intersect，输出新 Shapefile 并自动加载；零要素结果合法。

    失败时只清理本次产生的输出文件；dry_run=True 时只返回执行前预检。
    """
    if len(input_layers) < 2:
        raise ValueError("input_layers 至少需要 2 个图层")
    if len(input_layers) > 8:
        raise ValueError("input_layers 最多支持 8 个图层")
    if join_attributes not in {"ALL", "NO_FID", "ONLY_FID"}:
        raise ValueError("join_attributes 必须为 ALL、NO_FID 或 ONLY_FID")
    return _execute("intersect_layers", {
        "input_layers": list(input_layers), "output_path": output_path,
        "join_attributes": join_attributes, "dry_run": dry_run,
    })


@mcp.tool()
def add_feature_layer(data_path: str, layer_name: str = "") -> dict[str, Any]:
    """添加本地 Shapefile、文件 GDB 要素类或 tif/img/jp2/dem 栅格到当前地图，不修改源数据。"""
    return _execute("add_feature_layer", {"data_path": data_path, "layer_name": layer_name})


@mcp.tool()
def extract_zip(
    archive_path: str,
    destination_directory: str,
    max_entries: int = 5000,
    max_total_bytes: int = 2147483648,
) -> dict[str, Any]:
    """把 .zip 解压到全新目录：拒绝覆盖已存在目标、拒绝绝对路径/盘符/.. 越界条目，并限制条目数与总字节。

    仅读取压缩包，不修改它；校验失败时不留下任何已解压文件。
    """
    if not 1 <= max_entries <= 100000:
        raise ValueError("max_entries 必须在 1-100000 之间")
    if max_total_bytes < 1:
        raise ValueError("max_total_bytes 必须是正数")
    return _execute("extract_zip", {
        "archive_path": archive_path,
        "destination_directory": destination_directory,
        "max_entries": max_entries,
        "max_total_bytes": max_total_bytes,
    })


@mcp.tool()
def get_raster_info(layer: str, band_index: int = 0) -> dict[str, Any]:
    """只读读取栅格图层事实：波段数、行列数、像元类型、像元大小、范围、坐标系、已计算统计值与 renderer 类型。

    不计算统计、不写盘；统计缺失时返回 statistics_diagnostic。
    """
    return _execute("get_raster_info", {"layer": layer, "band_index": band_index})


@mcp.tool()
def set_raster_classified_colors(
    layer: str,
    colors: list[str],
    breaks: list[float] | None = None,
    class_count: int = 5,
    method: str = "manual",
    labels: list[str] | None = None,
    sort_ascending: bool = True,
) -> dict[str, Any]:
    """把栅格图层改为分级色带（classify-color-ramp）renderer，并回读断点与颜色核验。

    breaks 为每级下界（严格递增，2-64 个，最后一级延伸到栅格最大值）；
    未传 breaks 时用 class_count + method（equal-interval / quantile / natural-breaks）。
    colors 数量需等于分级数，或传 2-8 个色带颜色由插件线性插值；labels 数量需等于分级数。
    不修改源数据。
    """
    if not 2 <= class_count <= 64:
        raise ValueError("class_count 必须在 2-64 之间")
    if method not in {"manual", "equal-interval", "quantile", "natural-breaks"}:
        raise ValueError("method 必须为 manual、equal-interval、quantile 或 natural-breaks")
    if breaks is not None and len(breaks) < 2:
        raise ValueError("breaks 至少需要 2 个分级下界")
    payload: dict[str, Any] = {
        "layer": layer,
        "colors": colors,
        "class_count": class_count,
        "method": method,
        "sort_ascending": sort_ascending,
    }
    if breaks is not None:
        payload["breaks"] = breaks
    if labels is not None:
        payload["labels"] = labels
    return _execute("set_raster_classified_colors", payload)


@mcp.tool()
def move_layer(layer: str, position: str) -> dict[str, Any]:
    """调整数据框顶层图层顺序；position 可选 top、bottom、up、down；不修改数据、不保存 MXD。"""
    if position not in {"top", "bottom", "up", "down"}:
        raise ValueError("position 必须为 top、bottom、up 或 down")
    return _execute("move_layer", {"layer": layer, "position": position})


@mcp.tool()
def set_layer_transparency(layer: str, transparency: int) -> dict[str, Any]:
    """设置图层透明度 0-100（0 为不透明）；支持矢量、栅格与图层组，仅修改当前 MXD 显示。"""
    if not 0 <= transparency <= 100:
        raise ValueError("transparency 必须在 0-100 之间")
    return _execute("set_layer_transparency", {"layer": layer, "transparency": transparency})


@mcp.tool()
def add_raster_layer(data_path: str, layer_name: str = "") -> dict[str, Any]:
    """把栅格加入当前地图：支持栅格文件、含 hdr.adf 的 ESRI Grid 目录、文件 GDB 栅格数据集；不修改源数据。"""
    return _execute("add_raster_layer", {"data_path": data_path, "layer_name": layer_name})


@mcp.tool()
def create_contours(
    layer: str,
    contour_interval: float,
    output_path: str,
    base_contour: float = 0.0,
    z_factor: float = 1.0,
) -> dict[str, Any]:
    """对栅格图层生成等高线（优先 Contour_sa，回退 Contour_3d），输出新 Shapefile 并自动加载。

    output_path 必须是不存在任何同名 sidecar 的绝对 .shp 路径；不保存 MXD、不修改输入栅格。
    """
    if contour_interval <= 0:
        raise ValueError("contour_interval 必须是正数")
    if z_factor <= 0:
        raise ValueError("z_factor 必须是正数")
    return _execute("create_contours", {
        "layer": layer,
        "contour_interval": contour_interval,
        "output_path": output_path,
        "base_contour": base_contour,
        "z_factor": z_factor,
    })


@mcp.tool()
def create_hillshade(
    layer: str,
    output_path: str,
    azimuth: float = 315.0,
    altitude: float = 45.0,
    model_shadows: str = "no-shadows",
    z_factor: float = 1.0,
) -> dict[str, Any]:
    """对栅格图层生成山体阴影（优先 HillShade_sa，回退 HillShade_3d），输出 .tif/.img 或 Grid 目录并自动加载。

    model_shadows 可选 no-shadows（默认）或 shadows；目标必须不存在；
    不保存 MXD、不修改输入栅格。
    """
    if not 0 <= azimuth <= 360:
        raise ValueError("azimuth 必须在 0-360 之间")
    if not 0 <= altitude <= 90:
        raise ValueError("altitude 必须在 0-90 之间")
    if model_shadows not in {"no-shadows", "shadows"}:
        raise ValueError("model_shadows 必须为 no-shadows 或 shadows")
    if z_factor <= 0:
        raise ValueError("z_factor 必须是正数")
    return _execute("create_hillshade", {
        "layer": layer,
        "output_path": output_path,
        "azimuth": azimuth,
        "altitude": altitude,
        "model_shadows": model_shadows,
        "z_factor": z_factor,
    })


@mcp.tool()
def replicate_terrain(
    source_path: str, destination_directory: str, profile: str = "auto",
    reference_path: str = "", label_mode: str = "id",
) -> dict[str, Any]:
    """从 DEM ZIP、GeoTIFF 或 Grid hdr.adf 生成独立可编辑 MXD、PNG、分级色带、阴影与两组等高线。

    profile 支持 auto（识别两套示例数据）、valley（紫绿山谷）、province（浅青省域）。
    可传入匹配的带 20 个图例色块的 ArcMap 截图。id 标线编号，elevation 标高程，none 不标注。
    输出目录必须不存在，当前地图不会被保存或切换。
    """
    if profile not in {"auto", "valley", "province"} or label_mode not in {"id", "elevation", "none"}:
        raise ValueError("不支持的地形样式或标注方式")
    return _execute("replicate_terrain", {
        "source_path": source_path, "destination_directory": destination_directory,
        "profile": profile, "reference_path": reference_path, "label_mode": label_mode,
    })


@mcp.tool()
def remove_layer(layer: str) -> dict[str, Any]:
    """从当前 MXD 移除图层，不删除磁盘数据。仅在用户明确要求移除时调用。"""
    return _execute("remove_layer", {"layer": layer})


@mcp.tool()
def export_map(output_path: str, format: str = "png", dpi: int = 300) -> dict[str, Any]:
    """将当前活动视图导出为 png/jpeg/pdf；dpi 为 72-600；目标文件必须不存在以防覆盖。"""
    if format not in {"png", "jpeg", "pdf"}:
        raise ValueError("format 必须为 png、jpeg 或 pdf")
    if not 72 <= dpi <= 600:
        raise ValueError("dpi 必须在 72-600 之间")
    return _execute("export_map", {"output_path": output_path, "format": format, "dpi": dpi})


if __name__ == "__main__":
    mcp.run(transport="stdio")
