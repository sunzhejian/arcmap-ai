# Changelog

本项目的所有重要变更记录在此。版本号遵循语义化版本，Git 标签使用 `v` 前缀。

## [0.18.0] - 2026-12-16

- 增加面板 **地形** 入口、`/ai 地形复刻` 和 MCP 工具 `replicate_terrain`。可在本机从 DEM 创建独立的四图层地图，提供紫绿山谷和浅青省域两套样式。
- 支持从匹配的截图图例提取 20 个色块。区分线编号与高程，支持关闭标注。新增按栅格范围导出 PNG 和 MXD 保存后回读核验。
- ZIP 输入先校验条目和总大小，再选取 DEM 与配套文件。目标目录已存在时拒绝覆盖。原始文档不会被保存或切换。
- 更正 0.14.13 记录中的推断。示例山谷图中 250 等数字可由线编号解释。原 DEM 按 15 米间距可生成 250 条等高线，无需根据这些编号另行假设缺少高程数据。
- 完整核心测试 981 项断言、无 ArcObjects 模式 955 项断言、安装器 6 项、MCP 发现 50 个工具、模拟桥 14 次调用通过。实机验证范围见 [v0.18.0 发布说明](docs/releases/v0.18.0.md)。

## [0.17.0] - 2026-12-14

### 新增

- 历史窗口可在本机搜索标题和问答。输入多个词时，同一会话需包含全部关键词。结果显示命中片段、最近交流时间和轮数。
- 支持重命名、导出 UTF-8 文本或 Markdown、确认后归档和恢复。旧记录可直接使用，改名不改变最近交流时间，恢复和导出拒绝覆盖已有文件。
- 长会话先显示最近最多 8 轮，可逐段加载更早的完整问答。翻页保留新回复，不重置模型上下文和工具轨迹。

### 修复

- 搜索在后台执行，取消过期查询并通过窗口线程更新结果。遇到不可读、空白或超过 2 MiB 的记录时汇总跳过数量。
- 为 `intersect_layers.input_layers` 补齐字符串数组定义和 2 到 8 项约束。
- MCP 工具发现与模拟桥测试覆盖 49 个工具及分析预检参数。新增 `python test.py --portable` 供无 ArcObjects 的 Windows 环境使用。

### 验证

- 完整回归 913 项断言，无 ArcObjects 模式 887 项断言，安装器测试 6 项，MCP 模拟桥 13 次调用。
- ArcMap 在 7 图层副本上完成历史窗口搜索与归档列表切换、50 次连续只读调用、4 种分析预检。原始数据、测试副本和已有会话的哈希与修改时间均未变化。详见 [v0.17.0 发布说明](docs/releases/v0.17.0.md)。

## [0.16.0] - 2026-12-14

### Added

- 新增 `intersect_layers`：对 2-8 个完整底层矢量要素类执行固定 `Intersect_analysis`（`join_attributes` 默认 `ALL`，`output_type` 固定 `INPUT`），不受选择集与定义查询影响；输入空间参考不一致时拒绝执行，均未知时警告后执行；输出可能合法包含零要素。输出必须是不存在任何同名 sidecar 的绝对 `.shp`，成功后独立回读并自动加载。
- 四个分析工具（`buffer_features` / `clip_features` / `spatial_join_features` / `intersect_layers`）新增 `dry_run`：为 `true` 时只返回执行前预检（`inputs` / `output_path` / `output_must_not_exist` / `parameters` / `warnings` / `executed=false`），不执行 Geoprocessor、不创建任何文件。
- 新增失败清理：`AnalysisToolSupport.SnapshotOutputFiles` / `PlanCleanup` / `CleanupCreatedOutputFiles` 只删除**本次运行产生**的同基础名文件，执行前已存在的文件与无关文件绝不触碰；`FailAnalysis` 在异常路径统一清理并把清理结果写进错误文案。
- 新增失败分类 `AnalysisToolSupport.ClassifyGeoProcessorFailure`：许可不足、输出目录不可写、磁盘空间不足给出明确分类文案；未知失败不伪造分类，GP 原始消息照常返回。
- 新增输出路径护栏：`output_path` 指向已存在的目录时在执行前拒绝。
- 新增实机核验脚本 `mcp/verify_analysis_guards.py`。

### Changed

- 分析工具失败时的行为由「保留部分或完整输出、不静默删除」改为「清理本次产生的半成品并在错误中列出被清理文件」；这是 Phase D 出口条件的明确要求。
- `RunAnalysisGeoProcessor` 失败文案加入分类结果，不再只堆叠 GP 消息。
- `intersect_layers` 的输入路径解析改用 `IDataset.Workspace.PathName` + `IDataset.Name`（`FullName.NameString` 在 shapefile 工作空间下可能为空，实机曾导致「无法解析输入要素类路径」）。
- MCP 工具数由 48 增至 49。

### Verification

- 核心断言 821 项通过（v0.15.0 为 803 项），新增 18 项：中文与空格输出路径、执行前快照、清理清单只含本次文件、无关文件保留、已存在文件不被清理、许可/只读/磁盘不足分类、未知失败不分类、输出路径指向目录拒绝、`intersect_layers` 与 `dry_run` 在目录中的存在性。
- 实机（`plugin_version=0.16.0`，文档 `E:\arcgis\gis课\Chp5\Ex1\shanghai.mxd`）：
  - `dry_run`：`intersect_layers` 与 `buffer_features` 均返回 `executed=false` 与完整预检字段，工作目录文件清单前后完全一致（未创建任何文件）。
  - `intersect_layers` 实跑：输出存在并回读 `feature_count=3`、`esriGeometryPolygon`、18 个字段、`auto_loaded=true`；产生 `.shp/.shx/.dbf/.cpg/.sbn/.sbx/.shp.xml` 及 ArcMap 加载后的 `.sr.lock`。
  - 失败清理：用 240 字符基础名触发 Geoprocessor 真实失败（路径过长），运行后同基础名残留文件数为 **0**。
  - 执行前拒绝：已存在同基础名文件时报「禁止覆盖 Shapefile 或其同名 sidecar」且该文件内容保持不变；`output_path` 指向已存在目录时报「output_path 指向一个已存在的目录」。
  - 源数据 SHA256 与修改时间前后一致，`current_document_saved=false`；ArcMap 关闭时点「否」。
  - 真实耗时：`intersect_layers` 预检 15.9 ms、实跑 1181.7 ms；`buffer_features` 预检 29.6 ms；拒绝路径 23.8–45.0 ms。
- 核验脚本首版曾出现假通过（两条拒绝因 `clip_layer` 选错图层而提前报错），已改为断言错误文本必须包含目标关键字，状态 `wrong-error` 计入失败后重跑通过。

### Known limitations

- 成功运行后输出会被自动加载进当前地图，ArcMap 会持有 `.sr.lock` 锁文件；失败清理只覆盖本次运行产生的文件，不会触碰已加载输出的锁。
- 中途写入后失败的清理在实机只验证了「路径过长导致 GP 失败」这一种真实失败；其他中途失败（如磁盘写满）由纯逻辑测试覆盖，未在实机复现。
- `intersect_layers` 的输入路径依赖工作空间路径与要素类名组合；非 shapefile 工作空间（如文件 GDB）虽按相同规则拼接，但未在本轮实机覆盖。
- 未执行 30 分钟长稳测试。

## [0.15.0] - 2026-12-13

### Added

- 新增 `select_by_location`：按空间关系（`intersects` / `within` / `contains` / `touches`）用 `selecting_layer` 的要素几何选择 `target_layer` 要素，支持 `new` / `add` / `subtract`；逐要素累积选择，扫描上限 `max_features`（默认 100000），超限时标记 `truncated` 并在 `note` 中说明结果不可视为完整空间选择。
- 新增 `get_layer_statistics`：只读统计数值字段的扫描数、有效值数、空值数、最小、最大、总和、均值与总体标准差；支持 `where_clause` 过滤与 `max_features` 扫描上限（默认 100000，上限 5000000），截断如实标记。
- 新增 `set_definition_query`：`set` / `clear` 两种模式，写入前先用 `FeatureCount` 校验 SQL，校验失败不改动图层；返回 `previous_definition_query`、`definition_query`、`visible_features` 与 `total_features`，可据此恢复原查询。
- 新增 `get_layer_extent_features`：只读统计范围内要素数、面积、面积单位与密度；默认使用图层范围，也可显式传入 `extent`；支持 `where_clause`。
- 新增纯逻辑支撑 `FieldStatisticsAccumulator` 与 `SpatialAnalysisSupport`（空间关系/选择方式归一化、扫描上限解析、数值字段类型判定、范围面积与密度），均纳入核心测试。
- 新增实机核验脚本 `mcp/verify_spatial_analysis.py`。

