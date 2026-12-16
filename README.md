# ArcMap AI

[v0.18.0 安装包与源码](https://github.com/sunzhejian/arcmap-ai/releases/tag/v0.18.0) · [地形复刻与验证范围](docs/releases/v0.18.0.md)

在 ArcMap 10.8 中直接操作地图的 AI 助手：ArcMap 内嵌对话面板 + 本地 MCP 服务，共用同一套 ArcObjects 地图执行器。模型接口采用 OpenAI Chat Completions 兼容格式，可接入任意兼容服务。

> 本项目不附带 ArcGIS、ArcObjects 或任何 Esri 授权文件。使用前需自行安装并授权 ArcGIS Desktop。

## 功能

- **ArcMap 内嵌 AI 面板**：读取地图、图层和字段，执行真实 GIS 操作。
- **多模型配置**：保存、切换、编辑和删除多个 OpenAI 兼容模型；支持完整 URL、自定义模型 ID、可选 `temperature`，以及按模型保存的思考模式和思考强度。
- **图片读图**：在输入框按 `Ctrl+V`，可直接附加剪贴板截图或复制的图片文件；发送时按 OpenAI `image_url` 格式传给模型。支持替换、移除和仅发图片，需使用支持视觉输入的模型。
- **文件附件与浏览**：可从资源管理器复制一个或多个文件后直接粘贴，也可粘贴单个完整文件路径；附件栏可选中移除，移除只取消对话引用，不删除磁盘文件。模型可通过文件工具浏览目录、读取文本、只读检查 MXD、打开 MXD、复制文件或将单个文件移入回收站。
- **会话记忆与历史**支持在本机搜索标题和问答、重命名、导出、归档和恢复。重启后打开最近有交流的会话，长对话分段显示。
- **全方位复刻**：输入 `/ai` 选择“全方位复刻”，或点击命令栏“复刻”按钮，可直接选择/粘贴参考截图、MXD、文本、表格或空间数据。插件会注入严格的复刻流程，模型连续执行参考读取、地图核对、图层/配色/标注/布局复刻和结果核验；`.mxd` 参考优先通过 `inspect_mxd_style` 只读提取 renderer、符号颜色与尺寸、标注、透明度和布局参数并生成结构化复刻清单；执行阶段用 `apply_reference_layer_style` 按参考逐项写入、用 `get_layer_style` 回读比对，最终逐项汇报 `done / failed / unsupported`；不会自动切换文档、删除文件或覆盖导出。
- **地图渲染与标注**：支持为栅格设置内置或自定义色带、拉伸方式和波段，为矢量图层设置填充、描边、线宽、点大小和透明度，并按字段开启标注。还支持数值字段的等间距/分位数分级配色，以及分类字段的唯一值配色。更改只作用于当前 MXD 显示，不改源数据。
- **布局整饰**：可向当前 PageLayout 添加标题、图例、比例尺、指北针和数据来源，并切换到布局视图；重跑会替换同名 ArcMapAI 元素，不会删除其他版面内容。
- **高保真复刻**：参考 MXD 只读提取原生符号、标注类、过滤条件和布局元素；按参考原值写入当前文档后，用同一套读取逻辑回读逐项核验。Agent 面板显示命令序号、工具名、关键参数及 done / failed / blocked 结果，外部 MCP/本地桥命令也会实时显示在面板中，外部脚本可保存完整命令轨迹。
- **布局去重与碰撞核验**：默认识别参考 MXD 中同名且高重叠的重复图例/指北针，仅保留最上层可见实例；`get_layout_style` 返回 `layout_overlaps` 报告，复刻核验要求 `clean=true`。可通过 `deduplicate_overlaps=false` 严格逐元素复制；页面尺寸不一致时中止写入。原生图例内容自适应的边界差异会单独如实列出。
- **可折叠工具轨迹**：Agent 与外部 MCP 记录统一进入会话区底部的独立组件；默认收起为一行并汇总总数与状态，点击展开为固定高度的详情区，可用滚轮和水平/垂直滚动条查看。长参数压缩为单行，不再作为普通消息撑高会话；新对话会清空当前轨迹。
- **运行性能与可观测性**：参考快照按文件签名缓存；连续图层写入可延迟刷新到最后一轮；工具耗时与失败率在内存滚动统计并可从 `/health` 读取。逐条磁盘日志仅保留慢调用/失败调用，减少 UI 线程 I/O。
- **指令集与自适应排序**：输入 `/ai` 时，GIS 指令会在输入框上方直接展开；支持继续输入筛选、↑↓ 选择、Enter/Tab 填入，也可以直接用鼠标点击，`Ctrl+/` 可随时打开。会选择过的快捷指令累计使用次数，默认按高频优先排序；可切换为 A–Z 首字母排序。选中指令只会填入输入框，不会自动调用模型。
- **内置制图准则**：组合 Esri 五项制图设计原则、ColorBrewer 配色规则和 USGS US Topo 地图要素规范。AI 默认按“有序数据用顺序色带、发散数据用发散色带、分类数据用定性色带、分级优先 3–7 级、主题优先于底图、成图检查标题/图例/比例尺/来源/坐标系”执行，并可通过 `get_cartography_guidelines` 获取完整检查表。
- **快捷输入**：输入框按 `Enter` 直接发送，`Shift+Enter` 换行；指令候选展开时，`Enter` 只负责填入当前指令，不会误发送。候选框顶部可向上拖动扩大，高度会自动保存。Agent 不设工具调用轮数上限，可持续执行直到任务完成或用户取消。
- **本地 MCP 服务**：支持 MCP 客户端通过 stdio 调用同一套地图工具；本地回环请求绕过系统代理，并校验桥所属 ArcMap 进程。
- **运行优化**：多工具批量刷新、工具轮内上下文压缩、工具 schema 缓存、候选框客户端坐标计算和后台会话写入，降低连续复刻时的界面卡顿与请求体膨胀；相同工具与参数连续第 3 次调用会被拦截，避免无效循环。
- **按需启动**：只有打开 AI 面板时才监听本地端口；关闭面板即停止桥并清理连接状态。
- **本地安全边界**：桥仅监听 `127.0.0.1`，使用随机令牌校验请求；API Key 通过 Windows DPAPI 按当前用户加密。会话记忆以 UTF-8 明文保存在 `%APPDATA%\ArcMapAI\conversations\sessions`，仅当前 Windows 用户可读，不会额外上传。

## 管理历史会话

点击面板顶部的 **历史**。输入 `水系 DEM` 可以找到同时包含这两个词的会话。关键词可以分别出现在标题、提问和回答中，英文忽略大小写。双击结果或按 Enter 继续对话。

- **重命名**最多可输入 80 个字符。原问答与最后交流时间保持不变。
- **导出**可将选中会话已保存的问答写入新建的 UTF-8 文本或 Markdown 文件。Markdown 以原文块保留消息，已有文件不会被覆盖。分享前请检查问答中的地名、路径和其他敏感信息。
- **归档**当前会话前需先切换到另一会话或点击“新对话”。确认后记录移到 `sessions\archive`，勾选“已归档”可搜索、导出或恢复。归档记录不会在启动时自动打开。
- **加载更早的对话**每次显示最多 8 轮，按约 1.6 万字符分段，至少显示一整轮。分页不改变模型上下文。每个会话仍保留最近最多 50 轮、合计约 12 万字符，单条最多约 2.4 万字符。搜索与导出只包括已保存的内容，不含工具原始返回或图片数据。

## 从 DEM 复刻地形图

点击面板中的 **地形**，或输入 `/ai 地形复刻`。此入口可直接调用本机 ArcObjects，无需配置在线模型。需要 ArcGIS Desktop 及可用的 Spatial Analyst 或 3D Analyst 工具。

1. 选择包含高程数据的 ZIP、单波段 GeoTIFF 或 ESRI Grid 的 `hdr.adf`。数据应为投影坐标，已有有效高程统计，平面和高程单位一致。
2. 选择地形样式。自动模式按两套示例 DEM 的行列数和高程范围识别。其他 DEM 需要明确选择紫绿山谷或浅青省域，插件按实际范围重算 20 级等间距断点与等高距。
3. 截图可以留空。若提供完整的 ArcMap 截图，插件会在左侧查找与样式匹配的 20 级图例并采样颜色。断点、线型和等高距来自预设或数据范围，不会从任意截图反推出高程。
4. 选择沿线标注。**线编号**使用 `Id`，**真实高程**使用 `Contour`，也可关闭。省域样式只标注青色线。
5. 点击 **选父目录**，在新目录中生成 `terrain.mxd`、`terrain.png` 和 `terrain.json`。处理期间 ArcMap 可能短时无响应。完成后直接打开新 MXD，移动时请连同整个目录一起复制。如果目录中仍有 `INCOMPLETE.txt`，请检查错误提示并换新目录重试。

## 已实现的 50 个工具

| 工具 | 作用 |
| --- | --- |
| `get_cartography_guidelines` | 内置通用制图准则、配色/分级规则和成图检查表 |
| `get_map_info` | 文档、活动视图、坐标系、范围、图层数量 |
| `list_layers` | 图层树、类型、可见性和稳定 path |
| `get_layer_fields` | 字段名、别名和类型 |
| `get_layer_style` | 只读读取当前文档图层真实样式（renderer、符号、标注、透明度、可见性），用于复刻后回读核验 |
| `apply_reference_layer_style` | 把 `inspect_mxd_style` 的单个图层样式对象写入当前文档对应图层，逐项返回 applied/failed/unsupported；批量写入可用 `refresh=false` 延迟重绘 |
| `get_layout_style` | 只读读取当前内存 PageLayout 的页面、元素类型/边界/文字/比例/地图关联，以及重复元素和组件碰撞的 `layout_overlaps` 报告 |
| `apply_reference_layout` | 按参考 MXD 原生布局载荷恢复主图框及整饰元素；默认去重同名高重叠重复项，避免组件叠压；`deduplicate_overlaps=false` 可严格逐元素复制 |
| `compare_mxd_style` | 比较当前地图与参考 MXD 的样式和布局差异 |
| `inspect_map_image` | 分析参考图片的尺寸、颜色、内容范围 |
| `compare_map_images` | 按区域比较参考图与结果图，返回误差和相似度 |
| `zoom_to_layer` | 缩放到指定图层 |
| `zoom_to_full_extent` | 缩放到全图 |
| `zoom_to_selection` | 缩放到选择集 |
| `set_layer_visibility` | 显示或隐藏图层 |
| `move_layer` | 调整顶层图层顺序 |
| `set_layer_transparency` | 调整单个图层的透明度 |
| `get_raster_info` | 读取栅格波段、像元、空间参考和已有统计值 |
| `set_raster_symbology` | 栅格色带、拉伸、波段和反转显示 |
| `set_raster_classified_colors` | 应用栅格分级断点、颜色和图例文字 |
| `add_raster_layer` | 添加栅格图层 |
| `create_contours` | 根据高程栅格生成等高线 |
| `create_hillshade` | 根据高程栅格生成山体阴影 |
| `replicate_terrain` | 从 DEM 生成独立地形 MXD、PNG 及参数文件，重新打开核验四个可编辑图层 |
| `set_vector_symbology` | 矢量填充、描边、线宽、点大小和透明度 |
| `set_graduated_colors` | 数值字段等间距/分位数分级配色 |
| `set_unique_value_colors` | 分类字段唯一值配色 |
| `set_layer_labels` | 按字段开启或关闭标注并设置字号和颜色 |
| `compose_map_layout` | 添加布局标题、图例、比例尺、指北针和来源 |
| `select_features` | 按 SQL 条件新建、追加或减选 |
| `clear_selection` | 清除单图层或全图选择 |
| `select_by_location` | 根据图层间的空间关系选择要素 |
| `get_layer_statistics` | 统计数值字段，标记扫描是否截断 |
| `set_definition_query` | 校验、设置或清除图层定义查询 |
| `get_layer_extent_features` | 统计指定范围内的要素数量、面积与密度 |
| `buffer_features` | 按指定距离生成缓冲区 |
| `clip_features` | 使用面图层裁剪要素 |
| `spatial_join_features` | 按相交关系执行一对一空间连接 |
| `intersect_layers` | 计算 2 到 8 个矢量图层的交集 |
| `add_feature_layer` | 添加 Shapefile、文件 GDB 要素类或常见栅格 |
| `remove_layer` | 从当前文档移除图层，不删除源数据 |
| `export_map` | 按目标 DPI 计算真实像素尺寸并导出 PNG、JPEG 或 PDF；PNG/JPEG 会回读校验宽高，禁止覆盖已有文件 |
| `list_directory` | 只读列出一个目录中的文件和子目录 |
| `read_text_file` | 读取文本文件，自动识别 UTF-8、UTF-16 和 GB18030 |
| `extract_zip` | 将 ZIP 解压到新目录，校验文件路径、数量与解压大小 |
| `inspect_mxd` | 只读检查另一个 MXD 的数据框和图层，不切换当前文档 |
| `inspect_mxd_style` | 只读提取参考 MXD 的高保真样式（renderer、符号颜色与尺寸、标注、透明度、布局元素）并生成结构化复刻清单，不切换文档、不修改参考文件 |
| `open_mxd` | 仅在用户明确要求时打开 MXD，不自动保存当前文档 |
| `copy_file` | 复制到新路径，不覆盖已有文件 |
| `delete_file` | 将单个文件移入 Windows 回收站；用户确认路径后才可调用 |

缓冲区、裁剪、空间连接和相交工具都使用完整底层要素类，忽略当前选择集和定义查询。传入 `dry_run=true` 可以先检查输入、坐标系和输出路径。实际执行会写入新的 Shapefile 并将结果加载到当前地图。

## 架构

```mermaid
flowchart LR
    UI[ArcMap AI 面板] --> Agent[对话与工具调用]
    Agent --> LLM[OpenAI 兼容模型]
    Agent --> Executor[ArcObjects 执行器]
    MCP[MCP 客户端] --> Server[FastMCP server.py]
    Server --> Bridge[本地 HTTP 桥]
    Bridge --> Executor
    Executor --> ArcMap[ArcMap 当前文档]
```

面板与 MCP 不各自复制业务逻辑，都进入 `MapToolExecutor`，并在 ArcMap UI 线程执行 ArcObjects 调用。桥的连接信息在面板启动后写入 `%LOCALAPPDATA%\ArcMapAI\bridge.json`，MCP 服务读取端口和令牌后访问 `127.0.0.1`。

## 环境要求

- Windows 10/11
- ArcGIS Desktop / ArcMap 10.8.x（32 位进程）及有效许可
- .NET Framework 4.8 与 .NET Framework 4.x MSBuild
- Python 3.10+（仅运行 MCP 服务时需要）

项目默认引用：

- ArcGIS Desktop 安装目录：自动从 `ARCGIS_DESKTOP_DIR`、注册表或常见安装路径探测
- ArcObjects PIA：自动从 GAC 选择可用版本

自动探测顺序：

1. 命令行参数 `--arcgis-dir` / `--gac-root`
2. 环境变量 `ARCGIS_DESKTOP_DIR`、`ARCOBJECTS_GAC_ROOT`、`ARCOBJECTS_VERSION`、`ARCOBJECTS_TOKEN`
3. ArcGIS 注册表安装目录
4. `C:\Program Files (x86)\ArcGIS\Desktop10.8` 等常见路径

不再需要修改源码中的本机路径。`build.py` 会校验 `ArcMapAIInfo.cs` 与 `Config.esriaddinx` 的版本一致，并输出安装包 SHA256。

## 构建与安装

```powershell
python build.py
python test.py
```

成功后生成：

```text
dist/ArcMapAI.esriAddIn
```

更新安装前请关闭 ArcMap：

```powershell
python install.py status
python install.py install --dry-run
python install.py install
python install.py rollback
```

- `install.py` 会把上一版备份到 `%LOCALAPPDATA%\ArcMapAI\backups`。
- 安装和回滚都会做结构、AddInID、SHA256 校验。
- ArcMap 正在运行时安装脚本会拒绝覆盖。
- 首次安装也可双击 `dist/ArcMapAI.esriAddIn` 或使用 ArcGIS Add-In Manager。
- 重新启动 ArcMap 后，在工具栏打开 **ArcMap AI** 面板；标题旁会显示当前版本号。

运行诊断：

- 桥健康接口：`GET http://127.0.0.1:<port>/health`，返回插件版本、工具数、运行时长、地图状态、工具性能统计、参考缓存命中与外部工具调用计数。
- 日志：`%LOCALAPPDATA%\ArcMapAI\logs\arcmap-ai.log`，按 1 MB 自动轮转，最多保留 3 份；只记录慢调用/失败调用和错误，不再为每次普通工具调用同步写盘。
- 实机性能与命令轨迹：
  ```powershell
  mcp\.venv\Scripts\python.exe mcp\performance_test.py --label perf --defer-refresh --layout-repeats 3
  mcp\.venv\Scripts\python.exe mcp\replicate_sh_result.py --layout-only
  mcp\.venv\Scripts\python.exe mcp\replicate_sh_result.py --apply
  python tools\make_performance_report.py
  python tools\make_replication_report.py
  python tools\make_layout_overlap_report.py
  mcp\.venv\Scripts\python.exe mcp\trigger_tool_trace.py
  mcp\.venv\Scripts\python.exe tools\check_tool_trace_panel.py
  mcp\.venv\Scripts\python.exe tools\check_external_trace_ui.py
  ```
  性能与复刻脚本只改当前内存文档；关闭 ArcMap 时选择“不保存”即可保持磁盘 MXD 不变。UI 验收输出折叠/展开截图及滚轮位置变化到 `dist/v0144-tooltrace-*`；布局报告输出 `dist/v0145-layout-overlap-report.html` 与 `dist/v0145-sh-replication-report.html`。

## 配置模型

1. 打开 ArcMap AI 面板。
2. 点击“设置”或“添加模型”。
3. 填写请求地址，例如 `https://api.example.com/v1`。
4. 若服务地址不是以 `/chat/completions` 结尾，保持“使用完整 URL”未勾选，程序会自动补全；若已填写完整端点则勾选。
5. 填写模型 ID、展示名称和 API Key。
6. 选择思考模式：
   - “自动（使用接口默认）”不附加任何思考参数，兼容性最好。
   - “开启思考”再选择低/中/高强度，默认强度为“高”。
   - “关闭思考”仅在接口支持显式关闭时生效。
7. 仅当接口明确支持 `temperature` 时勾选“发送 temperature”，默认不发送。

思考参数按接口域名自动映射：

- Qwen / DashScope / 阿里云 / SiliconFlow / ModelScope：`enable_thinking` + `thinking_budget`
- OpenAI：`reasoning_effort`
- GLM / 智谱 / 火山 / DeepSeek：`thinking: {type: enabled|disabled}`

如果使用的兼容服务不识别这些字段，请保持“自动”，或按服务商文档确认后再开启。思考 Token 通常按输出计费，强度越高耗时与费用越高。

API Key 只保存在本机 `%APPDATA%\ArcMapAI\settings.json`，以 Windows DPAPI 当前用户范围加密。仓库和日志中不会写入明文 Key。

快捷指令的使用次数、最近使用时间和排序偏好保存在 `%APPDATA%\ArcMapAI\command-usage.json`。选择一条指令时计数一次，仅展开候选列表不会计数。

附加的图片只在当前对话内使用，不写入本地文件；发送时会以 Base64 数据上传到当前配置的模型接口，请注意截图中的敏感信息。图片最长边会自动压缩到 1600 像素。

## 使用 MCP 服务

```powershell
python -m venv mcp/.venv
mcp\.venv\Scripts\python.exe -m pip install -r mcp/requirements.txt
```

MCP 客户端配置示例（把路径替换为本机绝对路径）：

```json
{
  "mcpServers": {
    "arcmap-ai": {
      "command": "C:\\path\\to\\mcp\\.venv\\Scripts\\python.exe",
      "args": ["C:\\path\\to\\mcp\\server.py"],
      "env": {
        "PYTHONUTF8": "1"
      }
    }
  }
}
```

先在 ArcMap 中打开一次 AI 面板，使本地桥启动，再让 MCP 客户端连接。关闭面板后桥会停止，MCP 调用会提示找不到桥。

## 测试

```powershell
# Windows 上无需安装 ArcObjects 的测试
python test.py --portable

# 已安装 ArcGIS Desktop 的完整回归，包括插件 DLL 检查
python test.py

# 构建脚本和安装器的 Python 测试
python -m unittest discover -s tests -p "test_*.py" -v

cd mcp
.venv\Scripts\python.exe smoke_test.py
.venv\Scripts\python.exe integration_test.py
.venv\Scripts\python.exe live_test.py
```

- `test.py` 覆盖会话存储、窗口异步搜索与翻页、工具参数、制图与图像处理等。GitHub Actions 使用 `--portable`，文件线程分派、HTTP 超时和批次刷新三组插件 DLL 测试在本机完整回归时执行。
- `tests/test_install.py`：安装包结构、AddInID、版本一致性和 ArcMap 进程检测。
- `smoke_test.py`：MCP stdio 协议与工具发现。
- `integration_test.py`：MCP 到模拟 HTTP 桥的集成测试，不启动 ArcMap。
- `live_test.py`：真实 ArcMap 测试。会修改当前内存中的地图；当文档已有图层时会跳过修改。建议在空白 MXD 中运行。

测试数据由 `mcp/test_data/create_test_data.py` 使用 `pyshp` 生成，源码仓库不包含生成后的 Shapefile。

## 使用边界

- AI 生成的操作必须先读取地图状态，再调用工具；失败时不会伪造“已完成”。
- 导出不会覆盖已有文件；移除图层只影响当前 MXD，不删除磁盘数据。
- 当前版本聚焦单机、当前 ArcMap 会话；不支持远程暴露 MCP、批量后台任务或多用户并发。
- 目前真实验证覆盖 Shapefile 点图层的添加、选择、缩放、字段读取、显隐、单色符号、字段标注、导出和移除，实际栅格图层的色带替换，以及临时面图层上的分级配色和唯一值配色；布局视图已验证 72/200/300 DPI 的 PNG/JPEG 像素回读，PDF 已导出但未内置页面解析校验。文件 GDB 与数据视图高 DPI 导出建议继续在副本 MXD 中验证。

### 制图准则来源

- [Esri: Five Design Principles for Cartography](https://www.esri.com/about/newsroom/arcuser/make-maps-people-want-to-look-at-five-primary-design-principles-for-cartography)
- [ColorBrewer 2.0: Color scheme types](https://colorbrewer2.org/learnmore/schemes_full.html)
- [USGS: US Topo Product Standard, TM11-B2](https://pubs.usgs.gov/tm/tm11b2/downloads/TM11-B2.pdf)

内置准则是通用设计基线；正式出版、法定地图或特定行业地图仍应以对应国家标准、行业规范和图幅要求为准。

## 开发与版本

- [开发计划与验证方案](docs/DEVELOPMENT_PLAN.md)
- [变更记录](CHANGELOG.md)
- [v0.18.0 发布说明](docs/releases/v0.18.0.md)
- [v0.17.0 发布说明](docs/releases/v0.17.0.md)
- [v0.16.0 发布说明](docs/releases/v0.16.0.md)
- [v0.15.0 发布说明](docs/releases/v0.15.0.md)
- [v0.13.1 发布说明](docs/releases/v0.13.1.md)
- [v0.13.0 发布说明](docs/releases/v0.13.0.md)
- [v0.12.0 发布说明](docs/releases/v0.12.0.md)
- [v0.11.0 发布说明](docs/releases/v0.11.0.md)

Git 约定：

- `main` 始终保持可构建、可安装；功能开发使用 `feat/<name>`，修复使用 `fix/<name>`。
- 提交信息采用 Conventional Commits，例如 `feat:`、`fix:`、`docs:`、`refactor:`。
- 发布使用语义化版本和 `vX.Y.Z` 标签；`.esriAddIn` 与源码包作为 GitHub Release 资产，不提交到 Git。
- 构建产物、虚拟环境、Key、日志、个人截图和临时测试数据不得进入仓库。
- MCP 协议与模拟桥测试由 GitHub Actions 在 Windows Python 环境执行；需要 ArcObjects 的测试在 ArcMap 实机环境执行。

## 许可证

仓库尚未声明开源许可证。未经作者许可，请勿将代码用于再分发或商业发布。
