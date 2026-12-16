using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ArcMapAI
{
    internal sealed class ManualOperation
    {
        internal string Tool;
        internal string ArgumentsJson;
        internal bool Ok;

        internal static ManualOperation Create(string tool, string argumentsJson, Dictionary<string, object> payload)
        {
            bool ok = false;
            if (payload != null && payload.ContainsKey("ok"))
            {
                try { ok = Convert.ToBoolean(payload["ok"], CultureInfo.InvariantCulture); }
                catch { ok = false; }
            }
            return new ManualOperation
            {
                Tool = tool ?? "",
                ArgumentsJson = String.IsNullOrEmpty(argumentsJson) ? "{}" : argumentsJson,
                Ok = ok
            };
        }
    }

    // 复刻完成后给用户的“手动复现说明”：按本次真实执行过的写操作生成 ArcMap 英文
    // 界面步骤，并在括号里给中文对照。只读读取与核验调用不对应界面操作，不列入。
    internal static class ReplicationManual
    {
        internal const int MaximumSteps = 60;

        private static readonly HashSet<string> ReadOnlyTools = new HashSet<string>(StringComparer.Ordinal)
        {
            "get_cartography_guidelines", "list_directory", "read_text_file", "inspect_mxd",
            "inspect_mxd_style", "inspect_map_image", "compare_map_images", "compare_mxd_style",
            "get_layer_style", "get_layout_style", "get_map_info", "list_layers", "get_layer_fields",
            "get_raster_info"
        };

        public static bool IsActionable(string tool)
        {
            return !String.IsNullOrEmpty(tool) && !ReadOnlyTools.Contains(tool);
        }

        public static string Build(IEnumerable<ManualOperation> operations)
        {
            List<string> titles = new List<string>();
            List<List<string>> bodies = new List<List<string>>();
            int readOnly = 0;
            int failed = 0;
            int omitted = 0;
            if (operations != null)
            {
                foreach (ManualOperation operation in operations)
                {
                    if (operation == null)
                        continue;
                    if (!IsActionable(operation.Tool))
                    {
                        readOnly++;
                        continue;
                    }
                    if (!operation.Ok)
                    {
                        failed++;
                        continue;
                    }
                    if (bodies.Count >= MaximumSteps)
                    {
                        omitted++;
                        continue;
                    }
                    Dictionary<string, object> args = Parse(operation.ArgumentsJson);
                    titles.Add(Title(operation.Tool));
                    bodies.Add(Describe(operation.Tool, args));
                }
            }
            if (bodies.Count == 0)
                return "";

            StringBuilder builder = new StringBuilder();
            builder.AppendLine("【复刻操作说明 · ArcMap 手动复现步骤】");
            builder.AppendLine("Manual steps to reproduce this replication in ArcMap（英文为 ArcMap 界面命令，括号内为中文对照）");
            builder.AppendLine("以下步骤按本次实际执行顺序生成，只包含成功执行的操作。");
            builder.AppendLine();
            for (int index = 0; index < bodies.Count; index++)
            {
                builder.AppendLine((index + 1).ToString(CultureInfo.InvariantCulture) + ". " + titles[index]);
                foreach (string line in bodies[index])
                    builder.AppendLine("   " + line);
            }
            builder.AppendLine();
            StringBuilder footer = new StringBuilder();
            footer.Append("只读读取与核验调用 ").Append(readOnly.ToString(CultureInfo.InvariantCulture))
                .Append(" 次未列入（它们不对应界面操作）");
            if (failed > 0)
                footer.Append("；未成功的调用 ").Append(failed.ToString(CultureInfo.InvariantCulture)).Append(" 次未列入，请以复刻汇报为准");
            if (omitted > 0)
                footer.Append("；步骤超过 ").Append(MaximumSteps.ToString(CultureInfo.InvariantCulture))
                    .Append(" 条，其余 ").Append(omitted.ToString(CultureInfo.InvariantCulture)).Append(" 条已省略");
            footer.Append("。");
            builder.AppendLine(footer.ToString());
            return builder.ToString().TrimEnd();
        }

        private static Dictionary<string, object> Parse(string json)
        {
            try { return JsonUtil.Object(json ?? "{}") ?? new Dictionary<string, object>(); }
            catch { return new Dictionary<string, object>(); }
        }

        private static string Title(string tool)
        {
            switch (tool)
            {
                case "add_feature_layer": return "Add Data — vector or raster file（添加数据：矢量或栅格文件）";
                case "add_raster_layer": return "Add Data — raster dataset（添加数据：栅格数据集）";
                case "create_contours": return "Contour（等高线）";
                case "replicate_terrain": return "Terrain replication（地形复刻）";
                case "create_hillshade": return "Hillshade（山体阴影）";
                case "set_raster_classified_colors": return "Classified raster symbology（栅格分级色带）";
                case "set_raster_symbology": return "Stretched raster symbology（栅格拉伸色带）";
                case "set_vector_symbology": return "Single symbol（单一符号）";
                case "set_graduated_colors": return "Graduated colors（分级色彩）";
                case "set_unique_value_colors": return "Unique values（唯一值）";
                case "set_layer_labels": return "Labels（标注）";
                case "set_layer_transparency": return "Layer transparency（图层透明度）";
                case "set_layer_visibility": return "Layer visibility（图层显隐）";
                case "move_layer": return "Layer order（图层顺序）";
                case "remove_layer": return "Remove layer（移除图层）";
                case "apply_reference_layer_style": return "Apply reference layer style（按参考样式设置图层）";
                case "apply_reference_layout": return "Apply reference layout（按参考恢复版面）";
                case "compose_map_layout": return "Layout elements（版面要素）";
                case "export_map": return "Export Map（导出地图）";
                case "zoom_to_layer": return "Zoom To Layer（缩放到图层）";
                case "zoom_to_full_extent": return "Full Extent（全图范围）";
                case "zoom_to_selection": return "Zoom To Selected Features（缩放到选中要素）";
                case "select_features": return "Select By Attributes（按属性选择）";
                case "clear_selection": return "Clear Selected Features（清除选中要素）";
                case "buffer_features": return "Buffer（缓冲）";
                case "clip_features": return "Clip（裁剪）";
                case "spatial_join_features": return "Spatial Join（空间连接）";
                case "extract_zip": return "Extract the archive（解压压缩包）";
                case "copy_file": return "Copy the file（复制文件）";
                case "delete_file": return "Delete the file（删除文件到回收站）";
                case "open_mxd": return "Open the map document（打开地图文档）";
                default: return tool;
            }
        }

        private static List<string> Describe(string tool, Dictionary<string, object> args)
        {
            List<string> lines = new List<string>();
            switch (tool)
            {
                case "add_feature_layer":
                case "add_raster_layer":
                    Menu(lines, "File → Add Data → Add Data...", "文件 → 添加数据 → 添加数据");
                    Line(lines, "Browse to and select（浏览并选中）", Value(args, "data_path"));
                    Line(lines, "Rename the layer to（把图层重命名为）", Value(args, "layer_name"));
                    break;

                case "replicate_terrain":
                    Menu(lines, "ArcMap AI → Terrain", "ArcMap AI → 地形");
                    Line(lines, "DEM", Value(args, "source_path"));
                    Line(lines, "Reference image（图例截图）", Value(args, "reference_path"));
                    Line(lines, "Profile（地形样式）", Value(args, "profile"));
                    Line(lines, "Labels（id 为线编号，elevation 为真实高程）", Value(args, "label_mode"));
                    Line(lines, "New folder（新目录）", Value(args, "destination_directory"));
                    break;
                case "create_contours":
                    Menu(lines, "ArcToolbox → Spatial Analyst Tools → Surface → Contour",
                        "ArcToolbox → Spatial Analyst 工具 → 表面 → 等高线");
                    Line(lines, "Input raster（输入栅格）", Value(args, "layer"));
                    Line(lines, "Output polyline features（输出折线要素）", Value(args, "output_path"));
                    Line(lines, "Contour interval（等高距）", Value(args, "contour_interval"));
                    Line(lines, "Base contour（起始等高线）", Value(args, "base_contour"));
                    Line(lines, "Z factor（高程换算系数）", Value(args, "z_factor"));
                    break;

                case "create_hillshade":
                    Menu(lines, "ArcToolbox → Spatial Analyst Tools → Surface → Hillshade",
                        "ArcToolbox → Spatial Analyst 工具 → 表面 → 山体阴影");
                    Line(lines, "Input raster（输入栅格）", Value(args, "layer"));
                    Line(lines, "Output raster（输出栅格）", Value(args, "output_path"));
                    Line(lines, "Azimuth（光源方位角）", Value(args, "azimuth"));
                    Line(lines, "Altitude（光源高度角）", Value(args, "altitude"));
                    Line(lines, "Model shadows（模型阴影）", Shadows(Value(args, "model_shadows")));
                    Line(lines, "Z factor（高程换算系数）", Value(args, "z_factor"));
                    break;

                case "set_raster_classified_colors":
                    Menu(lines, "Right-click the layer → Properties → Symbology → Classified",
                        "右键图层 → 属性 → 符号系统 → 分级");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    Line(lines, "Classes（分级数）", ClassCount(args));
                    Line(lines, "Method（分级方法）", ClassifyMethod(Value(args, "method")));
                    Line(lines, "Break Values, lower bound of each class（断点值，每级下界）", Join(Values(args, "breaks")));
                    Line(lines, "Colours, one per class（每级颜色）", Join(Values(args, "colors")));
                    Line(lines, "Label column（图例文字，表格 Label 列）", Join(Values(args, "labels")));
                    lines.Add("Double-click each symbol in the table to set its colour（双击表格中的符号逐级改色）");
                    lines.Add("Click OK（点击确定）");
                    break;

                case "set_raster_symbology":
                    Menu(lines, "Right-click the layer → Properties → Symbology → Stretched",
                        "右键图层 → 属性 → 符号系统 → 拉伸");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    Line(lines, "Band（波段）", BandText(args));
                    Line(lines, "Stretch type（拉伸类型）", StretchType(Value(args, "stretch_type")));
                    Line(lines, "Colour ramp（色带）", RampText(args));
                    Line(lines, "Invert（反转色带）", YesNo(Value(args, "invert")));
                    lines.Add("Click OK（点击确定）");
                    break;

                case "set_vector_symbology":
                    Menu(lines, "Right-click the layer → Properties → Symbology → Features → Single symbol → Symbol...",
                        "右键图层 → 属性 → 符号系统 → 要素 → 单一符号 → 符号…");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    Line(lines, "Fill colour（填充色）", Value(args, "fill_color"));
                    Line(lines, "Outline colour（描边色）", Value(args, "outline_color"));
                    Line(lines, "Line colour（线颜色）", Value(args, "line_color"));
                    Line(lines, "Line width（线宽）", Value(args, "line_width"));
                    Line(lines, "Marker size（点符号大小）", Value(args, "marker_size"));
                    Line(lines, "Transparency（透明度）", Percent(Value(args, "transparency")));
                    lines.Add("Click OK（点击确定）");
                    break;

                case "set_graduated_colors":
                    Menu(lines, "Right-click the layer → Properties → Symbology → Graduated colors",
                        "右键图层 → 属性 → 符号系统 → 分级色彩");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    Line(lines, "Value field（值字段）", Value(args, "field"));
                    Line(lines, "Classes（分级数）", Value(args, "class_count"));
                    Line(lines, "Method（分级方法）", GraduatedMethod(Value(args, "method")));
                    Line(lines, "Colour ramp（色带）", RampText(args));
                    Line(lines, "Outline colour（描边色）", Value(args, "outline_color"));
                    Line(lines, "Outline width（描边宽度）", Value(args, "line_width"));
                    Line(lines, "Marker size（点符号大小）", Value(args, "marker_size"));
                    lines.Add("Click OK（点击确定）");
                    break;

                case "set_unique_value_colors":
                    Menu(lines, "Right-click the layer → Properties → Symbology → Categories → Unique values",
                        "右键图层 → 属性 → 符号系统 → 类别 → 唯一值");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    Line(lines, "Value field（值字段）", Value(args, "field"));
                    Line(lines, "Colours in order（各类颜色，按顺序）", Join(Values(args, "colors")));
                    Line(lines, "Outline colour（描边色）", Value(args, "outline_color"));
                    Line(lines, "Outline width（描边宽度）", Value(args, "line_width"));
                    Line(lines, "Marker size（点符号大小）", Value(args, "marker_size"));
                    lines.Add("Click OK（点击确定）");
                    break;

                case "set_layer_labels":
                    Menu(lines, "Right-click the layer → Properties → Labels",
                        "右键图层 → 属性 → 标注");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    if (JsonUtil.Bool(args, "enabled", true))
                        lines.Add("Tick 'Label features in this layer'（勾选“标注此图层中的要素”）");
                    else
                        lines.Add("Untick 'Label features in this layer'（取消勾选“标注此图层中的要素”）");
                    Line(lines, "Label field（标注字段）", Value(args, "field"));
                    Line(lines, "Font size（字号）", Value(args, "font_size"));
                    Line(lines, "Colour（颜色）", Value(args, "color"));
                    lines.Add("Click OK（点击确定）");
                    break;

                case "set_layer_transparency":
                    Menu(lines, "Right-click the layer → Properties → Display → Transparency",
                        "右键图层 → 属性 → 显示 → 透明度");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    Line(lines, "Transparency（透明度）", Percent(Value(args, "transparency")));
                    lines.Add("Click OK（点击确定）");
                    break;

                case "set_layer_visibility":
                    lines.Add("Table of Contents（目录）: tick or untick the box next to the layer（勾选或取消勾选图层前的复选框）");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    lines.Add(JsonUtil.Bool(args, "visible", true)
                        ? "Tick the box next to the layer（勾选图层前的复选框）"
                        : "Untick the box next to the layer（取消勾选图层前的复选框）");
                    break;

                case "move_layer":
                    lines.Add("Table of Contents（目录）: drag the layer to change its order（拖动图层调整顺序）");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    lines.Add(MoveText(Value(args, "position")));
                    break;

                case "remove_layer":
                    Menu(lines, "Right-click the layer → Remove", "右键图层 → 移除");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    lines.Add("The data file on disk is kept（磁盘上的数据文件不会被删除）");
                    break;

                case "apply_reference_layer_style":
                    Menu(lines, "Right-click the layer → Properties → Symbology / Labels / Display",
                        "右键图层 → 属性 → 符号系统 / 标注 / 显示");
                    Line(lines, "Layer（图层）", ReferenceLayerName(args));
                    Line(lines, "Renderer in the reference（参考样式里的 renderer）", ReferenceRenderer(args));
                    lines.Add("Set renderer, per-class colours, labels and transparency one by one from the reference layer"
                        + "（按参考图层逐项设置 renderer、逐类颜色、标注与透明度）");
                    lines.Add("Click OK（点击确定）");
                    break;

                case "apply_reference_layout":
                    Menu(lines, "View → Layout View", "视图 → 布局视图");
                    Menu(lines, "Insert → Title / Legend / North Arrow / Scale Bar / Text",
                        "插入 → 标题 / 图例 / 指北针 / 比例尺 / 文本");
                    Line(lines, "Reference MXD（参考 MXD）", Value(args, "reference_path"));
                    lines.Add("Restore each element's position and size from the reference"
                        + "（按参考逐元素恢复位置与大小：Element Properties → Position and Size（元素属性 → 位置和大小））");
                    break;

                case "compose_map_layout":
                    Menu(lines, "View → Layout View", "视图 → 布局视图");
                    if (JsonUtil.Bool(args, "add_legend", true))
                        Menu(lines, "Insert → Legend", "插入 → 图例");
                    if (JsonUtil.Bool(args, "add_scale_bar", true))
                        Menu(lines, "Insert → Scale Bar", "插入 → 比例尺");
                    if (JsonUtil.Bool(args, "add_north_arrow", true))
                        Menu(lines, "Insert → North Arrow", "插入 → 指北针");
                    if (Value(args, "title").Length > 0)
                    {
                        Menu(lines, "Insert → Title", "插入 → 标题");
                        Line(lines, "Title text（标题文字）", Value(args, "title"));
                    }
                    if (Value(args, "source").Length > 0)
                    {
                        Menu(lines, "Insert → Text", "插入 → 文本");
                        Line(lines, "Text（文字内容）", Value(args, "source"));
                    }
                    Line(lines, "Legend title（图例标题）", Value(args, "legend_title"));
                    break;

                case "export_map":
                    Menu(lines, "File → Export Map...", "文件 → 导出地图");
                    Line(lines, "Save as type（保存类型）", ExportFormat(Value(args, "format")));
                    Line(lines, "Resolution（分辨率）", Value(args, "dpi").Length == 0 ? "" : Value(args, "dpi") + " DPI");
                    Line(lines, "Output file（输出文件）", Value(args, "output_path"));
                    break;

                case "zoom_to_layer":
                    Menu(lines, "Right-click the layer → Zoom To Layer", "右键图层 → 缩放到图层");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    break;

                case "zoom_to_full_extent":
                    Menu(lines, "Tools toolbar → Full Extent button", "工具栏 → 全图按钮");
                    break;

                case "zoom_to_selection":
                    Menu(lines, "Selection → Zoom To Selected Features", "选择 → 缩放到选中要素");
                    break;

                case "select_features":
                    Menu(lines, "Selection → Select By Attributes...", "选择 → 按属性选择");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    Line(lines, "WHERE clause（条件表达式）", Value(args, "where_clause"));
                    Line(lines, "Method（选择方式）", Value(args, "selection_method"));
                    break;

                case "clear_selection":
                    Menu(lines, "Selection → Clear Selected Features", "选择 → 清除选中要素");
                    Line(lines, "Layer（图层）", Value(args, "layer"));
                    break;

                case "buffer_features":
                    Menu(lines, "ArcToolbox → Analysis Tools → Proximity → Buffer",
                        "ArcToolbox → 分析工具 → 邻近 → 缓冲");
                    Line(lines, "Input features（输入要素）", Value(args, "layer"));
                    Line(lines, "Distance（距离）", Value(args, "distance"));
                    Line(lines, "Distance unit（距离单位）", Value(args, "unit"));
                    Line(lines, "Output feature class（输出要素类）", Value(args, "output_path"));
                    break;

                case "clip_features":
                    Menu(lines, "ArcToolbox → Analysis Tools → Extract → Clip",
                        "ArcToolbox → 分析工具 → 提取 → 裁剪");
                    Line(lines, "Input features（输入要素）", Value(args, "layer"));
                    Line(lines, "Clip features（裁剪要素）", Value(args, "clip_layer"));
                    Line(lines, "Output feature class（输出要素类）", Value(args, "output_path"));
                    break;

                case "spatial_join_features":
                    Menu(lines, "ArcToolbox → Analysis Tools → Overlay → Spatial Join",
                        "ArcToolbox → 分析工具 → 叠加 → 空间连接");
                    Line(lines, "Target features（目标要素）", Value(args, "target_layer"));
                    Line(lines, "Join features（连接要素）", Value(args, "join_layer"));
                    Line(lines, "Output feature class（输出要素类）", Value(args, "output_path"));
                    break;

                case "extract_zip":
                    Menu(lines, "Windows Explorer → right-click the archive → Extract All...",
                        "资源管理器 → 右键压缩包 → 全部解压缩");
                    Line(lines, "Archive（压缩包）", Value(args, "archive_path"));
                    Line(lines, "Destination（解压到）", Value(args, "destination_directory"));
                    break;

                case "copy_file":
                    Menu(lines, "Windows Explorer → copy and paste as a new file",
                        "资源管理器 → 复制并粘贴为新文件");
                    Line(lines, "Source（源文件）", Value(args, "source_path"));
                    Line(lines, "Destination（目标文件）", Value(args, "destination_path"));
                    break;

                case "delete_file":
                    Menu(lines, "Windows Explorer → delete the file (Recycle Bin)",
                        "资源管理器 → 删除文件（进入回收站）");
                    Line(lines, "File（文件）", Value(args, "path"));
                    break;

                case "open_mxd":
                    Menu(lines, "File → Open...", "文件 → 打开");
                    Line(lines, "Map document（地图文档）", Value(args, "path"));
                    break;

                default:
                    lines.Add("Plugin tool " + tool + " has no single matching menu command; reproduce it from the parameters below"
                        + "（该插件工具没有完全对应的菜单项，请按下列参数手动完成）");
                    foreach (KeyValuePair<string, object> pair in args)
                        Line(lines, pair.Key, Format(pair.Value));
                    break;
            }
            return lines;
        }

        private static void Menu(List<string> lines, string english, string chinese)
        {
            lines.Add(english + "（" + chinese + "）");
        }

        private static void Line(List<string> lines, string label, string value)
        {
            if (String.IsNullOrEmpty(value))
                return;
            lines.Add(label + ": " + value);
        }

        private static string Value(Dictionary<string, object> args, string key)
        {
            object value;
            if (args == null || !args.TryGetValue(key, out value) || value == null)
                return "";
            return Format(value);
        }

        private static string Format(object value)
        {
            if (value == null)
                return "";
            if (value is bool)
                return (bool)value ? "true" : "false";
            if (value is string)
                return (string)value;
            if (value is double || value is float || value is decimal || value is int || value is long ||
                value is short || value is uint || value is ulong)
            {
                return FormatNumber(Convert.ToDouble(value, CultureInfo.InvariantCulture));
            }
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }

        private static string FormatNumber(double value)
        {
            if (value == Math.Floor(value) && Math.Abs(value) < 1e15)
                return value.ToString("0", CultureInfo.InvariantCulture);
            return value.ToString("0.#######", CultureInfo.InvariantCulture);
        }

        private static List<string> Values(Dictionary<string, object> args, string key)
        {
            List<string> result = new List<string>();
            object value;
            if (args == null || !args.TryGetValue(key, out value) || value == null)
                return result;
            if (value is string)
            {
                result.Add((string)value);
                return result;
            }
            foreach (object item in JsonUtil.AsList(value))
            {
                string text = Format(item);
                if (text.Length > 0)
                    result.Add(text);
            }
            return result;
        }

        private static string Join(List<string> values)
        {
            return values.Count == 0 ? "" : String.Join(", ", values.ToArray());
        }

        private static string Percent(string value)
        {
            return value.Length == 0 ? "" : value + "%";
        }

        private static string YesNo(string value)
        {
            if (value.Length == 0)
                return "";
            return String.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? "Yes（是）" : "No（否）";
        }

        private static string ClassCount(Dictionary<string, object> args)
        {
            List<string> breaks = Values(args, "breaks");
            if (breaks.Count > 0)
                return breaks.Count.ToString(CultureInfo.InvariantCulture);
            return Value(args, "class_count");
        }

        private static string BandText(Dictionary<string, object> args)
        {
            string value = Value(args, "band_index");
            if (value.Length == 0)
                return "";
            int index;
            return Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out index)
                ? (index + 1).ToString(CultureInfo.InvariantCulture) + "（波段序号从 1 开始）"
                : value;
        }

        private static string RampText(Dictionary<string, object> args)
        {
            List<string> colors = Values(args, "colors");
            string ramp = Value(args, "color_ramp");
            if (colors.Count > 0)
                return "Custom colours（自定义颜色）: " + Join(colors);
            if (ramp.Length == 0)
                return "";
            return ramp + "（ArcMap 10.8 默认色带库可能没有同名色带，请在色带下拉里选最接近的，或选 Colors → Custom（自定义）逐级填色）";
        }

        private static string ClassifyMethod(string value)
        {
            switch (value)
            {
                case "manual": return "Manual（手动）";
                case "equal-interval": return "Equal Interval（等间距）";
                case "quantile": return "Quantile（分位数）";
                case "natural-breaks": return "Natural Breaks（自然间断点）";
                default: return value;
            }
        }

        private static string GraduatedMethod(string value)
        {
            switch (value)
            {
                case "quantile": return "Quantile（分位数）";
                case "equal-interval": return "Equal Interval（等间距）";
                default: return value;
            }
        }

        private static string StretchType(string value)
        {
            switch (value)
            {
                case "min-max": return "Minimum-Maximum（最小值-最大值）";
                case "std-dev": return "Standard Deviation（标准差）";
                case "histogram": return "Histogram Equalize（直方图均衡化）";
                case "none": return "None（无）";
                default: return value;
            }
        }

        private static string Shadows(string value)
        {
            switch (value)
            {
                case "no-shadows": return "No shadows（不计算阴影）";
                case "shadows": return "Shadows（计算阴影）";
                default: return value;
            }
        }

        private static string ExportFormat(string value)
        {
            switch (value.ToLowerInvariant())
            {
                case "png": return "PNG";
                case "jpeg": return "JPEG";
                case "pdf": return "PDF";
                default: return value;
            }
        }

        private static string MoveText(string value)
        {
            switch (value)
            {
                case "top": return "Drag the layer to the top of the list（把图层拖到最上层）";
                case "bottom": return "Drag the layer to the bottom of the list（把图层拖到最下层）";
                case "up": return "Drag the layer one step up（把图层上移一位）";
                case "down": return "Drag the layer one step down（把图层下移一位）";
                default: return value;
            }
        }

        private static string ReferenceLayerName(Dictionary<string, object> args)
        {
            string name = Value(args, "layer");
            if (name.Length > 0)
                return name;
            Dictionary<string, object> style = JsonUtil.Child(args, "layer_style");
            return style == null ? "" : JsonUtil.String(style, "name", "");
        }

        private static string ReferenceRenderer(Dictionary<string, object> args)
        {
            Dictionary<string, object> style = JsonUtil.Child(args, "layer_style");
            if (style == null)
                return "";
            Dictionary<string, object> renderer = JsonUtil.Child(style, "renderer");
            if (renderer != null)
                return JsonUtil.String(renderer, "renderer_type", "");
            return JsonUtil.String(style, "renderer_type", "");
        }
    }
}
