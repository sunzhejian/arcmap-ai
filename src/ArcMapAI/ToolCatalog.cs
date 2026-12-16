using System.Collections.Generic;

namespace ArcMapAI
{
    internal static class ToolCatalog
    {
        private static readonly List<Dictionary<string, object>> CachedTools = BuildOpenAiTools();

        // The schema is immutable after startup. Reusing it avoids rebuilding
        // the nested tool definitions on every Agent tool round.
        public static List<Dictionary<string, object>> CreateOpenAiTools()
        {
            return CachedTools;
        }

        private static List<Dictionary<string, object>> BuildOpenAiTools()
        {
            List<Dictionary<string, object>> tools = new List<Dictionary<string, object>>();
            tools.Add(Tool("get_cartography_guidelines", "读取内置通用制图准则：设计原则、配色选择、分级、地图要素、标注、栅格显示和导出检查清单。制作或评审地图前使用。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("list_directory", "列出指定目录中的子目录和文件，用于浏览路径、查找 MXD/数据/文档。仅读取目录，不修改文件。", ObjectSchema(new Dictionary<string, object>
            {
                { "path", Parameter("string", "要列出的目录绝对路径") },
                { "search_pattern", Parameter("string", "文件筛选通配符，默认 *，如 *.mxd 或 *.shp") },
                { "max_items", Parameter("integer", "返回条目上限 1-1000，默认 200") }
            }, new[] { "path" })));
            tools.Add(Tool("read_text_file", "读取文本文件内容，支持 txt/md/csv/json/xml/py/cs/sql/log 等，自动识别 UTF-8/UTF-16/GB18030；二进制 MXD 使用 inspect_mxd。", ObjectSchema(new Dictionary<string, object>
            {
                { "path", Parameter("string", "文本文件绝对路径") },
                { "max_chars", Parameter("integer", "最大返回字符数，默认 20000，范围 100-100000") }
            }, new[] { "path" })));
            tools.Add(Tool("inspect_mxd", "不切换当前 ArcMap 文档，只读取指定 MXD 的数据框、图层、类型、可见性和文件元数据。", ObjectSchema(new Dictionary<string, object>
            {
                { "path", Parameter("string", "MXD 文件绝对路径") }
            }, new[] { "path" })));
            tools.Add(Tool("inspect_mxd_style", "只读提取参考 MXD 的高保真样式：数据框、图层顺序、renderer/符号颜色与尺寸、标注、透明度、页面和布局元素，并生成复刻清单；不切换文档、不修改参考文件。", ObjectSchema(new Dictionary<string, object>
            {
                { "path", Parameter("string", "参考 MXD 文件绝对路径") }
            }, new[] { "path" })));
            tools.Add(Tool("inspect_map_image", "只读分析参考照片/截图：返回尺寸、归一化裁剪区、主色及占比、非白色内容颜色和内容边界，辅助把视觉判断转成可复核的复刻值；支持 x/y/width/height 均为 0-1 的 crop。", ObjectSchema(new Dictionary<string, object>
            {
                { "path", Parameter("string", "PNG/JPEG/BMP/GIF/TIFF 图片绝对路径") },
                { "crop", ObjectParameter("可选归一化裁剪区 {x,y,width,height}，各项 0-1，用于排除软件界面、只分析地图区域") }
            }, new[] { "path" })));
            tools.Add(Tool("compare_map_images", "只读比较参考照片与复刻导出图：归一化尺寸后计算 MAE、RMSE、相似度、宽高比差异、8×8 区域平均色差及变化区域，并返回双方主色和内容边界。支持分别设置 reference_crop/candidate_crop 对齐截图；用于照片复刻后的定量核验，不把数值相似冒充语义一致。", ObjectSchema(new Dictionary<string, object>
            {
                { "reference_path", Parameter("string", "参考照片绝对路径") },
                { "candidate_path", Parameter("string", "复刻或导出图片绝对路径") },
                { "reference_crop", ObjectParameter("可选参考图归一化裁剪区 {x,y,width,height}，各项 0-1") },
                { "candidate_crop", ObjectParameter("可选候选图归一化裁剪区 {x,y,width,height}，各项 0-1") }
            }, new[] { "reference_path", "candidate_path" })));
            tools.Add(Tool("compare_mxd_style", "只读比较参考 MXD 与当前内存文档，或比较两个磁盘 MXD：逐项返回页面、数据框、图层顺序、可见性/透明度、renderer、符号颜色/尺寸/分级值、标注、布局文字/字号/边界/比例/地图关联的 reference_value 与 candidate_value，并区分 different/missing/extra/warning/unsupported。用于复刻前差异清单和应用后的精准核验，不修改任何文件。", ObjectSchema(new Dictionary<string, object>
            {
                { "reference_path", Parameter("string", "作为基准的参考 MXD 绝对路径") },
                { "candidate_path", Parameter("string", "可选：第二个磁盘 MXD 绝对路径；省略时比较当前 ArcMap 内存文档") },
                { "deduplicate_overlaps", Parameter("boolean", "是否忽略参考中按复刻规则应主动去重的高重叠地图环绕元素，默认 false；与 apply_reference_layout 默认核验时可传 true") },
                { "compare_data_sources", Parameter("boolean", "是否把图层数据源路径差异列为 warning，默认 false") }
            }, new[] { "reference_path" })));
            tools.Add(Tool("get_layer_style", "只读读取当前文档中指定图层的真实显示样式（renderer、符号颜色与尺寸、标注、透明度、可见性），输出格式与 inspect_mxd_style 的图层对象一致；用于应用参考样式后逐项回读核验。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "图层名称或 list_layers 返回的 path") }
            }, new[] { "layer" })));
            tools.Add(Tool("apply_reference_layer_style", "把 inspect_mxd_style 返回的单个图层样式对象应用到当前文档对应图层：可见性、透明度、simple/unique-values/class-breaks renderer 的逐类参考颜色与尺寸、原生符号、标注及过滤条件；逐项返回 applied/failed/unsupported，不修改源数据和参考 MXD。连续写入多个图层时，可对前面的调用传 refresh=false，最后一层或后续布局工具负责刷新。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer_style", ObjectParameter("inspect_mxd_style 返回的 data_frames[].layers[] 中某一个图层对象，原样传入，不要改写数值") },
                { "layer", Parameter("string", "可选：当前文档目标图层名称或 list_layers 的 path；省略时用参考样式中的图层名") },
                { "apply_labels", Parameter("boolean", "是否同步应用参考标注，默认 true") },
                { "refresh", Parameter("boolean", "是否在本层写入后立即刷新视图与内容列表，默认 true；批量写入时可延迟到最后一个工具") }
            }, new[] { "layer_style" })));
            tools.Add(Tool("get_layout_style", "只读读取当前 ArcMap 内存中的 PageLayout：页面尺寸、单位、每个布局元素的类型/名称/边界/文字/字号/颜色/比例/地图关联，以及同名高重叠重复元素与其余组件碰撞的结构化报告；用于 apply_reference_layout 后回读核验。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("apply_reference_layout", "按参考 MXD 的原生布局载荷复刻当前文档 PageLayout：核对页面，保留当前主图框并恢复参考边界与比例，再逐个恢复标题、图例、指北针、比例尺等元素并关联当前地图。默认跳过同名且高重叠的最下层重复地图环绕元素，避免组件叠压；可通过 deduplicate_overlaps=false 严格逐元素复制。页面不一致时中止写入；原生图例内容可能自适应，边界差异由 get_layout_style 如实报告，不伪装为完全一致。逐项返回 applied/verified/failed/unsupported/deduplicated。不保存当前 MXD、不修改参考或源数据。", ObjectSchema(new Dictionary<string, object>
            {
                { "reference_path", Parameter("string", "参考 MXD 文件绝对路径；插件会在 ArcMap 内只读打开并提取原生布局载荷") },
                { "switch_to_layout", Parameter("boolean", "是否把活动视图切换到布局视图，默认 false") },
                { "deduplicate_overlaps", Parameter("boolean", "是否跳过同名高重叠的重复地图环绕元素，默认 true；false 时按参考逐元素原样恢复") }
            }, new[] { "reference_path" })));
            tools.Add(Tool("open_mxd", "在当前 ArcMap 中打开指定 MXD。不会自动保存当前文档；有未保存修改时由 ArcMap 弹出确认。仅用户明确要求打开/切换文档时调用。", ObjectSchema(new Dictionary<string, object>
            {
                { "path", Parameter("string", "MXD 文件绝对路径") }
            }, new[] { "path" })));
            tools.Add(Tool("copy_file", "复制文件到新路径，等价于复制后粘贴。禁止覆盖已存在的文件，目标目录必须已存在。", ObjectSchema(new Dictionary<string, object>
            {
                { "source_path", Parameter("string", "源文件绝对路径") },
                { "destination_path", Parameter("string", "目标文件绝对路径；必须不存在") }
            }, new[] { "source_path", "destination_path" })));
            tools.Add(Tool("delete_file", "把单个文件移入 Windows 回收站，不是永久删除；不支持目录。只有在用户明确要求删除该文件并确认路径后才可调用。", ObjectSchema(new Dictionary<string, object>
            {
                { "path", Parameter("string", "要移入回收站的文件绝对路径") }
            }, new[] { "path" })));
            tools.Add(Tool("extract_zip", "把 .zip 压缩包解压到全新目录：拒绝覆盖已存在的目标，拒绝绝对路径、盘符或 .. 越界条目，并限制条目数与解压总字节。仅读取压缩包，不修改它。", ObjectSchema(new Dictionary<string, object>
            {
                { "archive_path", Parameter("string", "要解压的 .zip 绝对路径") },
                { "destination_directory", Parameter("string", "解压目标目录绝对路径；必须不存在，父目录必须已存在") },
                { "max_entries", Parameter("integer", "条目数上限，默认 5000，范围 1-100000") },
                { "max_total_bytes", Parameter("integer", "解压总字节上限，默认 2147483648") }
            }, new[] { "archive_path", "destination_directory" })));
            tools.Add(Tool("get_map_info", "读取当前 MXD、活动视图、坐标系、范围和图层数量。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("list_layers", "列出当前地图全部图层（含图层组），返回可用于后续工具的 path、名称、类型和可见性。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("get_layer_fields", "读取矢量图层字段名、别名和类型。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 list_layers 返回的 path") } }, new[] { "layer" })));
            tools.Add(Tool("zoom_to_layer", "缩放当前视图到指定图层完整范围。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 path") } }, new[] { "layer" })));
            tools.Add(Tool("zoom_to_full_extent", "缩放到当前地图全图范围。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("zoom_to_selection", "缩放到当前选中要素；若没有选中要素会返回错误。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("set_layer_visibility", "设置图层显示或隐藏，不删除数据。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 path") }, { "visible", Parameter("boolean", "true 显示，false 隐藏") } }, new[] { "layer", "visible" })));
            tools.Add(Tool("set_raster_symbology", "修改栅格图层的显示色带与拉伸，不修改源数据。单波段黑白结果图改成彩色时应优先调用；先 list_layers 确认栅格图层。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "栅格图层名称或 path") },
                { "color_ramp", EnumParameter("内置色带；有序数据默认 viridis，发散数据用 blue-red/brbg，高程可用 terrain；传 colors 时自定义颜色优先", "viridis", "blues", "yl-or-rd", "blue-red", "brbg", "terrain", "warm", "cool", "grayscale", "spectral") },
                { "colors", StringArrayParameter("可选的自定义色带颜色，2-8 个十六进制颜色，如 [\"#2166AC\", \"#B2182B\"]；优先于 color_ramp") },
                { "stretch_type", EnumParameter("拉伸方式，默认 min-max", "min-max", "std-dev", "histogram", "none") },
                { "band_index", Parameter("integer", "用于渲染的波段索引，从 0 开始，默认 0") },
                { "invert", Parameter("boolean", "是否反转色带，默认 false") }
            }, new[] { "layer" })));
            tools.Add(Tool("get_raster_info", "只读读取栅格图层事实：波段数、行列数、像元类型、像元大小、范围、坐标系、已计算的统计值（最小/最大/均值/标准差）与当前 renderer 类型；不计算统计、不写盘。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "栅格图层名称或 list_layers 返回的 path") },
                { "band_index", Parameter("integer", "波段索引，从 0 开始，默认 0") }
            }, new[] { "layer" })));
            tools.Add(Tool("set_raster_classified_colors", "把栅格图层改为分级色带（classify-color-ramp）renderer：传 breaks（每级下界，严格递增，最后一级延伸到栅格最大值）或 class_count + method（equal-interval / quantile / natural-breaks）；colors 数量需等于分级数，或传 2-8 个色带颜色由插件线性插值；labels 可选。写入后回读断点与颜色并如实返回是否一致；不修改源数据。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "栅格图层名称或 path") },
                { "breaks", NumberArrayParameter("可选：每级下界，必须严格递增，2-64 个；第一级下界通常取栅格最小值；与 class_count 二选一", 2, 64) },
                { "class_count", Parameter("integer", "分级数 2-64，默认 5；未传 breaks 时使用") },
                { "method", EnumParameter("自动分级方法，默认 manual（需配合 breaks）", "manual", "equal-interval", "quantile", "natural-breaks") },
                { "colors", StringArrayParameter("每级颜色（十六进制）；数量等于分级数，或 2-8 个色带颜色由插件插值", 1, 64) },
                { "labels", StringArrayParameter("可选：每级图例文字，数量必须等于分级数", 1, 64) },
                { "sort_ascending", Parameter("boolean", "图例是否按升序排列，默认 true") }
            }, new[] { "layer", "colors" })));
            tools.Add(Tool("move_layer", "调整数据框顶层图层顺序：position 可选 top、bottom、up、down；不修改数据、不保存 MXD。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "图层名称或 list_layers 返回的 path；仅支持数据框顶层图层") },
                { "position", EnumParameter("目标位置", "top", "bottom", "up", "down") }
            }, new[] { "layer", "position" })));
            tools.Add(Tool("set_layer_transparency", "设置任意支持透明度的图层（图层组、矢量或栅格）透明度 0-100；仅修改当前 MXD 显示，不修改源数据。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "图层名称或 list_layers 返回的 path") },
                { "transparency", Parameter("integer", "透明度百分比，0-100，0 为不透明") }
            }, new[] { "layer", "transparency" })));
            tools.Add(Tool("set_vector_symbology", "把矢量图层设置为单色符号，可改填充色、描边、线宽、点大小和透明度；仅修改当前 MXD 显示。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "矢量图层名称或 path") },
                { "fill_color", Parameter("string", "面或点的填充色，十六进制，默认 #4E79A7") },
                { "outline_color", Parameter("string", "面图层描边色，十六进制，默认 #FFFFFF") },
                { "line_color", Parameter("string", "线图层颜色，十六进制，默认 #4E79A7") },
                { "line_width", Parameter("number", "线宽，单位点，0.1-20，默认 1") },
                { "marker_size", Parameter("number", "点符号大小，2-50，默认 6") },
                { "transparency", Parameter("integer", "图层透明度，0-100，默认 0") }
            }, new[] { "layer" })));
            tools.Add(Tool("set_graduated_colors", "按数值字段制作分级配色专题图。使用前先 get_layer_fields 确认数值字段；默认分位数 5 级。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "矢量图层名称或 path") },
                { "field", Parameter("string", "数值字段名，例如 AREA、POPULATION") },
                { "class_count", Parameter("integer", "分级数，2-10，默认 5") },
                { "method", EnumParameter("分级方法，默认 quantile 分位数", "quantile", "equal-interval") },
                { "color_ramp", EnumParameter("内置色带；有序数值默认 viridis，发散数据用 blue-red/brbg；传 colors 时自定义颜色优先", "viridis", "blues", "yl-or-rd", "blue-red", "brbg", "terrain", "warm", "cool", "grayscale", "spectral") },
                { "colors", StringArrayParameter("可选的自定义分级色带，2-8 个十六进制颜色") },
                { "outline_color", Parameter("string", "面描边色，十六进制，默认 #FFFFFF") },
                { "line_width", Parameter("number", "线宽或描边宽度，0.1-20，默认 0.6") },
                { "marker_size", Parameter("number", "点时点大小，2-50，默认 6") }
            }, new[] { "layer", "field" })));
            tools.Add(Tool("set_unique_value_colors", "按分类字段制作唯一值配色专题图，每个唯一值自动分配 Dark2 定性色带颜色。分类数超过 8 时会重复颜色并给出提示。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "矢量图层名称或 path") },
                { "field", Parameter("string", "分类字段名，例如 NAME、TYPE") },
                { "colors", StringArrayParameter("可选的颜色序列，每个类别依次使用；不传则自动生成") },
                { "outline_color", Parameter("string", "面描边色，十六进制，默认 #FFFFFF") },
                { "line_width", Parameter("number", "线宽或描边宽度，0.1-20，默认 0.5") },
                { "marker_size", Parameter("number", "点时点大小，2-50，默认 6") }
            }, new[] { "layer", "field" })));
            tools.Add(Tool("set_layer_labels", "开启或关闭矢量图层标注，可按字段设置标注颜色和字号；仅修改当前 MXD 显示。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "矢量图层名称或 path") },
                { "field", Parameter("string", "用于标注的字段名；关闭标注时可不传") },
                { "enabled", Parameter("boolean", "true 开启标注，false 关闭，默认 true") },
                { "font_size", Parameter("number", "标注字号，4-72，默认 10") },
                { "color", Parameter("string", "标注颜色，十六进制，默认 #333333") }
            }, new[] { "layer" })));
            tools.Add(Tool("compose_map_layout", "在当前 PageLayout 中添加标题、图例、比例尺、指北针和数据来源，并可切换到布局视图。要求布局中已有当前地图的数据框；重跑替换同名 ArcMapAI 元素，不改源数据。", ObjectSchema(new Dictionary<string, object>
            {
                { "title", Parameter("string", "地图标题；为空则不添加标题") },
                { "source", Parameter("string", "数据来源、坐标系、日期等版面说明；为空则不添加") },
                { "legend_title", Parameter("string", "图例标题，默认“图例”") },
                { "add_legend", Parameter("boolean", "是否添加图例，默认 true") },
                { "add_scale_bar", Parameter("boolean", "是否添加比例尺，默认 true") },
                { "add_north_arrow", Parameter("boolean", "是否添加指北针，默认 true") },
                { "switch_to_layout", Parameter("boolean", "是否切换到布局视图，默认 true") }
            }, new string[0])));
            tools.Add(Tool("select_features", "按 SQL where 子句选择矢量要素。空 where 表示选择全部。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "矢量图层名称或 path") }, { "where_clause", Parameter("string", "ArcObjects 查询条件，例如 POPULATION > 1000；可为空") }, { "selection_method", EnumParameter("选择方式", "new", "add", "subtract") } }, new[] { "layer" })));
            tools.Add(Tool("clear_selection", "清除指定图层或整个地图的选择集。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "可选；为空则清除所有图层选择") } }, new string[0])));
            tools.Add(Tool("select_by_location", "按空间关系用 selecting_layer 的要素几何选择 target_layer 要素；只读，不修改源数据。双方空间参考不一致时直接拒绝。selecting_layer 要素数超过 max_features 时截断并在结果中标记 truncated，不得视为完整空间选择。", ObjectSchema(new Dictionary<string, object>
            {
                { "target_layer", Parameter("string", "被选择的矢量图层名称或 path") },
                { "selecting_layer", Parameter("string", "提供几何的矢量图层名称或 path；不能与 target_layer 相同") },
                { "spatial_relation", EnumParameter("空间关系，默认 intersects", "intersects", "within", "contains", "touches") },
                { "selection_method", EnumParameter("选择方式，默认 new", "new", "add", "subtract") },
                { "max_features", Parameter("number", "扫描 selecting_layer 的要素上限，默认 100000，必须为正整数") }
            }, new[] { "target_layer", "selecting_layer" })));
            tools.Add(Tool("get_layer_statistics", "只读统计矢量图层数值字段：计数、空值数、最小、最大、总和、均值、标准差。可用 where_clause 过滤；扫描达到 max_features 时截断并在结果中标记 truncated，统计值不得视为全量。非数值字段或不存在字段直接报错。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "矢量图层名称或 path") },
                { "field", Parameter("string", "数值字段名；先用 get_layer_fields 核对") },
                { "where_clause", Parameter("string", "可选的 ArcObjects 查询条件；为空统计全部要素") },
                { "max_features", Parameter("number", "扫描要素上限，默认 100000，上限 5000000") }
            }, new[] { "layer", "field" })));
            tools.Add(Tool("set_definition_query", "设置或清除图层定义查询（显示过滤）。只改变图层显示状态，不修改源数据，不保存 MXD。写入前先校验 SQL，校验失败不改动图层；结果返回 previous_definition_query 可用于恢复原查询。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "矢量图层名称或 path") },
                { "mode", EnumParameter("set 写入查询，clear 清除查询", "set", "clear") },
                { "where_clause", Parameter("string", "mode=set 时的 ArcObjects 查询条件；mode=clear 时忽略") }
            }, new[] { "layer" })));
            tools.Add(Tool("get_layer_extent_features", "只读统计范围内要素数与密度：默认使用图层范围，也可显式传入 extent；可用 where_clause 过滤。返回范围、面积、面积单位与密度；地理坐标系下面积为平方度，密度仅可相对比较。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "矢量图层名称或 path") },
                { "extent", ObjectSchema(new Dictionary<string, object>
                    {
                        { "xmin", Parameter("number", "范围最小 X") },
                        { "ymin", Parameter("number", "范围最小 Y") },
                        { "xmax", Parameter("number", "范围最大 X") },
                        { "ymax", Parameter("number", "范围最大 Y") }
                    }, new[] { "xmin", "ymin", "xmax", "ymax" }) },
                { "where_clause", Parameter("string", "可选的 ArcObjects 查询条件") }
            }, new[] { "layer" })));
            tools.Add(Tool("buffer_features", "对完整底层矢量要素类执行固定 FULL/ROUND/NONE 缓冲区分析，不受当前选择集或定义查询影响。输出必须是不存在任何同名 sidecar 的绝对 .shp 路径，成功后独立回读并自动加载，不保存 MXD。map-units 使用 PLANAR；投影坐标系米制使用 PLANAR，地理坐标系米制使用 GEODESIC；未知坐标系拒绝米制。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "点、多点、线或面图层名称或 list_layers 返回的 path") },
                { "distance", Parameter("number", "有限正数缓冲距离") },
                { "unit", EnumParameter("距离单位，默认 map-units；未知坐标系时距离按数据坐标单位解释并返回警告", "map-units", "meters", "kilometers", "feet") },
                { "output_path", Parameter("string", "新 Shapefile 的绝对 .shp 路径；父目录必须存在，禁止覆盖任何同基础名 sidecar") },
                { "dry_run", Parameter("boolean", "为 true 时只返回执行前预检（输入、输出路径、坐标系、参数摘要），不执行 Geoprocessor、不创建任何文件") }
            }, new[] { "layer", "distance", "output_path" })));
            tools.Add(Tool("clip_features", "使用面裁剪图层对完整底层矢量要素类执行 Clip，不受当前选择集或定义查询影响。双方空间参考不一致时拒绝执行；均未知时警告后执行。输出可能合法地包含零要素。输出必须是不存在任何同名 sidecar 的绝对 .shp 路径，成功后独立回读并自动加载，不保存 MXD。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "待裁剪矢量图层名称或 path") },
                { "clip_layer", Parameter("string", "面裁剪图层名称或 path") },
                { "output_path", Parameter("string", "新 Shapefile 的绝对 .shp 路径；父目录必须存在，禁止覆盖") },
                { "dry_run", Parameter("boolean", "为 true 时只返回执行前预检，不执行 Geoprocessor、不创建任何文件") }
            }, new[] { "layer", "clip_layer", "output_path" })));
            tools.Add(Tool("spatial_join_features", "对完整底层矢量要素类执行固定 JOIN_ONE_TO_ONE/KEEP_ALL/INTERSECT 空间连接，不受选择集或定义查询影响；输出为每个目标要素生成 Join_Count 和 TARGET_FID。双方空间参考不一致时拒绝执行；输入已有 Join_Count/TARGET_FID 时拒绝。输出必须是不存在任何同名 sidecar 的绝对 .shp 路径，成功后独立回读并自动加载，不保存 MXD。", ObjectSchema(new Dictionary<string, object>
            {
                { "target_layer", Parameter("string", "目标矢量图层名称或 path；Join_Count 表示每个目标要素相交的连接要素数") },
                { "join_layer", Parameter("string", "连接矢量图层名称或 path") },
                { "output_path", Parameter("string", "新 Shapefile 的绝对 .shp 路径；父目录必须存在，禁止覆盖") },
                { "dry_run", Parameter("boolean", "为 true 时只返回执行前预检，不执行 Geoprocessor、不创建任何文件") }
            }, new[] { "target_layer", "join_layer", "output_path" })));
            tools.Add(Tool("intersect_layers", "对 2-8 个完整底层矢量要素类执行固定 Intersect（join_attributes 默认 ALL，output_type INPUT），不受选择集或定义查询影响。输入空间参考不一致时拒绝执行；均未知时警告后执行。输出可能合法地包含零要素（无重叠）。输出必须是不存在任何同名 sidecar 的绝对 .shp 路径，成功后独立回读并自动加载，不保存 MXD。失败时只清理本次产生的输出文件，绝不删除执行前已存在的文件。", ObjectSchema(new Dictionary<string, object>
            {
                { "input_layers", StringArrayParameter("2-8 个矢量图层名称或 path 的数组", 2, 8) },
                { "output_path", Parameter("string", "新 Shapefile 的绝对 .shp 路径；父目录必须存在，禁止覆盖") },
                { "join_attributes", EnumParameter("属性保留方式，默认 ALL", "ALL", "NO_FID", "ONLY_FID") },
                { "dry_run", Parameter("boolean", "为 true 时只返回执行前预检，不执行 Geoprocessor、不创建任何文件") }
            }, new[] { "input_layers", "output_path" })));
            tools.Add(Tool("add_feature_layer", "把本地 Shapefile、文件地理数据库要素类或常见栅格数据加入当前地图；不会移动或修改源数据。", ObjectSchema(new Dictionary<string, object> { { "data_path", Parameter("string", "完整路径，如 C:\\data\\road.shp 或 C:\\data\\city.gdb\\road") }, { "layer_name", Parameter("string", "可选的显示名称") } }, new[] { "data_path" })));
            tools.Add(Tool("add_raster_layer", "把栅格数据加入当前地图：支持 .tif/.tiff/.img 等栅格文件、包含 hdr.adf 的 ESRI Grid 目录，以及文件地理数据库中的栅格数据集；不会移动或修改源数据。", ObjectSchema(new Dictionary<string, object>
            {
                { "data_path", Parameter("string", "栅格数据完整路径，如 C:\\data\\dem（ESRI Grid 目录）、C:\\data\\dem.tif 或 C:\\data\\x.gdb\\dem") },
                { "layer_name", Parameter("string", "可选的显示名称") }
            }, new[] { "data_path" })));
            tools.Add(Tool("create_contours", "对栅格图层执行等高线生成（优先 Contour_sa，失败时回退 Contour_3d）：输出必须是不存在任何同名 sidecar 的绝对 .shp 路径，成功后独立回读并自动加载；不保存 MXD、不修改输入栅格。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "输入栅格图层名称或 path") },
                { "contour_interval", Parameter("number", "等高距，必须是有限正数") },
                { "base_contour", Parameter("number", "起始等高线值，默认 0") },
                { "z_factor", Parameter("number", "高程换算系数，默认 1") },
                { "output_path", Parameter("string", "新 Shapefile 的绝对 .shp 路径；父目录必须存在，禁止覆盖") }
            }, new[] { "layer", "contour_interval", "output_path" })));
            tools.Add(Tool("create_hillshade", "对栅格图层执行山体阴影（优先 HillShade_sa，失败时回退 HillShade_3d）：输出为 .tif/.tiff/.img 文件或无扩展名的 ESRI Grid 目录，目标必须不存在；成功后自动加载，不保存 MXD、不修改输入栅格。", ObjectSchema(new Dictionary<string, object>
            {
                { "layer", Parameter("string", "输入栅格图层名称或 path") },
                { "output_path", Parameter("string", "输出栅格绝对路径；父目录必须存在，禁止覆盖") },
                { "azimuth", Parameter("number", "光源方位角 0-360 度，默认 315") },
                { "altitude", Parameter("number", "光源高度角 0-90 度，默认 45") },
                { "model_shadows", EnumParameter("是否计算阴影，默认 no-shadows（ArcGIS 默认）", "no-shadows", "shadows") },
                { "z_factor", Parameter("number", "高程换算系数，默认 1") }
            }, new[] { "layer", "output_path" })));
            tools.Add(Tool("replicate_terrain", "在新目录内从 DEM 生成独立可编辑的地形 MXD、PNG、20 级配色、山体阴影和两组等高线。可读取匹配的 ArcMap 截图左侧 20 级色块。按截图复刻时默认标线编号，海拔图用 elevation。不会切换或保存当前文档。", ObjectSchema(new Dictionary<string, object>
            {
                { "source_path", Parameter("string", "DEM ZIP、GeoTIFF 或 ESRI Grid 的 hdr.adf 完整路径") },
                { "destination_directory", Parameter("string", "全新输出目录绝对路径，父目录需已存在") },
                { "profile", EnumParameter("auto 按示例 DEM 识别，valley 为紫绿山谷，province 为浅青省域", "auto", "valley", "province") },
                { "reference_path", Parameter("string", "可选，含完整匹配图例的 PNG/JPEG 截图文件") },
                { "label_mode", EnumParameter("id 为线编号，elevation 为高程，none 不标注", "id", "elevation", "none") }
            }, new[] { "source_path", "destination_directory" })));
            tools.Add(Tool("remove_layer", "从当前 MXD 移除图层，不删除磁盘数据。执行前应得到用户明确同意。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 path") } }, new[] { "layer" })));
            tools.Add(Tool("export_map", "将当前活动视图导出为 PNG、JPEG 或 PDF；按目标 DPI 计算真实像素尺寸，PNG/JPEG 会回读校验宽高。为避免覆盖，目标文件必须不存在。", ObjectSchema(new Dictionary<string, object> { { "output_path", Parameter("string", "不存在的目标文件完整路径") }, { "format", EnumParameter("导出格式", "png", "jpeg", "pdf") }, { "dpi", Parameter("integer", "输出分辨率，72-600，默认 300；像素尺寸按屏幕 96 DPI 缩放") } }, new[] { "output_path" })));
            return tools;
        }

        private static Dictionary<string, object> Tool(string name, string description, Dictionary<string, object> parameters)
        {
            return new Dictionary<string, object>
            {
                { "type", "function" },
                { "function", new Dictionary<string, object>
                    {
                        { "name", name },
                        { "description", description },
                        { "parameters", parameters }
                    }
                }
            };
        }

        private static Dictionary<string, object> ObjectSchema(Dictionary<string, object> properties, string[] required)
        {
            return new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", properties },
                { "required", required },
                { "additionalProperties", false }
            };
        }

        private static Dictionary<string, object> Parameter(string type, string description)
        {
            return new Dictionary<string, object> { { "type", type }, { "description", description } };
        }

        private static Dictionary<string, object> ObjectParameter(string description)
        {
            return new Dictionary<string, object>
            {
                { "type", "object" },
                { "description", description },
                { "additionalProperties", true }
            };
        }

        private static Dictionary<string, object> EnumParameter(string description, params string[] values)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description }, { "enum", values } };
        }

        private static Dictionary<string, object> StringArrayParameter(string description)
        {
            return new Dictionary<string, object>
            {
                { "type", "array" },
                { "description", description },
                { "items", new Dictionary<string, object> { { "type", "string" } } },
                { "minItems", 2 },
                { "maxItems", 8 }
            };
        }

        private static Dictionary<string, object> StringArrayParameter(string description, int minItems, int maxItems)
        {
            return new Dictionary<string, object>
            {
                { "type", "array" },
                { "description", description },
                { "items", new Dictionary<string, object> { { "type", "string" } } },
                { "minItems", minItems },
                { "maxItems", maxItems }
            };
        }

        private static Dictionary<string, object> NumberArrayParameter(string description, int minItems, int maxItems)
        {
            return new Dictionary<string, object>
            {
                { "type", "array" },
                { "description", description },
                { "items", new Dictionary<string, object> { { "type", "number" } } },
                { "minItems", minItems },
                { "maxItems", maxItems }
            };
        }
    }
}