### Changed

- MCP 工具数由 44 增至 48。
- 退化范围（`xmax <= xmin` 或 `ymax <= ymin`）在 `PutCoords` 之前显式拒绝：ArcObjects 会自动归一化反向包络，若不前置校验会静默接受错误请求。
- 范围密度的 `note` 按坐标系区分：地理坐标系提示面积为平方度、密度仅可相对比较；坐标系未定义时提示单位未知。

### Verification

- 核心断言 803 项通过（v0.14.14 为 762 项），新增 41 项覆盖空间关系与选择方式归一化、扫描上限边界、数值字段类型判定、统计累加（值/空值/截断/NaN 拒绝/总体标准差）、范围面积与密度退化拒绝，以及四个新工具在目录中的存在性。
- 实机（`plugin_version=0.15.0`，文档 `E:\arcgis\gis课\Chp5\Ex1\shanghai.mxd`）：38 条命令，其中 7 条为预期错误路径、0 条失败。
  - `get_layer_statistics`：数值字段 4 个值，`min=1 / max=4 / sum=10 / mean=2.5 / standard_deviation=1.118033988749895`，`truncated=false`；`max_features=1` 时 `truncated=true`。
  - `select_by_location`：按真实数据搜索相交组合，`区县政府` × `双线河` 为 0（真实不相交，如实记录），最终命中组合选中 1 个要素；`touches` + `add` 正常执行。
  - `set_definition_query`：`set` 后 `visible_features=4`，`clear` 后 `definition_query` 恢复为空并返回 `previous_definition_query`。
  - `get_layer_extent_features`：图层范围 `feature_count=3`、`area=0.0016332175049997807`、`density=1836.864955718438`、`area_unit=unknown`（该文档坐标系未定义，已在 note 中说明）。
  - 预期错误路径全部明确报错：非数值字段、字段不存在、同一图层、未知空间关系、无效 SQL（未改动图层）、范围缺字段、退化范围。
  - 源数据 SHA256 与修改时间前后一致，`current_document_saved=false`；定义查询与选择集在收尾时恢复。
- 真实耗时记录（`dist/v0150-spatial-analysis-commands.json`）：`get_layer_statistics` 14.1–29.7 ms，`get_layer_extent_features` 27.5–64.6 ms，`set_definition_query` 216.2–491.0 ms，`select_by_location` 60.8–756.2 ms（逐要素累积，耗时随 `selecting_layer` 要素数增长）。

### Known limitations

- 计划出口条件中的「10 万要素耗时记录」**未满足**：当前可用课程数据仅 4–9 个要素，没有 10 万要素数据集，因此只有小数据量真实耗时，扫描上限与截断逻辑通过 `max_features=1` 实机验证。
- `select_by_location` 逐要素调用 `SelectFeatures`，大Selecting 图层耗时线性增长；未做批量几何合并优化。
- `set_definition_query` 只作用于支持 `IFeatureLayerDefinition` 的矢量图层；写入前校验依赖 `FeatureCount`，个别环境下无效 SQL 返回的 HRESULT 与 SQL 语法无关（如 0x80040207），报错文案可能不指向具体语法错误。
- 范围密度在坐标系未定义或为地理坐标系时只能相对比较，不能解释为单位面积要素数。
- 未执行 30 分钟长稳测试。

## [0.14.14] - 2026-12-10

### Added

- 新增底层指令范式 `IntentParadigms`：按用户原话识别意图并做“软准备”，不锁死工具、不拦截消息。识别到复刻含义（复刻 / 复现 / 照着做 / 做成和参考一样，以及“按这张图做”这类弱信号配合已附加的参考材料）时自动进入【全方位复刻任务】协议，不再要求先点“复刻”按钮；参考缺失时不阻止发送，由协议要求模型先向用户索取参考材料。
- 求教式提问（“怎么手动复刻”“请问怎么复刻”）不会误判为执行；同一句里既有提问词又有明确执行指令（“帮我复刻…并告诉我操作步骤”）时仍按复刻准备。
- 其余基础意图同样给出软范式：操作说明、导出、符号与配色、标注、版面整饰、加载数据、空间分析、只读检查。范式以“【指令范式（软约束，可按需调整）】”追加到提示词，最多 3 条，并声明用户明确要求优先。
- 新增 `ReplicationManual`：复刻结束后按本次真实执行过的写操作生成【复刻操作说明】，以独立消息发送到对话。步骤是 ArcMap 英文界面路径加中文对照（如 `Right-click the layer → Properties → Symbology → Classified（右键图层 → 属性 → 符号系统 → 分级）`），参数取自实际调用的实参；只读读取与核验调用、失败调用不列入，但在结尾如实计数。

### Changed

- 复刻协议第 8 阶段与系统提示词都声明“操作说明由插件自动追加”，避免模型重复写一份。
- 手动说明覆盖 30 个写操作工具的英文菜单路径（Add Data、Contour、Hillshade、Classified / Stretched、Graduated colors、Unique values、Labels、Transparency、Table of Contents 拖动与勾选、Layout View / Insert、Export Map、Buffer / Clip / Spatial Join、Extract All 等）；未知工具回退为“插件工具 + 实际参数”，不编造菜单项。

### Verification

- 核心断言 762 项通过（v0.14.13 为 725 项），新增 37 项覆盖：复刻强 / 弱信号、有无参考材料、求教与执行指令的区分、空文本、各基础意图识别、范式追加与软约束声明、复刻协议接管时不重复追加；手动说明的步骤内容、7 位小数断点、颜色、失败与只读计数、未知工具回退、只有只读调用时不生成说明。
- 用本次地形复刻的真实调用（两次 Contour、HillShade、20 级分级色带、透明度、图层顺序、Export Map 240 DPI）离线生成说明，英文路径、中文对照与参数值逐项核对一致。

### Known limitations

- 意图识别基于关键词与权重，属于软启发式：口语化或隐喻式表达可能识别不到，此时按普通对话处理，用户可直接点“复刻”。
- 手动说明只覆盖写操作工具对应的界面路径；`apply_reference_layer_style` / `apply_reference_layout` 只给出入口与参考来源，参考样式里的逐类数值仍需用户在界面中照参考 MXD 逐项填写。
- ArcMap 10.8 默认色带库可能没有插件内置色带名（如 viridis），说明会提示改用最接近色带或自定义颜色逐级填色。
- 聊天面板内的自动识别与说明发送未在实机 ArcMap 会话中验证；本版只验证了纯逻辑（核心测试）与离线生成的说明文本。

## [0.14.13] - 2026-12-10

### Added

- 新增 `extract_zip`：把 `.zip` 解压到全新目录。目标必须不存在（禁止覆盖），条目先整体校验再写入，拒绝绝对路径、盘符与 `..` 越界条目，并限制条目数（默认 5000）与解压总字节（默认 2 GiB）；校验失败时不留下任何已解压文件。后台线程执行，不需要打开文档。
- 新增 `add_raster_layer`：支持栅格文件、包含 `hdr.adf` 的 ESRI Grid 目录，以及文件地理数据库中的栅格数据集；`add_feature_layer` 仍只接受原有格式。
- 新增 `get_raster_info`：只读返回波段数、行列数、像元类型、像元大小、范围、坐标系、已计算统计值（最小/最大/均值/标准差）与当前 renderer 类型；统计缺失时给 `statistics_diagnostic`，不自动写盘计算统计。
- 新增 `set_raster_classified_colors`：写入 `classify-color-ramp` renderer。`breaks` 为每级下界（严格递增，2-64 个，最后一级延伸到栅格最大值）；也可传 `class_count` + `method`（`equal-interval` / `quantile` / `natural-breaks`，通过 ArcObjects 分类方法 UID 计算，失败时按统计值或直方图回退并如实标注）；`colors` 数量等于分级数，或 2-8 个色带颜色由插件线性插值；`labels` 可选。写入后回读断点、颜色与标签，返回 `breaks_match` / `colors_match` / `labels_match` 与实际值。
- 新增 `move_layer`：调整数据框顶层图层顺序（`top` / `bottom` / `up` / `down`），返回前后索引与 `moved` 核验结果。
- 新增 `set_layer_transparency`：设置任意支持透明度的图层（图层组、矢量或栅格）透明度 0-100。
- 新增 `create_contours`：GP 等高线（优先 `Contour_sa`，失败回退 `Contour_3d`），输出必须是不存在任何同名 sidecar 的 `.shp`，成功后独立回读并自动加载，返回字段与高程字段。
- 新增 `create_hillshade`：GP 山体阴影（优先 `HillShade_sa`，失败回退 `HillShade_3d`），输出 `.tif`/`.tiff`/`.img` 或无扩展名 Grid 目录，目标必须不存在，成功后自动加载；`model_shadows` 可选 `no-shadows`（默认）或 `shadows`。
- 栅格分级色带纳入高保真读取与写入：`inspect_mxd_style` / `get_layer_style` 对 `classify-color-ramp` 返回 `class_count`、每级 `break_value`、颜色、图例文字、`sort_classes_ascending` 与统计最小值；`apply_reference_layer_style` 可按参考断点、颜色与标签重建该 renderer，并在回读不一致时标 `unsupported` 而不是声称已复刻。

