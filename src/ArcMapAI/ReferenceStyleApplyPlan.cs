using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcMapAI
{
    // Pure, ArcObjects-free parser for one layer_style object produced by
    // inspect_mxd_style. It turns the read-only reference snapshot into an
    // explicit, itemized application plan so the executor can report
    // applied / failed / unsupported per item instead of a vague "done".
    internal sealed class ReferenceStyleApplyStep
    {
        public string Category { get; set; }
        public string Target { get; set; }
        public string Status { get; set; }
        public string ReferenceValue { get; set; }
        public string ActualValue { get; set; }
        public string Reason { get; set; }

        public ReferenceStyleApplyStep()
        {
            Category = "";
            Target = "";
            Status = "pending";
            ReferenceValue = "";
            ActualValue = "";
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
                { "actual_value", ActualValue ?? "" },
                { "reason", Reason ?? "" }
            };
        }
    }

    internal sealed class ReferenceStyleSymbolPlan
    {
        public string Color { get; set; }
        public string OutlineColor { get; set; }
        public bool HasOutlineWidth { get; set; }
        public double OutlineWidth { get; set; }
        public bool HasSize { get; set; }
        public double Size { get; set; }
        public string Value { get; set; }
        public string Label { get; set; }
        public bool HasBreakValue { get; set; }
        public double BreakValue { get; set; }
        public string NativeClassId { get; set; }
        public string NativePayload { get; set; }

        public ReferenceStyleSymbolPlan()
        {
            Color = "";
            OutlineColor = "";
            Value = "";
            Label = "";
        }
    }

    internal sealed class ReferenceStyleLabelPlan
    {
        public bool Enabled { get; set; }
        public string ClassName { get; set; }
        public string Expression { get; set; }
        public string Field { get; set; }
        public string WhereClause { get; set; }
        public string NativeClassId { get; set; }
        public string NativePayload { get; set; }
        public double FontSize { get; set; }
        public string Color { get; set; }

        public ReferenceStyleLabelPlan()
        {
            ClassName = "";
            Expression = "";
            Field = "";
            Color = "";
        }
    }

    internal sealed class ReferenceStyleApplyPlan
    {
        internal const int MaximumSymbols = 64;

        public string TargetLayer { get; set; }
        public string ReferenceLayerName { get; set; }
        public string RendererType { get; set; }
        public string RendererField { get; set; }
        public bool HasVisibility { get; set; }
        public bool Visible { get; set; }
        public bool HasTransparency { get; set; }
        public int Transparency { get; set; }
        public bool ApplyLabels { get; set; }
        public bool Refresh { get; set; }
        public bool HasMinimumBreak { get; set; }
        public double MinimumBreak { get; set; }
        public List<ReferenceStyleSymbolPlan> Symbols { get; set; }
        public List<ReferenceStyleLabelPlan> Labels { get; set; }
        public List<ReferenceStyleApplyStep> Steps { get; set; }

        // Raster renderer plan fields (stretch-color-ramp only).
        public string RasterRendererKind { get; set; }
        public int BandIndex { get; set; }
        public int BandCount { get; set; }
        public string StretchType { get; set; }
        public bool HasInvert { get; set; }
        public bool Invert { get; set; }
        public bool HasStandardDeviations { get; set; }
        public double StandardDeviations { get; set; }
        public List<string> ColorRampColors { get; set; }

        // classify-color-ramp renderer plan fields.
        public List<double> ClassBreaks { get; set; }
        public List<string> ClassColors { get; set; }
        public List<string> ClassLabels { get; set; }
        public bool HasSortClassesAscending { get; set; }
        public bool SortClassesAscending { get; set; }

        public ReferenceStyleApplyPlan()
        {
            TargetLayer = "";
            ReferenceLayerName = "";
            RendererType = "";
            RendererField = "";
            Symbols = new List<ReferenceStyleSymbolPlan>();
            Labels = new List<ReferenceStyleLabelPlan>();
            Steps = new List<ReferenceStyleApplyStep>();
            ApplyLabels = true;
            Refresh = true;
            RasterRendererKind = "";
            StretchType = "";
            ColorRampColors = new List<string>();
            ClassBreaks = new List<double>();
            ClassColors = new List<string>();
            ClassLabels = new List<string>();
        }

        public static ReferenceStyleApplyPlan Parse(IDictionary<string, object> args)
        {
            object raw;
            Dictionary<string, object> style = null;
            if (args != null && args.TryGetValue("layer_style", out raw))
            {
                style = JsonUtil.AsObject(raw);
                if (style == null && raw is string)
                {
                    try { style = JsonUtil.Object((string)raw); }
                    catch { style = null; }
                }
            }
            if (style == null)
                throw new ArgumentException("缺少 layer_style：请传入 inspect_mxd_style 返回的 data_frames[].layers[] 单个图层对象。");

            ReferenceStyleApplyPlan plan = new ReferenceStyleApplyPlan();
            plan.ReferenceLayerName = JsonUtil.String(style, "name", "").Trim();
            plan.TargetLayer = JsonUtil.String(args, "layer", "").Trim();
            if (String.IsNullOrEmpty(plan.TargetLayer))
                plan.TargetLayer = plan.ReferenceLayerName;
            if (String.IsNullOrEmpty(plan.TargetLayer))
                throw new ArgumentException("layer_style 缺少图层名称，请显式提供 layer 参数。");
            plan.ApplyLabels = JsonUtil.Bool(args, "apply_labels", true);
            // A multi-layer replication may defer the expensive full redraw;
            // the caller must set refresh=true on the last write in the batch.
            plan.Refresh = JsonUtil.Bool(args, "refresh", true);

            if (style.ContainsKey("visible"))
            {
                plan.HasVisibility = true;
                plan.Visible = JsonUtil.Bool(style, "visible", true);
                plan.Steps.Add(Step("visibility", plan.TargetLayer, "pending",
                    "visible=" + plan.Visible, "设置当前图层可见性。"));
            }
            if (style.ContainsKey("transparency"))
            {
                plan.HasTransparency = true;
                plan.Transparency = JsonUtil.Int(style, "transparency", 0);
                if (plan.Transparency < 0) plan.Transparency = 0;
                if (plan.Transparency > 100) plan.Transparency = 100;
                plan.Steps.Add(Step("transparency", plan.TargetLayer, "pending",
                    "transparency=" + plan.Transparency, "设置当前图层透明度。"));
            }

            Dictionary<string, object> renderer = JsonUtil.Child(style, "renderer");
            if (renderer == null)
            {
                plan.RendererType = "unsupported";
                plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported", "未读取到 renderer",
                    "参考样式没有 renderer，当前图层 renderer 保持不变。"));
            }
            else
            {
                plan.RendererType = JsonUtil.String(renderer, "renderer_type", "").Trim();
                plan.RendererField = JsonUtil.String(renderer, "field", "").Trim();
                string unsupported = JsonUtil.String(renderer, "unsupported_reason", "").Trim();
                if (plan.RendererType == "raster")
                {
                    ParseRasterRenderer(plan, renderer, unsupported);
                }
                else if (unsupported.Length > 0)
                    plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported",
                        plan.RendererType, unsupported));
                else if (plan.RendererType == "unsupported" ||
                    (plan.RendererType != "simple" && plan.RendererType != "unique-values" &&
                     plan.RendererType != "class-breaks"))
                    plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported",
                        plan.RendererType, "该 renderer 类型暂不支持写入，当前图层 renderer 保持不变。"));
                else
                {
                    plan.HasMinimumBreak = renderer.ContainsKey("minimum_break");
                    plan.MinimumBreak = Double(renderer, "minimum_break", 0);
                    plan.Steps.Add(Step("renderer", plan.TargetLayer, "pending",
                        plan.RendererType + "；field=" + plan.RendererField,
                        "按参考字段、分类和断点重建 renderer。"));
                    List<object> symbols = JsonUtil.List(renderer, "symbols");
                    int count = Math.Min(symbols.Count, MaximumSymbols);
                    for (int index = 0; index < count; index++)
                    {
                        Dictionary<string, object> row = JsonUtil.AsObject(symbols[index]);
                        if (row == null)
                            continue;
                        ReferenceStyleSymbolPlan symbol = new ReferenceStyleSymbolPlan
                        {
                            Color = NormalizeColor(JsonUtil.String(row, "color", "")),
                            OutlineColor = NormalizeColor(JsonUtil.String(row, "outline_color", "")),
                            Value = JsonUtil.String(row, "value", ""),
                            Label = JsonUtil.String(row, "label", ""),
                            NativeClassId = JsonUtil.String(row, "native_class_id", ""),
                            NativePayload = JsonUtil.String(row, "native_payload", "")
                        };
                        symbol.HasOutlineWidth = row.ContainsKey("outline_width");
                        symbol.OutlineWidth = Double(row, "outline_width", 0.4);
                        symbol.HasSize = row.ContainsKey("size");
                        symbol.Size = Double(row, "size", 1.0);
                        symbol.HasBreakValue = row.ContainsKey("break_value");
                        symbol.BreakValue = Double(row, "break_value", 0);
                        plan.Symbols.Add(symbol);
                        plan.Steps.Add(Step("symbol", plan.TargetLayer + " / " + symbol.Value,
                            String.IsNullOrEmpty(symbol.Color) && String.IsNullOrEmpty(symbol.NativePayload)
                                ? "unsupported" : "pending",
                            "color=" + symbol.Color + "；size=" + (symbol.HasSize
                                ? symbol.Size.ToString(CultureInfo.InvariantCulture) : "未提供") +
                                (String.IsNullOrEmpty(symbol.NativePayload) ? "" : "；原生符号载荷"),
                            String.IsNullOrEmpty(symbol.Color) && String.IsNullOrEmpty(symbol.NativePayload)
                                ? "参考颜色为空或无法解析，不臆测颜色。" : "随 renderer 一起写入。"));
                    }
                    if (symbols.Count > MaximumSymbols)
                        plan.Steps.Add(Step("limitation", plan.TargetLayer, "unsupported",
                            symbols.Count + " 个符号", "仅应用前 " + MaximumSymbols + " 个，避免无界 renderer。"));
                }
            }

            List<object> labels = JsonUtil.List(style, "labels");
            for (int index = 0; index < labels.Count; index++)
            {
                Dictionary<string, object> row = JsonUtil.AsObject(labels[index]);
                if (row == null)
                    continue;
                ReferenceStyleLabelPlan label = new ReferenceStyleLabelPlan
                {
                    Enabled = JsonUtil.Bool(row, "enabled", false),
                    ClassName = JsonUtil.String(row, "class_name", ""),
                    Expression = JsonUtil.String(row, "expression", ""),
                    Field = JsonUtil.String(row, "field", ""),
                    WhereClause = JsonUtil.String(row, "where_clause", ""),
                    NativeClassId = JsonUtil.String(row, "native_class_id", ""),
                    NativePayload = JsonUtil.String(row, "native_payload", ""),
                    FontSize = Double(row, "font_size", 10),
                    Color = NormalizeColor(JsonUtil.String(row, "color", ""))
                };
                plan.Labels.Add(label);
                string target = plan.TargetLayer + " / " + label.ClassName;
                if (!plan.ApplyLabels)
                    plan.Steps.Add(Step("label", target, "unsupported", label.Expression,
                        "apply_labels=false，本次跳过标注。"));
                else if (index > 0)
                    plan.Steps.Add(Step("label", target, "unsupported", label.Expression,
                        "多标注类暂只应用第一个，其余需在 ArcMap 手工配置。"));
                else if (!label.Enabled)
                    plan.Steps.Add(Step("label", target, "pending", "enabled=false",
                        "参考未启用标注，将关闭当前图层标注。"));
                else if (String.IsNullOrEmpty(label.Field))
                    plan.Steps.Add(Step("label", target, "unsupported", label.Expression,
                        "参考标注无法解析出字段名，不猜测字段。"));
                else
                    plan.Steps.Add(Step("label", target, "pending",
                        "field=" + label.Field + "；font_size=" +
                        label.FontSize.ToString(CultureInfo.InvariantCulture) + "；color=" + label.Color,
                        "先核对字段存在，再按参考恢复标注并验证 WhereClause。"));
            }
            return plan;
        }

        // Raster replication is limited to the stretch-color-ramp renderer. Every
        // other raster renderer, an unreadable colour ramp or a missing stretch
        // type becomes an explicit unsupported item instead of a silent guess.
        private static void ParseRasterRenderer(ReferenceStyleApplyPlan plan,
            IDictionary<string, object> renderer, string unsupported)
        {
            plan.RasterRendererKind = JsonUtil.String(renderer, "raster_renderer_kind", "").Trim();
            plan.BandIndex = JsonUtil.Int(renderer, "band_index", 0);
            plan.BandCount = JsonUtil.Int(renderer, "band_count", 0);
            plan.StretchType = JsonUtil.String(renderer, "stretch_type", "").Trim();
            plan.HasInvert = renderer.ContainsKey("invert");
            plan.Invert = JsonUtil.Bool(renderer, "invert", false);
            plan.HasStandardDeviations = renderer.ContainsKey("standard_deviations");
            plan.StandardDeviations = Double(renderer, "standard_deviations", 2.0);

            List<object> rawColors = JsonUtil.List(renderer, "color_ramp_colors");
            for (int index = 0; index < rawColors.Count && plan.ColorRampColors.Count < 8; index++)
            {
                string normalized = NormalizeColor(
                    Convert.ToString(rawColors[index], CultureInfo.InvariantCulture));
                if (!String.IsNullOrEmpty(normalized))
                    plan.ColorRampColors.Add(normalized);
            }

            string reference = "raster/" + plan.RasterRendererKind + "；band_index=" + plan.BandIndex +
                "；stretch_type=" + plan.StretchType + "；colors=" + plan.ColorRampColors.Count;
            if (unsupported.Length > 0)
            {
                plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported", reference, unsupported));
                return;
            }
            if (String.Equals(plan.RasterRendererKind, "classify-color-ramp", StringComparison.Ordinal))
            {
                ParseClassifyRasterRenderer(plan, renderer);
                return;
            }
            if (!String.Equals(plan.RasterRendererKind, "stretch-color-ramp", StringComparison.Ordinal))
            {
                plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported", reference,
                    "本版只写入拉伸色带（stretch-color-ramp）与分级色带（classify-color-ramp）栅格 renderer；当前参考为 " +
                    (plan.RasterRendererKind.Length == 0 ? "unknown" : plan.RasterRendererKind) +
                    "，当前图层 renderer 保持不变。"));
                return;
            }
            if (plan.StretchType.Length == 0)
            {
                plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported", reference,
                    "参考缺少 stretch_type，不猜测拉伸方式，当前图层 renderer 保持不变。"));
                return;
            }
            if (plan.ColorRampColors.Count < 2)
            {
                plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported", reference,
                    "参考色带可解析颜色不足 2 个，不猜测色带，当前图层 renderer 保持不变。"));
                return;
            }
            plan.Steps.Add(Step("renderer", plan.TargetLayer, "pending", reference,
                "按参考波段、拉伸类型与色带颜色重建栅格 renderer。"));
        }

        // A classified raster reference is only planned when every class has a
        // readable upper break and colour; anything else stays unsupported.
        private static void ParseClassifyRasterRenderer(ReferenceStyleApplyPlan plan,
            IDictionary<string, object> renderer)
        {
            int classCount = JsonUtil.Int(renderer, "class_count", 0);
            plan.HasSortClassesAscending = renderer.ContainsKey("sort_classes_ascending");
            plan.SortClassesAscending = JsonUtil.Bool(renderer, "sort_classes_ascending", true);
            List<object> symbols = JsonUtil.List(renderer, "symbols");
            int count = Math.Min(symbols.Count, MaximumSymbols);
            bool complete = classCount >= 2 && symbols.Count >= classCount && count == classCount;
            for (int index = 0; index < count; index++)
            {
                Dictionary<string, object> row = JsonUtil.AsObject(symbols[index]);
                if (row == null)
                {
                    complete = false;
                    continue;
                }
                bool hasBreak = row.ContainsKey("break_value");
                double breakValue = Double(row, "break_value", 0);
                string color = NormalizeColor(JsonUtil.String(row, "color", ""));
                string label = JsonUtil.String(row, "label", "");
                if (!hasBreak || String.IsNullOrEmpty(color))
                    complete = false;
                plan.ClassBreaks.Add(breakValue);
                plan.ClassColors.Add(color);
                plan.ClassLabels.Add(label);
            }
            string reference = "raster/classify-color-ramp；class_count=" + classCount +
                "；symbols=" + symbols.Count;
            if (!complete)
            {
                plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported", reference,
                    "参考分级色带缺少可解析的断点或颜色（需要 " + classCount +
                    " 个分级且每级都有 break_value 与 color），不猜测 renderer，当前图层保持不变。"));
                return;
            }
            for (int index = 1; index < plan.ClassBreaks.Count; index++)
            {
                if (plan.ClassBreaks[index] <= plan.ClassBreaks[index - 1])
                {
                    plan.Steps.Add(Step("renderer", plan.TargetLayer, "unsupported", reference,
                        "参考分级断点不是严格递增，不写入 renderer。"));
                    return;
                }
            }
            plan.Steps.Add(Step("renderer", plan.TargetLayer, "pending", reference,
                "按参考分级断点、颜色与图例文字重建 classify-color-ramp renderer。"));
        }

        internal static string NormalizeColor(string value)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 0)
                return "";
            try
            {
                int rgb = CartographyMath.ParseHexRgb(text);
                return "#" + rgb.ToString("X6", CultureInfo.InvariantCulture);
            }
            catch
            {
                return "";
            }
        }

        internal static double Double(IDictionary<string, object> row, string key, double fallback)
        {
            object value;
            if (row == null || !row.TryGetValue(key, out value) || value == null)
                return fallback;
            try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static ReferenceStyleApplyStep Step(string category, string target, string status,
            string referenceValue, string reason)
        {
            return new ReferenceStyleApplyStep
            {
                Category = category,
                Target = target,
                Status = status,
                ReferenceValue = referenceValue ?? "",
                Reason = reason ?? ""
            };
        }
    }
}
