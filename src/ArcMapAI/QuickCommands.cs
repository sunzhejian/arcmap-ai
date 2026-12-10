using System;

namespace ArcMapAI
{
    internal sealed class QuickCommand
    {
        public string Id { get; private set; }
        public string SortInitial { get; private set; }
        public string Category { get; private set; }
        public string Title { get; private set; }
        public string Prompt { get; private set; }
        public string Keywords { get; private set; }

        public QuickCommand(string id, string sortInitial, string category, string title, string prompt, string keywords)
        {
            Id = id;
            SortInitial = sortInitial;
            Category = category;
            Title = title;
            Prompt = prompt;
            Keywords = keywords ?? "";
        }

        public bool Matches(string query)
        {
            if (String.IsNullOrWhiteSpace(query))
                return true;
            string value = query.Trim();
            return Title.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0
                || Category.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0
                || Keywords.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0
                || Prompt.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    internal sealed class CommandChoice
    {
        public QuickCommand Command { get; private set; }
        public int UseCount { get; private set; }

        public CommandChoice(QuickCommand command, int useCount)
        {
            Command = command;
            UseCount = useCount;
        }

        public override string ToString()
        {
            return UseCount > 0 ? Command.Title + "   (" + UseCount + " 次)" : Command.Title;
        }
    }

    internal static class QuickCommands
    {
        public static readonly QuickCommand[] All =
        {
            new QuickCommand("layer-list", "T", "地图", "图层清单",
                "列出当前地图的全部图层，包含图层类型、显隐状态和可用于定位的 path。",
                "全部 列表 图层 layers"),
            new QuickCommand("map-diagnostics", "D", "地图", "地图诊断",
                "读取当前地图文档、活动视图、坐标系、范围和图层数量，检查是否存在异常。",
                "状态 检查 坐标 mxd 诊断"),
            new QuickCommand("watershed-preflight", "L", "水利", "流域分析预检",
                "只读检查当前项目用于流域分析的 DEM、流域边界和河网。先 list_layers，目标不明确或同类候选不唯一时先确认；用 get_layer_spatial_info 按 path 核对各图层的源坐标系、水平单位和 DEM 像元大小，区分地图显示坐标系。角度像元不要换算成固定米值；高程单位不能从水平单位推断。最后列出已核实项、待核实项和建议，不自动修改或投影图层、不执行水文分析。",
                "流域 DEM 河网 投影 坐标系 像元 水文 水利 watershed"),
            new QuickCommand("full-extent", "Q", "地图", "全图范围",
                "缩放到当前地图全图范围。",
                "缩放 全图 extent"),
            new QuickCommand("layer-fields", "T", "地图", "图层字段",
                "读取当前活动图层或我指定图层的字段名、别名和类型；图层不明确时先向我确认。",
                "字段 field 属性 表结构"),
            new QuickCommand("view-selection", "C", "选择", "查看选择集",
                "查看当前选择集并缩放到选中要素；没有选中要素时如实提示。",
                "选中 selected 要素 数量"),
            new QuickCommand("clear-selection", "Q", "选择", "清除选择",
                "清除当前地图所有图层的要素选择集。",
                "取消 选择 清除 selection"),
            new QuickCommand("select-by-attribute", "A", "选择", "按属性选择",
                "按属性条件选择当前地图中的要素。先列出图层和字段，向我确认图层、字段和条件后再执行；不要猜测字段名。",
                "查询 where sql 筛选 属性"),
            new QuickCommand("add-data", "T", "数据", "添加数据",
                "把本地 Shapefile、文件地理数据库要素类或栅格添加到当前地图。先询问数据路径，路径含空格时原样使用；不要修改源数据。",
                "加载 shp gdb tif 栅格 layer"),
            new QuickCommand("toggle-layer", "T", "数据", "图层显隐",
                "显示或隐藏我指定的图层，不删除图层和数据；图层不明确时先列出图层让我选择。",
                "隐藏 显示 可见 visibility"),
            new QuickCommand("raster-symbology", "Z", "制图", "栅格配色",
                "把当前显示的黑白栅格改成彩色。先列出图层确认目标栅格；如果只有一个可见栅格就直接处理，否则先问我。调用 set_raster_symbology，并按内置制图准则选色带：未知连续数据默认 viridis，有明确中点的数据用 blue-red，高程用 terrain，不要默认 spectral；不修改源数据。",
                "黑白 彩色 色带 渲染 raster 配色 拉伸"),
            new QuickCommand("vector-symbology", "S", "制图", "矢量配色",
                "修改指定矢量图层的显示符号。先读取几何类型和现有图层，向我确认颜色或使用清晰的默认配色，再调用 set_vector_symbology；不修改源数据。",
                "矢量 填充 描边 颜色 符号 渲染"),
            new QuickCommand("thematic-colors", "Z", "制图", "专题配色",
                "为指定矢量图层制作专题配色。先读取字段：数值字段优先用 set_graduated_colors 做分位数分级配色，分类字段用 set_unique_value_colors 做唯一值配色。字段或方法不明确时先问我，不修改源数据。",
                "专题图 分级 唯一值 分类 色带 choropleth"),
            new QuickCommand("layer-labels", "T", "制图", "图层标注",
                "给指定矢量图层添加标注。先读取字段，向我确认用哪个字段，再调用 set_layer_labels 设置字号和颜色；不修改源数据。",
                "标注 标签 label 字段 注记"),
            new QuickCommand("compose-layout", "D", "制图", "地图整饰",
                "为当前地图添加版面要素。先确认标题、数据来源和现有布局；标题或来源不明确时先问我，再调用 compose_map_layout 添加标题、图例、比例尺、指北针并切换到布局视图。不修改源数据。",
                "整饰 布局 图例 比例尺 指北针 标题 出图 layout"),
            new QuickCommand(ReplicationWorkflow.CommandId, "F", "复刻", "全方位复刻",
                ReplicationWorkflow.CommandPrompt + " 请先附加参考截图或文件；图片可用视觉识别，MXD 用 inspect_mxd 只读检查，文本/表格用 read_text_file，空间数据在核对路径后用 add_feature_layer。按参考—基准—清单—执行—核验—汇报的顺序连续调用工具，不臆测看不清的细节，不自动切换文档或删除文件。",
                "复刻 还原 仿制 照着做 参考图 上传 截图 文件 一键 mxd image"),
            new QuickCommand("export-png", "D", "导出", "导出 PNG",
                "将当前活动视图以 300 DPI 导出为 PNG；先告诉我目标路径，禁止覆盖已有文件。",
                "出图 图片 地图 png export"),
            new QuickCommand("export-pdf", "D", "导出", "导出 PDF",
                "将当前活动视图以 300 DPI 导出为 PDF；先告诉我目标路径，禁止覆盖已有文件。",
                "出图 pdf 打印 export"),
            new QuickCommand("capability-help", "A", "诊断", "AI 能做什么",
                "介绍你在当前 ArcMap 中能够执行的真实 GIS 操作、限制，以及使用时需要注意的事项。",
                "帮助 功能 能力 help")
        };
    }
}