### Changed

- 栅格 renderer 的 unsupported 原因改为同时覆盖拉伸色带与分级色带；`rgb` / `unique-value` / `discrete-color` / `other` 仍保持 unsupported 并保留原因。
- 分级色带符号按 ArcObjects 实际要求写入 `ColorSymbol`（`SimpleFillSymbol` 仅作回退），并把收尾边界与显式标签放在 renderer 赋值之后写入，避免标签被 renderer 重新生成覆盖。
- 符号颜色解析支持 RGB、CMYK、HSV 与灰度四种颜色类型；无法转换的颜色类型标 unsupported，不猜测。
- `create_hillshade` 按 `HillShade_sa` 的真实参数顺序（`azimuth` / `altitude` / `model_shadows` / `z_factor`）传参；此前的实现会把 `z_factor` 误传给 `model_shadows`。
- `extract_zip` 纳入 `RunsWithoutDocument` 与后台线程路由；工具目录由 36 个增加到 44 个。

### Verification

- 核心断言 725 项通过（v0.14.12 为 623 项）。新增覆盖：分级色带计划（完整可读 → pending；缺颜色、断点非递增、符号数与 `class_count` 不一致 → unsupported）、ZIP 解压（正常解压、目标已存在拒绝、条目数超限拒绝且不留目录、越界条目拒绝、`..`/盘符/UNC/混合越界路径拒绝、非 `.zip` 与缺失压缩包拒绝）、栅格工具校验（输出路径、breaks 严格递增、颜色规范化与插值、标签数量、等间距与分位数下界、等高距/方位角/高度角/z_factor 边界）、工具目录 44 个 schema 与后台路由。
- 实机（`plugin_version=0.14.13`，文档 `E:\arcgis\gis课\Ex1\做的.mxd`）：`extract_zip` 解压用户上传的 `Ex1(1).zip` 得到 101 个条目（90 文件 + 11 目录，4,886,186 字节，`overwritten=false`），重复目标目录被拒绝；`get_raster_info` 读到 `dem` 的 486×327、5 m 像元、范围与统计（最小 946.371643、最大 1153.79187、均值 1035.90、标准差 38.24）；`create_hillshade`（`HillShade_sa`）与 `create_contours`（`Contour_sa`，等高距 60 与 20）均成功并自动加载；`move_layer` 两次移动均 `moved=true`；`set_layer_transparency` 写入 30 生效。
- 分级色带写入实机核验：20 级断点与 20 个颜色回读 `breaks_match=true` / `colors_match=true`，显式标签回读 `labels_match=true`（末行为 `1,138.3370310 - 1,153.7918701`）。
- 参考 MXD 读取回归：`E:\arcgis\gis课\Ex1\Result\terrain-factors.mxd` 的 `SOS` 分级色带从 unsupported 变为完整可读（9 级、9 个颜色，`unsupported_renderer_count=0`）。
- 目标图复刻与量化核验：按参考图图例断点与色块重建 `dem` 分级色带，叠加 `HillShade_dem1` 与 `Contour_dem3` / `Contour_dem1`，图层顺序与目标一致（dem → Contour_dem3 → Contour_dem1 → HillShade_dem1）。导出 240 dpi PNG 后按地图区域裁剪比对：相似度 88.81%、MAE 28.531、RMSE 37.971、宽高比差 0.018994，8×8 网格 64 格全部超过变化阈值。证据：`dist/v01413-terrain-replication.png`、`dist/v01413-terrain-replication-evidence.json`。

### Known limitations

- 目标图的等高线标注为 21-250 的高程值，来自未随数据提供的 `dem1` / `dem3` 栅格；本次用现有 `dem`（946.37-1153.79）生成等高线，标注值与线密度无法与目标一致，这是相似度的主要来源。
- 目标图地图区还有紫色与蓝色线状要素，其图层不在目标截图可见的目录范围内，无法识别与复刻。
- 目录面板图例文字由 ArcMap 按断点重新生成：前 19 行与目标一致，末行上界在面板中显示为 `0`；renderer 内的显式标签与收尾边界已正确写入（回读可验证），但面板显示无法通过 ArcObjects 控制。
- 目录面板仍为“按源列出”视图，未切换为目标的“按绘制顺序”视图；该模式不在插件工具范围内。
- `classify-color-ramp` 只使用栅格第一个波段；`band_index` 大于 0 时拒绝写入并说明原因。
- 统计与直方图只读取已有值，不主动计算，因此统计缺失的栅格无法自动分级（`equal-interval` / `quantile` / `natural-breaks` 均会明确报错）。
- `create_contours` / `create_hillshade` 依赖 Spatial Analyst 或 3D Analyst 扩展；工具会依次尝试 `*_sa` 与 `*_3d` 并返回实际使用的 GP 工具名，扩展均不可用时如实失败。
- `move_layer` 只移动数据框顶层图层，图层组内图层返回 unsupported。
- 手动断点路径下 `renderer.Update()` 会返回 `E_FAIL`，工具将其记入 `stage_notes` 并继续；最终以回读断点、颜色与标签为准，不以 Update 是否成功为准。

## [0.14.12] - 2026-12-05

### Added

- 栅格 renderer 纳入高保真读取：`inspect_mxd_style` 与 `get_layer_style` 对栅格图层返回 `raster_renderer_kind`、`band_index`、`band_count`、`stretch_type`、`invert`、`standard_deviations`、`color_ramp_kind`、`color_ramp_colors`；读取失败时给出 `color_ramp_error` 诊断，不再一律返回 unsupported。
- 栅格参考样式写入：`apply_reference_layer_style` 支持 `renderer_type=raster` 的拉伸色带（stretch-color-ramp）renderer，按参考波段、拉伸类型、反转、标准差与色带颜色重建 `RasterStretchColorRampRenderer`；栅格图层的可见性与透明度同样按参考写入。
- 多段色带读取：`IMultiPartColorRamp` 逐段读取端点颜色（`get_Ramp(index)` 有界探测，最多 8 段），无法读取时依次回退到 `IColorRamp` 采样与 `CreateRamp` 后采样，并把失败原因写入诊断字段。
- 新增实机核验脚本 `mcp/verify_raster_replication.py`：读取参考栅格样式 → 扰动当前栅格 → 应用参考 → 回读逐字段比对，输出独立证据文件。

### Changed

- 非拉伸色带栅格 renderer（rgb / unique-value / classify-color-ramp / discrete-color / other）与缺少拉伸类型或可解析颜色不足 2 个的参考，一律标 `unsupported` 并保留原因，当前图层 renderer 保持不变；不猜测色带与拉伸方式。
- 矢量 `layer_style` 套用到栅格图层时逐项标 `unsupported`（含可见性、透明度、renderer、symbol），不再抛异常掩盖逐项计划。

### Verification

- 核心断言 623 项通过（v0.14.11 为 610 项），新增 13 项栅格计划断言：字段原样传递、颜色规范化、unsupported 原因保留、缺少 stretch_type、颜色不足 2 个、非拉伸类型、颜色数量有界（8 个）。
- 实机（`plugin_version=0.14.12`，当前文档 `Chp4/Ex1/chp4_ex1.mxd`，参考 `chp4_ex1_result.mxd`，图层 `dem1`）：参考栅格为 `stretch-color-ramp`、`band_index=0`、`esriRasterStretch_StandardDeviations`、`invert=false`、`standard_deviations=2`、`multi-part` 6 色（`#730000` / `#F0950C` / `#A87000` / `#FFFF00` / `#267300` / `#27207A`）；先扰动为 `esriRasterStretch_NONE` + 红绿双色 + `invert=true`，应用后回读与参考逐字段一致，`differences=[]`；应用统计 `applied=3 / failed=0 / unsupported=0 / renderer_applied=true`；9 条命令全部 done。
- 诚实性护栏实机验证：把参考矢量图层样式套到栅格图层 `dem1` 时 5 项全部 `unsupported`，栅格 renderer 未被改动。
- 基准与参考 MXD SHA256 前后一致，`current_document_saved=false`，未导出、未切换文档。
- 证据：`dist/v01412-raster-replication-result.json`、`dist/v01412-raster-replication-commands.json`。

### Known limitations

