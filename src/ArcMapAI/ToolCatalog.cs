using System.Collections.Generic;

namespace ArcMapAI
{
    internal static class ToolCatalog
    {
        public static List<Dictionary<string, object>> CreateOpenAiTools()
        {
            List<Dictionary<string, object>> tools = new List<Dictionary<string, object>>();
            tools.Add(Tool("get_map_info", "读取当前 MXD、活动视图、坐标系、范围和图层数量。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("list_layers", "列出当前地图全部图层（含图层组），返回可用于后续工具的 path、名称、类型和可见性。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("get_layer_fields", "读取矢量图层字段名、别名和类型。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 list_layers 返回的 path") } }, new[] { "layer" })));
            tools.Add(Tool("zoom_to_layer", "缩放当前视图到指定图层完整范围。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 path") } }, new[] { "layer" })));
            tools.Add(Tool("zoom_to_full_extent", "缩放到当前地图全图范围。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("zoom_to_selection", "缩放到当前选中要素；若没有选中要素会返回错误。", ObjectSchema(new Dictionary<string, object>(), new string[0])));
            tools.Add(Tool("set_layer_visibility", "设置图层显示或隐藏，不删除数据。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 path") }, { "visible", Parameter("boolean", "true 显示，false 隐藏") } }, new[] { "layer", "visible" })));
            tools.Add(Tool("select_features", "按 SQL where 子句选择矢量要素。空 where 表示选择全部。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "矢量图层名称或 path") }, { "where_clause", Parameter("string", "ArcObjects 查询条件，例如 POPULATION > 1000；可为空") }, { "selection_method", EnumParameter("选择方式", "new", "add", "subtract") } }, new[] { "layer" })));
            tools.Add(Tool("clear_selection", "清除指定图层或整个地图的选择集。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "可选；为空则清除所有图层选择") } }, new string[0])));
            tools.Add(Tool("add_feature_layer", "把本地 Shapefile、文件地理数据库要素类或常见栅格数据加入当前地图；不会移动或修改源数据。", ObjectSchema(new Dictionary<string, object> { { "data_path", Parameter("string", "完整路径，如 C:\\data\\road.shp 或 C:\\data\\city.gdb\\road") }, { "layer_name", Parameter("string", "可选的显示名称") } }, new[] { "data_path" })));
            tools.Add(Tool("remove_layer", "从当前 MXD 移除图层，不删除磁盘数据。执行前应得到用户明确同意。", ObjectSchema(new Dictionary<string, object> { { "layer", Parameter("string", "图层名称或 path") } }, new[] { "layer" })));
            tools.Add(Tool("export_map", "将当前活动视图导出为 PNG、JPEG 或 PDF；为避免覆盖，目标文件必须不存在。", ObjectSchema(new Dictionary<string, object> { { "output_path", Parameter("string", "不存在的目标文件完整路径") }, { "format", EnumParameter("导出格式", "png", "jpeg", "pdf") }, { "dpi", Parameter("integer", "分辨率，72-600，默认 300") } }, new[] { "output_path" })));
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

        private static Dictionary<string, object> EnumParameter(string description, params string[] values)
        {
            return new Dictionary<string, object> { { "type", "string" }, { "description", description }, { "enum", values } };
        }
    }
}
