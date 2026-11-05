using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcMapAI
{
    internal sealed class ReplicationChecklistItem
    {
        public string Category { get; set; }
        public string Target { get; set; }
        public string Status { get; set; }
        public string ReferenceValue { get; set; }
        public string Reason { get; set; }

        public ReplicationChecklistItem()
        {
            Category = "";
            Target = "";
            Status = "pending";
            ReferenceValue = "";
            Reason = "";
        }

        public Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                { "category", Category ?? "" },
                { "target", Target ?? "" },
                { "status", Status ?? "pending" },
                { "reference_value", ReferenceValue ?? "" },
                { "reason", Reason ?? "" }
            };
        }
    }

    internal static class ReferenceStyleChecklist
    {
        public static List<ReplicationChecklistItem> Build(ReferenceStyleSnapshot snapshot)
        {
            List<ReplicationChecklistItem> items = new List<ReplicationChecklistItem>();
            if (snapshot == null)
            {
                items.Add(new ReplicationChecklistItem
                {
                    Category = "reference",
                    Target = "参考 MXD",
                    Status = "failed",
                    Reason = "没有可读取的参考样式。"
                });
                return items;
            }

            Add(items, "layout", "页面尺寸", "pending",
                snapshot.PageWidth + " × " + snapshot.PageHeight + " " + snapshot.PageUnits,
                "先核对当前页面尺寸；单位不一致时必须换算。");

            foreach (ReferenceDataFrameStyle frame in snapshot.DataFrames)
            {
                Add(items, "data-frame", frame.Name, "pending",
                    "图层 " + frame.LayerCount + " 个；坐标系 " + frame.SpatialReference,
                    "核对当前数据框、图层顺序和坐标系。");
                foreach (ReferenceLayerStyle layer in frame.Layers)
                {
                    AddLayerItem(items, layer);
                }
            }

            AddLayoutItems(items, snapshot);
            Add(items, "verification", "导出与核验", "pending",
                "参考文件只读，最终需导出并对比属性与视觉差异", "完成后不得只报告“复刻完成”。");
            if (snapshot.UnsupportedRendererCount > 0)
            {
                Add(items, "limitation", "未支持样式", "unsupported",
                snapshot.UnsupportedRendererCount + " 个 renderer 无法解析", "需要在报告中明确列出，不得视为已复刻。");
            }
            return items;
        }

        private static void AddLayerItem(List<ReplicationChecklistItem> items, ReferenceLayerStyle layer)
        {
            Add(items, "layer", layer.Name, "pending",
                layer.Type + "；visible=" + layer.Visible + "；transparency=" + layer.Transparency,
                "核对当前图层、可见性和透明度。");
            if (layer.Renderer == null)
            {
                Add(items, "renderer", layer.Name, "unsupported", "未读取到 renderer", "先核对图层类型；无法读取时明确说明。");
                return;
            }
            string status = String.IsNullOrEmpty(layer.Renderer.UnsupportedReason) ? "pending" : "unsupported";
            Add(items, "renderer", layer.Name, status,
                layer.Renderer.RendererType + "；field=" + layer.Renderer.Field +
                "；class_count=" + layer.Renderer.ClassCount,
                String.IsNullOrEmpty(layer.Renderer.UnsupportedReason)
                    ? "按参考字段和符号逐项应用。"
                    : layer.Renderer.UnsupportedReason);
            foreach (ReferenceSymbolStyle symbol in layer.Renderer.Symbols)
            {
                Add(items, "symbol", layer.Name + " / " + symbol.Value, "pending",
                    symbol.SymbolType + "；color=" + symbol.Color + "；size=" +
                    (symbol.HasSize ? symbol.Size.ToString(CultureInfo.InvariantCulture) : "未提供"),
                    "核对颜色、尺寸、线宽或描边后再执行。");
            }
            if (layer.Labels.Count == 0)
            {
                Add(items, "label", layer.Name, "pending", "未配置标注", "核对当前图层是否需要关闭标注。");
            }
            else
            {
                foreach (ReferenceLabelStyle label in layer.Labels)
                {
                    Add(items, "label", layer.Name + " / " + label.ClassName, "pending",
                        "enabled=" + label.Enabled + "；expression=" + label.Expression +
                        "；font_size=" + label.FontSize.ToString(CultureInfo.InvariantCulture) +
                        "；color=" + label.Color,
                        "先核对字段存在，再设置标注和过滤条件。");
                }
            }
        }

        private static void AddLayoutItems(List<ReplicationChecklistItem> items, ReferenceStyleSnapshot snapshot)
        {
            foreach (ReferenceLayoutElementStyle element in snapshot.LayoutElements)
            {
                string target = String.IsNullOrEmpty(element.Name) ? element.ElementType : element.Name;
                Add(items, "layout-element", target, "pending",
                    element.ElementType + "；text=" + element.Text + "；font_size=" +
                    element.FontSize.ToString(CultureInfo.InvariantCulture) + "；color=" + element.Color,
                    "核对元素类型、文字、颜色和位置；无法精确定位时如实说明。");
                if (element.HasMapScale)
                {
                    Add(items, "map-scale", target, "pending",
                        element.MapScale.ToString(CultureInfo.InvariantCulture), "核对当前地图比例或范围。");
                }
            }
        }

        private static void Add(List<ReplicationChecklistItem> items, string category, string target,
            string status, string referenceValue, string reason)
        {
            items.Add(new ReplicationChecklistItem
            {
                Category = category,
                Target = target,
                Status = status,
                ReferenceValue = referenceValue ?? "",
                Reason = reason ?? ""
            });
        }
    }
}