- 栅格只覆盖拉伸色带 renderer；RGB、唯一值、分级色带、离散色等栅格 renderer 仍为 unsupported。
- 色带读取对 multi-part 取各分段端点颜色（最多 8 个），不是逐像素色带还原；写入时按这些颜色重建色带，视觉结果可能与原色带的插值细节存在差异，未做像素级视觉核验。
- `IRasterStretch` 未提供百分比裁剪成员，本版不读取也不写入百分比裁剪参数。
- 未执行 30 分钟长稳测试。

## [0.14.11] - 2026-11-19

### Added

- 新增 `inspect_map_image`：只读提取参考照片尺寸、归一化裁剪区、主色及占比、非白色内容颜色和内容边界；本地照片附件保留 `SourcePath`，复刻提示词会同时要求视觉识别与结构化图像分析。
- 新增 `compare_map_images`：归一化参考/候选图后计算 MAE、RMSE、相似度、宽高比差异及 8×8 区域平均色差，返回变化网格、双方主色和内容边界；支持独立 `reference_crop / candidate_crop` 排除软件界面并对齐地图区域。
- 照片复刻流程在导出后按区域差异继续修正并报告实际指标，不再只凭视觉感觉声称相似；图像工具可在后台线程执行，避免阻塞 ArcMap UI。

### Fixed

- 图片归一化使用边缘平铺采样，避免高质量缩放从白色画布采样而生成虚假的浅色边框。

### Verification

- 核心断言 610 项通过；覆盖同图零差异、单网格变化定位、裁剪排除干扰、不同尺寸归一化、色板/内容边界、源路径保留和越界裁剪拒绝。
- MCP 36 个工具发现通过，新增 `inspect_map_image` 与 `compare_map_images`。
- 使用两张真实 ArcMap 地图截图验证：同图相似度 100%、MAE/RMSE 均为 0；整图相似度 94.68%，17 个变化网格；按实际地图内容区独立裁剪后相似度 88.62%、宽高比差 0.009943，避免大面积相同软件界面抬高相似度，区域差异定位更敏感。全程只读，未修改当前 MXD。

## [0.14.10] - 2026-11-19

### Added

- 新增 `compare_mxd_style`：既可只读比较两个磁盘 MXD，也可比较参考 MXD 与当前内存文档；逐项输出 `category / target / field / reference_value / candidate_value` 及 different、missing、extra、warning、unsupported 状态。
- 对比覆盖页面、数据框、图层顺序、可见性、透明度、renderer、符号颜色/尺寸/描边/分级值、标注表达式/字号/过滤条件、布局文字/边界/比例和地图关联；可选把数据源路径差异列为 warning。
- 复刻协议在执行前先生成结构化差异清单，执行后以同一比较器销号；只有 `difference_count=0` 才能声称数值项一致。原生图例自适应边界单列 warning，去重核验使用过滤后的相对布局顺序。
- 布局应用新增参考 Z 顺序归一化：原生元素恢复后按 `Reset/Next` 枚举顺序逆序重插，返回 `z_order_normalized / z_order_error`；只读参考未解析而当前已补全的地图环绕关联列为 warning，不误判为样式回退。

### Verification

- 核心断言 586 项通过；覆盖完全一致、数值容差、8 项字段级差异、缺失/多余、图例 warning、关联补全、去重和数据源可选比较。
- MCP 34 个工具发现通过，`compare_mxd_style` 已加入 stdio 工具目录。
- 实机同文件对比为 387 项匹配、0 差异；参考与基准两文件对比返回 20 项差异。最终七图层与布局复刻后，`style_values_match=true`、`mismatch_count=0`、`unsupported_count=0`，仅剩 4 项只读参考未解析的地图关联 warning；当前 MXD 未保存，参考文件未修改。

## [0.14.9] - 2026-11-19

### Added

- 新增可收起的队列编辑区：按当前执行顺序列出全部待发送消息，选中后查看原始文本，保存修改时同步更新显示内容、模型提示词和附件上下文。
- 队列消息支持“上移 / 下移”，正在运行的消息不进入编辑队列；下一条开始执行前会保存当前编辑，队列消耗或清空后自动收起并更新数量。
- 输入区改为“输入框 + 发送”上行和“队列入口 + 快捷键提示 + 插话/取消”下行，替代三个纵向堆叠的大按钮。

### Verification

- 核心断言 565 项通过；新增插话队首、FIFO、上下移动、边界拒绝、出队以及编辑后提示词同步等队列测试。
- 已在 ArcMap 10.8.2 / qwen4-max 实机验证 SSE 数字逐段输出；两条排队消息均可查看，首条编辑后列表与编辑框同步，下移后顺序由 A/B 变为 B/A，取消后队列计数归零。

## [0.14.8] - 2026-11-19

### Added

- 聊天切换为 OpenAI 兼容 SSE 流式输出：文本 delta 即时追加到当前回复，工具调用名称和 JSON 参数碎片在本地完整重组；服务端忽略 `stream` 并返回普通 JSON 时自动沿用原响应路径。
- 输入框在请求运行期间保持可编辑，可继续粘贴截图和文件；新增“排队 / 插话 / 取消”按钮。Enter 发送或排队，Ctrl+Enter 插话；插话消息进入队首并停止当前响应，普通队列保持先进先出。
- 状态栏在耗时之外增加待执行队列数量；普通取消会同时清空排队消息，避免停止后意外继续发送。

### Fixed

- 流式文本采用同步顺序回调，避免最终答案返回后异步 delta 再落地造成重复追加；中间工具轮次的分析文本不会被误判为最终答复。
- UTF-8 中文和 SSE CRLF/data 行可跨任意网络分片解析，不再等待整段响应后才显示。

### Verification

- 核心断言 547 项通过；新增 SSE 组包、中文逐字节分片、文本聚合、工具参数碎片重组和流式错误保留测试。

## [0.14.7] - 2026-11-17

### Added

- 新增三个固定参数空间分析工具：`buffer_features`（FULL/ROUND/NONE 缓冲，地理坐标系米制自动 GEODESIC）、`clip_features`（面裁剪，零要素结果合法）、`spatial_join_features`（JOIN_ONE_TO_ONE/KEEP_ALL/INTERSECT，输出 Join_Count/TARGET_FID）。三者均作用于完整底层要素类、不受选择集/定义查询影响，输出为全新 Shapefile 并独立回读后自动加载，禁止覆盖任何同名 sidecar，不保存 MXD。
- 聊天状态栏在请求运行期间实时显示"最新进度 · 已耗时"（如 `正在思考 · 23s`、`执行工具 · 1m05s`），每秒刷新；取消等待阶段同样计时，长任务不再看起来像卡死。

### Fixed

- 发送按钮在运行中变为"取消"，点击进入取消闭环；模型 API 150 秒超时不再被误报为"已取消"，而是明确的超时错误文案。
- 纯文件类工具经 `Task.Run` 后台执行，不再冻结 ArcMap UI；工具轨迹面板改为增量追加并保留阅读位置与选区，长任务下不再整段重绘跳动。

### Verification

- 核心断言 528 项通过（含新增 RunStatus 耗时格式 9 项、分析工具 schema/守卫测试）。

## [0.14.6] - 2026-11-11

### Added

- 布局元素新增原生类型标识 `map_surround_kind` 与 `IsLegend`：`MxdStyleReader` 通过 `ILegend` / `IScaleBar` / `INorthArrow` 判定，`inspect_mxd_style` 与 `get_layout_style` 均返回该字段。
- `LayoutOverlapResolver` 新增 `MapSurroundKind` / `SameElementIdentity` / `ShouldReplaceExistingElement`：去重判定由“同名”升级为“原生类型优先 + 名称回退”，可识别 `Legend` 与 `图例` 等跨语言同类整饰；`MapFrame` 永不替换，`TextElement` 仅同文本替换，比例尺 / 指北针 / 图例不同类绝不互相删除。
- `apply_reference_layout` 的旧元素清理新增“同类旧整饰替换”，并返回 `replaced_element_details`，逐条记录 `name / element_type / map_surround_name / map_surround_kind / reason / custom_property`，`reason` 区分 `plugin-marker` 与 `same-kind-existing-element`。
- `ArcObjectPayload.ClassId()` 读取对象 CLSID；`mcp/replicate_sh_result.py` 与 `tools/make_replication_report.py` 新增 `--output-prefix`，证据文件可独立命名、不覆盖历史。

### Fixed

- 跨语言图例残留导致重叠：已保存文档中的英文 `Legend` 与参考中文 `图例` 不再被当作不同元素，重复执行复刻不会叠加第二份图例（修复前实机实测重叠 51.9%）。
- 用户取消时工具调用不再缺失响应：`LlmAgent` 对已取消的 tool_call 返回 `cancelled=true` 的工具结果且不执行，轨迹状态记为 `blocked`，避免对话因缺少 tool response 而中断。
- 工具结果分级：`ToolExecutionTrace.ClassifyOutcome` 由布尔 `ok` 改为 `done / partial / failed / unsupported`，`ToolPerformanceStats` 按 outcome 分别计数，部分成功不再被统计为成功。
- 批次刷新由布尔开关改为加锁深度计数（`_batchDepth`），内层作用域不再清除或提前结束外层待刷新；批次作用域增加释放保护。

### Verification

- 新增跨语言去重、同类替换、MapFrame 保留、TextElement 文本匹配、取消补齐与 outcome 分级断言；2026-11-11 实机时核心断言 427 项通过，0.14.7 起累加至当前 610 项（2026-12-05 复跑 `CORE_TESTS_OK 610`）。
- 实机（`plugin_version=0.14.6`，证据 `dist/reliability-r1-sh-*` 与 `dist/v0146-r3-sh-*`）：44 条命令全部 done、0 failed；7 图层逐项匹配；`layout_matched=true`、`collision_free=true`、`exact_bounds_matched=true`；应用统计 `applied=5 / verified=1 / deduplicated=2 / replaced_previous_elements=5`；基准与参考 MXD 哈希前后一致，`current_document_saved=false`。
- 截图 `dist/v0146-r3-layout-result.png`：一个图例、一个指北针、一个比例尺、一个标题，组件互不叠压。

### Known limitations

- v0.14.6 期间（2026-11-11 至 11-17）多次重装迭代且未改版本号，安装器备份中共有 9 个不同 SHA256 的 0.14.6 包，因此本条目不指定单一发布包哈希。
- 0.14.6 之后至 0.14.11 的代码在 2026-12-05 之前一直未提交；本条目按提交 `2f39a1d` 的实际改动补写。

## [0.14.5] - 2026-11-09

### Added

- 新增 `LayoutOverlapResolver` 纯逻辑布局检测器：`inspect_mxd_style` 与 `get_layout_style` 返回 `layout_overlaps`，列出同名高重叠重复实例、保留实例索引、重叠率和去重后的剩余组件碰撞；`clean` 只有在无重复、无剩余碰撞时为 true。
- `apply_reference_layout` 新增 `deduplicate_overlaps` 参数，默认 `true`：同名 `MapSurroundFrame` 重叠达到 45% 时，跳过较早的高重叠实例，仅保留参考容器顺序中最后恢复的最上层实例；逐项状态为 `deduplicated`，不计为 failed/unsupported。传 `false` 可严格逐元素原样复制。
- `compose_map_layout` 改为先规划所有整饰元素边界、自动避让碰撞，再插入；插入后重设几何并关闭 `AutoTransform`，避免图例/比例尺激活时覆盖预设位置。结果返回 `layout_placements`、`collision_resolved` 和 `layout_overlaps`。

### Fixed

- 页面尺寸或单位与参考不一致时中止全部布局写入，不再把参考绝对坐标写入不同页面；无边界元素明确标记 unsupported，不再依赖原生载荷默认位置造成堆叠。
- 原生图例 `AutoFit` 关闭，参考元素在完整刷新前后按索引重设几何；`ReplicaElementMarker|index` 标记支持按计划定位，重复执行仍可精确替换去重后的实例。
- `close_arcmap_discard.py` 按目标 PID 过滤可见确认框，并优先向 ArcMap 主窗口发送 `WM_CLOSE`，修复系统其他窗口的“否”按钮被误点击的问题；全程绝不保存。
- 复刻核验按参考 `layout_overlaps.redundant_element_indices` 过滤后再比对，并要求当前 `layout_overlaps.clean=true`；原生图例因实时内容自适应的边界差异单独列出，不伪装成精确一致。

### Verification

- v0.14.5 已安装并运行，`/health` 返回 `plugin_version=0.14.5`、`tool_count=30`。真实参考 MXD 自动识别 2 组重复：图例重叠 58.21%、指北针重叠 80.08%；去重后剩余碰撞 0。
- 最终 44 条真实本地桥命令全部 done、0 failed；7 图层逐项回读一致；布局 7 个参考元素中主动去重 2 个，写入 5 个，3 个地图环绕元素全部关联当前 MapFrame，`layout_overlaps.clean=true`。
- 原生图例仍按内容自适应：参考边界 `(7.7068, 1.1162, 8.8746, 5.4416)` → 实际 `(7.7068, 1.1162, 8.5967, 1.6251)`，已在结构化结果与 HTML 报告中明确列出；不声称所有版面边界精确一致或像素级视觉一致。
- 核心断言 420 项、MCP 30 工具发现、模拟桥 9 次调用、安装器 6 项测试通过；参考与基准 MXD SHA256 前后一致，当前 MXD 未保存。
- 最终安装包 SHA256 `cc5030860720883c227b143e1c145cf7558d5cd2491d0c3a6c47d6df6b5dac90`。
- 证据：`dist/v0145-layout-overlap-report.html`、`dist/v0145-sh-replication-report.html`、`dist/v0145-sh-replication-result.json`、`dist/v0145-overlap-problem.png`、`dist/v0145-overlap-after.png`、`dist/v0145-overlap-before-layout.json` / `dist/v0145-overlap-after-layout.json`。

### Known limitations

- 原生图例高度可能随实时图层内容自适应；不同 MXD 的图例布局仍需人工视觉确认。
- 未做像素级视觉差异核验、未导出成图、未执行 30 分钟长稳测试；同名重复判定基于 45% 重叠阈值，阈值外的有意重叠仍会保留。

## [0.14.4] - 2026-11-09

### Added

- 新增独立 `ToolTracePanel`：工具执行记录默认收起为一行，标题实时汇总总数、done 和 failed/blocked；点击标题展开为固定 190 px 的详情区，再点击收起为 30 px，不再用长参数消息撑高会话区。
- Agent 与外部 MCP/本地桥记录统一进入该组件；每条记录压缩为单行，保留命令序号、来源、状态、工具名、关键参数、真实耗时和结果摘要。详情最多保留最近 500 行，新对话或恢复会话时清空当前轨迹。
- 新增 `mcp/trigger_tool_trace.py` 与 `tools/check_tool_trace_panel.py`，用真实只读工具调用和 Win32/UI Automation 验收折叠、展开、截图、滚动条及滚轮位置变化；`tools/check_external_trace_ui.py` 同步断言会话 RichEdit 中不再出现外部工具长消息。

### Fixed

- ArcMap 宿主消息循环下，原生多行 EDIT 控件对滚轮消息的默认响应不稳定；详情控件现显式把 `WM_MOUSEWHEEL` 转为逐行垂直滚动，同时保留水平/垂直滚动条和长行不折行显示。

### Verification

- v0.14.4 已安装并运行，`/health` 返回 `plugin_version=0.14.4`、`tool_count=30`；12 次真实只读 MCP 调用全部 done、0 failed。
- 实机验证收起/展开状态与详情可见性同步切换，双滚动条存在；从顶部发送向下滚轮输入后位置 `0 → 3`。外部轨迹位于折叠详情区，会话 RichEdit 外部轨迹计数为 0。
- 核心断言 407 项、MCP 30 工具发现、模拟桥 9 次调用、安装器 6 项测试通过。
- 最终安装包 SHA256 `f42beae54f8ef848e7844c7e4837eb7d6ae960d824b0c3d6e62f8d5b5f07e0cf`。
- 证据：`dist/v0144-tooltrace-ui-check.json`、`dist/v0144-tooltrace-collapsed.png`、`dist/v0144-tooltrace-expanded.png`、`dist/v0144-panel-trace-check.txt`。

## [0.14.3] - 2026-11-09

### Performance

- 新增只读参考快照缓存：按完整路径、文件大小和 UTC 写入时刻签名，5 分钟 TTL、最多 4 份；同一参考 MXD 的重复 `inspect_mxd_style` / `apply_reference_layout` 不再反复打开文档和生成原生载荷。文件一旦变化立即失效，不返回陈旧样式。
- `apply_reference_layer_style` 新增 `refresh` 参数：连续写入多个图层时可对前面的调用传 `refresh=false`，最后一次写入或 `apply_reference_layout` 统一刷新，避免每层全量重绘。复刻协议与外部脚本已同步使用。
- 工具执行统计改为内存滚动记录，逐条磁盘日志改为仅记录慢调用/失败调用；`/health` 返回总数、失败数、成功率、均值、P95、最大值和最近调用。
- 外部 MCP / 本地桥调用统一发布到 Agent 面板，显示命令序号、工具名、关键参数、状态、来源和真实耗时；`/health` 调用不污染面板轨迹。工具名与状态为 done/failed，重复护栏仍显示 blocked。
- 布局元素自定义标记改为在所有 `UpdateElement / FitToBounds` 操作之后重新写入，修复部分图例标记丢失导致重复执行只替换 4/6 个元素的问题。

### Verification

- 同一台机器同组实机测量：10 次参考 MXD 解析均值 650.22 ms → 140.92 ms（首次冷启动 1129.28 ms，随后 9 次缓存命中约 31.1 ms/次）；缓存命中 15 次、失效 0 次。
- 七图层连续写入均值 433.43 ms/次 → 61.74 ms/次（下降 85.8%）；布局首次写入 3294.83 ms → 1260.31 ms（下降 61.7%）；完整 44 条复刻命令合计 18772.6 ms → 7858.0 ms（下降 58.1%）。
- 连续 3 次布局写入替换次数 `[0, 6, 6]`，布局元素数始终为 7，无副本累积；最终 44 条复刻命令全部 done，7 图层与 7 布局元素逐项一致，0 failed / 0 unsupported。
- 外部工具桥计数 152，Agent 面板 RichEdit 实测可见 152 条“外部工具执行记录”；`/health` 成功率 100%。
- 核心断言 405 项、MCP 30 工具发现、模拟桥 9 次调用、安装器 6 项测试通过；参考与基准 MXD 的 SHA256 前后一致，当前 MXD 未保存。
- 最终安装包 SHA256 `ab6b7a04ed2cbaca8f4fbc6ce3a1b9d42f0ed8ec5849bc0f865cdb8369ede954`。
- 新增 `mcp/performance_test.py`、`tools/make_performance_report.py`、`tools/check_external_trace_ui.py`、`tools/inspect_arcmap_windows.py`；报告位于 `dist/v0143-performance-report.html`、`dist/v0143-performance-comparison.csv` 与 `dist/v0143-sh-replication-report.html`。

### Known limitations

- 重复布局写入平均仍需约 2791.62 ms，是后续主要优化候选；布局首次写入已明显快于基线。
- 未做像素级视觉差异核验、未导出成图、未执行 30 分钟长稳测试；属性/布局回读闭环不等于所有 MXD 的通用视觉一致性保证。

## [0.14.2] - 2026-11-09

### Added

- 新增 `get_layout_style` 与 `apply_reference_layout`，工具总数 28 → 30。前者只读读取当前内存 PageLayout 的页面、元素类型/名称/边界/文字/字号/比例/地图关联；后者按参考 MXD 原生布局载荷恢复页面元素，保留当前主图框并调整边界与比例，按实例顺序补齐重复图例、指北针、比例尺和标题。
- 新增原生 ArcObjects 持久化载荷：符号、标注类和布局元素通过 `IPersistStream` / `IMemoryBlobStream` 保存为 CLSID + Base64，在同一 ArcGIS Desktop 进程内恢复原生符号类型、原生标注类与布局元素；载荷上限 1 MB，失败时明确报告，不以近似符号冒充参考。
- 新增 `ToolExecutionTrace`：Agent 面板显示命令序号、工具名、关键参数及 `done / failed / blocked` 结果；重复调用护栏拦截的命令不会被写成已执行。
- 新增 `mcp/replicate_sh_result.py`、`tools/make_replication_report.py` 和独立 `tools/ArcObjectsPayloadProbe`：记录真实工具调用、生成命令轨迹/CSV/HTML 报告，并隔离诊断 ArcObjects 持久化问题。

### Fixed

- 修复直接持久化 `MapSurroundFrame` 时活动地图反向引用触发 COM 递归 / ArcMap StackOverflow 退出：先经 `IObjectCopy` 生成脱离文档的深拷贝，再保存载荷；`MapFrame` 本身不进入普通持久化路径。
- 复合点/线符号不再被误标为 unsupported：读取 `multi-layer-marker`、`multi-layer-line`、`cartographic-line` 等符号族，并以原生载荷为权威；简单颜色、尺寸、描边继续作为可读核验字段。
- `apply_reference_layer_style` 恢复并验证参考标注的 `WhereClause`（如 `"CLASS" = 'GL03'`）；普通 `set_layer_labels` 仍清空旧过滤条件，防止残缺 SQL 重现。原生标注载荷恢复失败时不再提前清空现有标注类。
- 布局元素恢复后重新关联当前 `MapFrame` / `FocusMap`；同名重复元素按实例顺序保留。图例通过原生 `FixedFrame / AutoColumns / AutoFit` 维持参考框边界，重复执行只替换带插件标记的元素。
- 命令轨迹预览省略 Base64 原生载荷，保留图层/布局名称及“完整对象已原样传入”说明，避免面板被长文本淹没。

### Verification

- 核心断言 381 项通过（新增布局计划、重复同名元素、原生载荷序列化、命令轨迹状态与参数压缩等断言）；MCP 30 工具发现、模拟桥 9 次调用、安装器 6 项测试通过。
- 真实参考 `E:\arcgis\gis课\Chp5\Ex1\Result\SH_result.mxd`、基准 `shanghai.mxd`：44 条最终工具命令全部成功；7 图层逐项回读一致，15 个原生符号载荷字节一致，7 个原生标注类恢复；布局 7 个元素写入并核验一致（5 个地图环绕元素全部关联当前 MapFrame），0 failed / 0 unsupported。
- 先人为扰动 7 个图层与道路标注，再复刻并回读，证明 before → after 真实变化；参考与基准磁盘 SHA256 前后一致，当前 MXD 未保存，未调用 `export_map` / `open_mxd`，源数据未修改。
- v0.14.2 已安装并运行，`/health` 返回 `plugin_version=0.14.2`、`tool_count=30`。最终安装包 SHA256 `3072293fbeafc1e9c64c7f8d5796cdbf3146afd0fb2531673f2be3202b1bec75`。
- 结果存档：`dist/v0142-sh-replication-result.json`、`dist/v0142-sh-replication-commands.json` / `.csv`、`dist/v0142-sh-replication-report.html`、`dist/v0142-sh-reference-native.json`。

### Known limitations

- 未内置参考图与结果图的像素级视觉差异核验；未给出导出路径，因此本轮未导出图片。
- 栅格 renderer、比例符号、点密度及多标注类的完整写入仍是后续缺口；本次参考未覆盖这些类型。
- 30 分钟长稳测试尚未执行；原生载荷限定同一 ArcGIS Desktop 进程/版本内使用。

## [0.14.1] - 2026-11-05

### Added

- 新增 `apply_reference_layer_style` 工具：把 `inspect_mxd_style` 返回的单个图层样式对象原样写入当前文档对应图层，支持可见性、透明度、Simple / UniqueValues / ClassBreaks renderer 的逐类参考颜色与尺寸、描边、断点、标注（字段/字号/颜色/显示开关）；逐项返回 `applied / failed / unsupported` 及参考值与实际值。
- 新增 `get_layer_style` 工具：用同一套只读提取逻辑读取当前文档内存中的真实图层样式，输出格式与参考图层对象一致，供"应用 → 回读"逐项核验。
- 工具总数 26 → 28；插件、ToolCatalog、MCP、复刻协议同步接入。复刻协议阶段 4 要求优先用 `apply_reference_layer_style`，阶段 6 要求用 `get_layer_style` 与参考逐项比对，failed/unsupported 不得计为完成。
- 新增可复用的实机闭环验收脚本 `mcp/replication_live_test.py`：先人为扰动当前文档样式，再按参考复刻，最后回读比对，证明属性发生了真实改变而非原本一致。

### Fixed

- 参考标注即使 `enabled=false` 也会按参考字段/字号/颜色重建标注类并清空 WhereClause，再同步显示开关，不再只关显示而留下旧参数。
- 标注表达式保留参考原始拼写（如 `[Name]` 不被当前要素类的 `NAME` 覆盖），字段仍先经过 `FindField` 校验，避免大小写差异造成假不一致。
- 栅格参考样式不再抛异常，改为逐项 `unsupported` 返回；renderer 因字段缺失或不可解析而标记 unsupported 时，其符号项也标记 unsupported 而非 failed。
- 颜色不可解析、字号越界、多标注类、符号超过 64 个均如实标为 unsupported，不臆测数值。

### Verification

- C# 核心断言 357 项通过（新增 38 项：样式计划解析、颜色规范化、超限护栏、工具目录、协议断言）；MCP 28 工具发现、模拟桥 7 次调用、安装器 6 项测试通过。
- 实机闭环：当前文档 `chp4_ex1.mxd`，参考 `chp4_ex1_result.mxd`。先扰动为填充 `#123456` / 透明度 77 / 字号 14，再应用参考 `vector` 图层样式，回读 9 项（renderer、填充色、描边色与宽度、可见性、透明度、标注字段/字号/颜色）全部与参考一致；5 项 applied、0 failed、0 unsupported。
- 合成样式功能验证（明确非真实参考复刻）：unique-values 两色 `#2166AC`/`#B2182B`、class-breaks 断点 0.01/0.05 与 minimum_break 均写入并回读一致；缺失字段返回 unsupported 且 `renderer_applied=false`；栅格参考 3 项 unsupported 且不改动当前 renderer。
- 参考 MXD 与基准 MXD 的 mtime 均未变化；当前文档路径未切换，源数据与参考文档未被修改；ArcMap 全程存活响应。
- v0.14.1 已安装并运行，SHA256 `04faa0b9...`。

## [Unreleased]

- 下一阶段：栅格 renderer 色带/拉伸读取与写入、参考图 vs 结果图的视觉核验、30 分钟长稳测试。

## [0.14.0] - 2026-11-05

### Added

- 新增 `inspect_mxd_style` 工具（插件与 MCP 同步暴露，工具总数 25 → 26）：以 `IMapDocument` 只读打开参考 MXD，提取页面尺寸与单位、数据框与图层顺序、可见性、透明度、数据源、几何类型、Simple/UniqueValues/ClassBreaks renderer、marker/line/fill/text 符号颜色与尺寸、标注类（表达式、字段、字号、颜色、WhereClause）和布局元素（类型、边界、文字、地图比例），并生成结构化复刻清单。
- 复刻清单每项携带 `category / target / status(pending|unsupported|failed) / reference_value / reason`，覆盖 reference、layout、data-frame、layer、renderer、symbol、label、layout-element、map-scale、verification、limitation 十一类。
- 布局元素类型基于接口判定（MapFrame/MapSurroundFrame/TextElement/PictureElement/MarkerElement/LineElement/PolygonElement），不再输出不透明的 `__ComObject`。
- 复刻协议（`ReplicationWorkflow`）升级：`.mxd` 参考必须优先调用 `inspect_mxd_style`；清单存在时必须以它为基准逐项核对；符号颜色、字号、线宽、透明度优先采用参考原始数值；最终汇报必须逐项 `done / failed / unsupported`，严禁把 unsupported 写成完成。
- 提取上限护栏：renderer 类 ≤64、布局元素 ≤100、标注类 ≤8，超限项降级为 unsupported 并如实说明。

### Guarantees

- 参考文件保证只读：不切换当前 ArcMap 文档，不保存参考 MXD；结果显式返回 `read_only / current_document_modified=false / reference_file_modified=false`。
- `unsupported_renderer_count` 大于 0 时结果自带说明：不得声称完整高保真复刻。栅格 renderer 的色带/拉伸参数本版未纳入。

### Verification

- C# 核心断言 319 项通过（新增 72 项：参考样式模型序列化、复刻清单类别与状态、工具目录含 `inspect_mxd_style`、复刻协议断言）。
- MCP 26 工具发现；模拟桥 7 次调用、安装器 6 项测试通过。
- 实机验收（真实参考 MXD `chp4_ex1_result.mxd`，7 图层/1 数据框/GCS_Krasovsky_1940/A4 页面）：成功提取填充色 `#EBF7D0`/`#C3FADF`、描边 `#6E6E6E` 0.4、标注表达式 `[NAME]` 字号 8、地图比例 1:400000、MapFrame 边界；5 个栅格图层如实标记 unsupported；清单 29 项（23 pending / 6 unsupported）。
- 参考文件 mtime 与内容未变；不存在的文件与非 .mxd 路径均返回明确错误。
- 10 次连续 `inspect_mxd_style` 调用平均 191 ms（每次完整打开 MXD 的正常开销），ArcMap 全程存活且响应。
- v0.14.0 已安装并运行，SHA256 `f911c2c5...`。

## [Unreleased]

- 下一阶段 v0.15.0：只读空间分析（缓冲区、叠加统计、字段汇总）。

## [0.13.1] - 2026-11-05

### Fixed

- 修复 `export_map` 的 DPI 像素尺寸错误：此前 72/200/300 DPI 均输出相同像素尺寸，只改元数据。现在按 `目标 DPI ÷ 96` 缩放导出矩形；PNG/JPEG 导出后回读实际宽高和 DPI，不匹配即失败。
- PDF 导出明确返回 `dimensions_verified: false`，不伪造页面尺寸校验结果。

### Performance

- Agent 工具轮次内压缩已完成工具消息，长复刻任务不再把 70+ 条工具消息累积到下一次用户提问。
- MCP 访问本地桥时绕过系统代理，避免 localhost 被代理拦截后返回 502。

### Added

- 相同工具与语义参数连续第 3 次调用会被拦截，要求模型调整参数或如实说明阻塞。
- 桥状态校验所属 ArcMap 进程，过期 PID 不再被继续使用。
- 导出结果新增 `width`、`height`、`screen_dpi`、`active_view` 和校验详情。

### Verification

- C# 核心断言 247 项通过，覆盖导出几何、DPI 边界、重复调用语义比较和上下文压缩。
- MCP 25 工具发现、模拟桥 7 次调用、安装器 6 项测试通过；集成测试强制设置失效代理仍成功访问本地桥。
- 实机导出：72 DPI PNG 792×612、200 DPI JPEG 2200×1700、300 DPI PNG 3300×2550，全部回读一致。
- 50 次真实只读调用 0 错误，平均 14.56 ms、P95 25.08 ms、最大 113.03 ms；压测后 ArcMap 正常响应。
- v0.13.1 已安装并运行，SHA256 `a1f43b06...`。

## [0.13.0] - 2026-11-05

### Added

- 会话记忆：成功完成的用户问题与助手回答按会话自动保存到 `%APPDATA%\ArcMapAI\conversations\sessions`，关闭面板或重启 ArcMap 后恢复最近会话。
- 多会话历史：每次点击“新对话”都会创建独立会话，旧会话文件不会被覆盖；“历史”入口可查看并重新打开旧会话继续对话。
- 恢复会话时同时重建模型上下文，可继续追问上一轮地图操作；切换模型也会保留当前会话上下文。
- 每个会话限制最近 100 条、最多 12 万字符；注入模型时进一步限制为最近 40 条、4 万字符，并始终保留最近一轮。
- 会话文件损坏时安全回退，并保留 `.corrupt-时间戳` 副本；历史列表会跳过损坏或空白文件。
- 新增“全方位复刻”快捷指令与命令栏“复刻”按钮：用户可粘贴参考截图/文件，或通过多选文件对话框选择图片、MXD、文本/CSV/JSON、Shapefile、GeoTIFF 等参考材料。
- 复刻协议按“读取参考 → 检查当前地图 → 制定清单 → 连续执行工具 → 核验 → 汇报”注入；模型首轮只输出计划而未调用工具时自动催促一次执行。

### Performance

- Agent 同一轮多个地图工具改为批量刷新：执行期间跳过 `ActiveView.Refresh/UpdateContents`，整组工具结束后只刷新一次，减少复刻和连续制图时的画面抖动。
- 每轮新请求前压缩已完成工具消息，只保留最近 40 条可见消息/4 万字符；单条工具结果截断到 1.2 万字符并标记，避免无限工具循环造成请求体持续膨胀。
- OpenAI 工具 schema 从每次模型请求重建改为启动时缓存；内联候选框改用客户端坐标，移除按键路径上的 `PointToScreen/PointToClient`。
- 会话记忆序列化与磁盘写入移至后台线程，长回答保存时不再阻塞 UI。

### Fixed

- 修复道路图层损坏的 `road3` 标注类导致的 `FDO error` / `An invalid SQL statement was used`：重建标注时显式清空 `WhereClause`，避免继承残缺 SQL 过滤条件。
- 标注工具现在返回 `where_clause` 和被替换的标注类数量，便于诊断。

### Privacy

- 只保存用户可见的问题和最终回答，不保存截图 Base64、图片二进制或工具调用中间结果。
- 复刻参考文件只把路径注入模型；模型须自行调用只读工具读取，上传不等于已解析。PDF/DOCX/XLSX 等无本地解析器时如实提示限制。
- 会话记忆以 UTF-8 明文保存在当前 Windows 用户的本地 AppData，不会额外上传到其他服务；模型请求仍会携带最近上下文。

### Verification

- C# 核心断言 231 项通过，覆盖多会话、复刻协议、上下文压缩、工具结果截断、工具 schema 缓存、容量限制和损坏文件回退。
- MCP 25 工具发现和安装器 6 项回归通过。
- v0.13.0 已安装并实机加载，SHA256 `f6e09d1a...`；健康接口、真实 MCP 只读调用、7 个图层、道路字段、MXD 只读检查和历史会话恢复通过。
- 安装前自动备份 v0.12.0；真实回滚与重新升级均已执行。高保真复刻和导出 DPI 仍按已知限制继续验收，未标记为正式发布完成。

## [0.12.0] - 2026-11-05

### Added

- 输入框支持从资源管理器直接粘贴文件、粘贴单个完整文件路径，并在附件栏列出和移除文件；移除只取消对话引用，不删除磁盘文件。
- 发送带附件的消息时，模型会收到文件绝对路径与读取说明；文本文件用 `read_text_file`，MXD 用 `inspect_mxd`，只有明确要求时才用 `open_mxd`。
- 新增 `list_directory`、`read_text_file`、`inspect_mxd`、`open_mxd`、`copy_file`、`delete_file` 六个文件工具，`delete_file` 只移入回收站且不支持目录。

### Changed

- Agent 工具循环取消 8 轮硬上限；模型持续返回工具调用时继续执行，直到任务完成、用户取消或 ArcMap 关闭。
- Pin/自动隐藏切换时合并短暂 Resize 事件；面板临时变窄时收起候选框，恢复宽度后按用户保存的高度重新显示，候选框不再越出面板右边界。

### Verification

- C# 核心断言 167 项通过，覆盖候选框正常/窄宿主/低高度/重复布局。
- MCP 25 工具发现通过，6 项安装器测试通过。
- v0.12.0 构建成功并已安装，SHA256 `dbb2e3cd...`；面板显示 `v0.12.0`，`/health` 返回 `plugin_version=0.12.0`、`tool_count=25`。
- Pin 候选框几何已通过 167 项核心断言；真实停靠视觉切换与附件、无限轮次仍需在实际任务中持续验收。

### Known limitations

- Pin 切换后 ArcMap 原生自动隐藏容器宽度仍由 ArcMap 管理；本版只修复面板内部越界和重复布局，不强制锁定宿主宽度。
- `delete_file` 依赖 Windows 回收站；网络共享或禁用回收站的环境可能失败，工具会如实返回错误。

## [0.11.0] - 2026-11-04

### Added

- 每个模型可保存“思考模式”：自动、开启、关闭。
- 每个模型可保存“思考强度”：低、中、高，默认高。
- 思考请求按接口域名自动适配：
  - Qwen/DashScope/阿里云/SiliconFlow/ModelScope：`enable_thinking`、`thinking_budget`（1024/4096/16384）。
  - OpenAI：`reasoning_effort`。
  - GLM/智谱/火山/DeepSeek：`thinking` 对象。
- 默认“自动”不附加任何思考字段，旧模型配置自动迁移且不改变请求行为；开启思考时默认使用高强度。
- 思考强度控件在自动/关闭模式下禁用，避免误配置。

### Verification

- C# 核心断言增至 158 项，覆盖三种思考协议、自动模式和非法值回退。
- v0.11.0 实机加载，面板显示版本号，设置窗口布局完整。
- 旧配置迁移后显示“自动 + 高”，未发送任何真实模型请求。
- 构建、MCP 协议和模拟桥回归通过。

### Known limitations

- 未使用真实付费模型验证各服务商的思考参数；建议先以“自动”模式确认接口兼容，再开启低强度测试。
- OpenAI 兼容服务通常无法强制关闭内置推理，选择“关闭”时可能只是省略参数。

## [0.10.1] - 2026-11-04

### Added

- 面板标题旁显示插件版本。
- `/health` 返回插件版本、工具数、启动时间和运行时长；`get_map_info` 返回插件版本。
- 日志统一写入 `%LOCALAPPDATA%\ArcMapAI\logs\arcmap-ai.log`，1 MB 轮转，最多保留 3 份。
- `build.py` 自动探测 ArcGIS 安装目录、GAC 中的 ArcObjects 版本和 MSBuild；支持环境变量和命令行覆盖。
- 构建时校验 `ArcMapAIInfo.cs`、`Config.esriaddinx` 和插件包版本一致。
- `install.py` 提供 status/install/rollback，校验 AddInID、包结构、SHA256，并自动备份上一版。
- 新增 144 项 C# 核心逻辑断言、6 项 Python 交付测试和 Windows GitHub Actions。

### Fixed

- 面板销毁时取消进行中的模型 HTTP 请求并释放 HttpClient，避免关闭 ArcMap 后残留无窗口进程（待实机复验）。
- 安装器进程检测改为大小写不敏感，避免 ArcMap 运行时误判为未运行。

### Verification

- v0.10.1 实机安装成功，旧版自动备份。
- `/health` 返回 `plugin_version=0.10.1`、`tool_count=19`、运行时长。
- 指令框从 207px 拖到 287px，`PopupRows=11` 成功持久化。
- 候选内 Enter 只填入指令，不发送。
- 布局整饰成功生成标题、图例、比例尺、指北针和来源；连续执行两次截图零差异。
- ArcMap 关闭后无残留进程，`bridge.json` 清理，日志记录 bridge stopped。
- ArcMap 测试副本已删除，原始 MXD 保留。
- GitHub Actions：MCP 协议、模拟桥、C# 核心逻辑、Python 交付测试全部通过。

### Known limitations

- “候选关闭后 Enter 发送”和中文输入法确认尚未在自动 UI 测试中覆盖。
- 图片视觉请求、文件 GDB、JPEG/PDF 导出仍待补充实机场景。

## [0.10.0] - 2026-11-04

### Added

- 指令候选框顶部可拖动调整高度，并记住用户选择的行数。
- `compose_map_layout`：向当前布局添加标题、图例、比例尺、指北针和来源说明，支持切换到布局视图。
- 制图准则提示可通过 `compose_map_layout` 自动添加版面要素。

### Changed

- 候选项保持原生列表框；高度受面板可用空间约束。
- 布局整饰重跑只替换 `ArcMapAI.*` 同名元素。

### Fixed

- 拖动候选框时避免因输入框失焦而被误关闭。

### Known limitations

- `compose_map_layout` 和拖动候选框仍需完成发布前 UI 验收。
- 布局元素位置为自动估算，复杂版面需要人工微调。

## [0.9.0] - 2026-11-04

### Added

- `get_cartography_guidelines` 内置通用制图准则：设计原则、配色、分级、标注、版面、导出和检查表。
- 准则来源：Esri 五项制图设计原则、ColorBrewer、USGS US Topo Product Standard。

### Changed

- 栅格和分级配色默认色带改为 `viridis`；新增 `blues`、`yl-or-rd`、`brbg`。
- 唯一值配色默认使用 ColorBrewer `Dark2` 八色，不再随机生成。
- 分级默认 5 级，并在少于 3 级或多于 7 级时给出建议。

## [0.8.1] - 2026-11-04

### Changed

- 指令候选打开时 `Enter`/`Tab` 只填入指令；候选关闭时 `Enter` 直接发送。
- `Shift+Enter` 换行。

### Fixed

- 中文输入法确认候选词时不再误发送或误选指令。

## [0.8.0] - 2026-11-04

### Added

- `set_graduated_colors`：面/线/点图层按数值字段做分位数或等间距分级配色。
- `set_unique_value_colors`：按分类字段生成唯一值配色。
- “专题配色”快捷指令。

## [0.7.0] - 2026-11-04

### Added

- `set_raster_symbology`：栅格色带、拉伸、波段、反转。
- `set_vector_symbology`：矢量单色填充、描边、线宽、点大小、透明度。
- `set_layer_labels`：按字段开启标注并设置字号和颜色。
- 新增“栅格配色”“矢量配色”“图层标注”快捷指令。

### Fixed

- 栅格图层可直接从黑白改为彩色，源数据保持不变。

## [0.6.0] - 2026-11-04

### Added

- AI 面板支持 `Ctrl+V` 粘贴截图或图片文件。
- 图片最长边自动压缩到 1600 像素，并以 OpenAI `image_url` 视觉消息发送。
- 支持图片预览、替换、移除和仅图片发送。

## [0.5.1] - 2026-11-04

### Changed

- 指令候选改为原生列表框，移除自绘徽标、说明和多余视觉层级。
- 候选只显示指令名与使用次数。

## [0.5.0] - 2026-11-04

### Added

- 记录快捷指令使用次数和最后使用时间，默认高频优先。
- 支持 A–Z 首字母排序切换，并持久化排序偏好。
- 新增“专题配色”前置的指令使用统计能力。

## [0.4.1] - 2026-11-04

### Added

- 输入 `/` 或 `/ai` 时在输入框上方直接弹出候选列表。
- 支持继续输入筛选、↑↓ 选择、Enter/Tab 填入、鼠标点击、Esc 关闭。
- 候选列表高度初始为 6 行。

## [0.4.0] - 2026-11-04

### Added

- 首个公开仓库版本：ArcMap AI Add-in。
- 本地安全 HTTP 桥与 FastMCP 服务。
- 12 个基础地图工具：地图/图层读取、缩放、选择、图层显隐和增删、导出。
- 多模型 OpenAI Chat Completions 配置、DPAPI Key 存储。
- 指令集与基础 GIS 快捷指令。
