using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcMapAI
{
    // A pure plan built from the typed reference snapshot. Elements are kept in
    // their real container order. Distinct repeated names are preserved; only
    // highly overlapping same-name map surrounds can be deduplicated.
    internal sealed class ReferenceLayoutElementPlan
    {
        public int Index { get; set; }
        public int StepIndex { get; set; }
        public string Name { get; set; }
        public string ElementType { get; set; }
        public string GeometryKind { get; set; }
        public bool HasBounds { get; set; }
        public double XMin { get; set; }
        public double YMin { get; set; }
        public double XMax { get; set; }
        public double YMax { get; set; }
        public string Text { get; set; }
        public double FontSize { get; set; }
        public string Color { get; set; }
        public string MapName { get; set; }
        public string MapSurroundName { get; set; }
        public string MapSurroundKind { get; set; }
        public bool IsLegend { get; set; }
        public bool HasMapScale { get; set; }
        public double MapScale { get; set; }
        public string NativeClassId { get; set; }
        public string NativePayload { get; set; }
        public string NativeError { get; set; }
        public string NativeSurroundClassId { get; set; }
        public string NativeSurroundPayload { get; set; }
        public string NativeSurroundError { get; set; }
    }

    internal sealed class ReferenceLayoutApplyPlan
    {
        public string ReferencePath { get; set; }
        public double PageWidth { get; set; }
        public double PageHeight { get; set; }
        public string PageUnits { get; set; }
        public bool SwitchToLayout { get; set; }
        public bool DeduplicateOverlaps { get; set; }
        public int EnforcedGeometryCount { get; set; }
        public int ZOrderNormalizedCount { get; set; }
        public string ZOrderError { get; set; }
        public LayoutOverlapReport OverlapReport { get; set; }
        public List<ReferenceLayoutElementStyle> ReferenceElements { get; set; }
        public List<ReferenceLayoutElementPlan> Elements { get; set; }
        public List<ReferenceStyleApplyStep> Steps { get; set; }

        public ReferenceLayoutApplyPlan()
        {
            ReferencePath = "";
            PageUnits = "";
            DeduplicateOverlaps = true;
            OverlapReport = new LayoutOverlapReport();
            ReferenceElements = new List<ReferenceLayoutElementStyle>();
            Elements = new List<ReferenceLayoutElementPlan>();
            Steps = new List<ReferenceStyleApplyStep>();
        }

        public static ReferenceLayoutApplyPlan FromSnapshot(
            ReferenceStyleSnapshot snapshot, string referencePath)
        {
            return FromSnapshot(snapshot, referencePath, true);
        }

        public static ReferenceLayoutApplyPlan FromSnapshot(
            ReferenceStyleSnapshot snapshot, string referencePath,
            bool deduplicateOverlaps)
        {
            if (snapshot == null)
                throw new ArgumentException("参考布局快照为空。");
            ReferenceLayoutApplyPlan plan = new ReferenceLayoutApplyPlan
            {
                ReferencePath = referencePath ?? "",
                PageWidth = snapshot.PageWidth,
                PageHeight = snapshot.PageHeight,
                PageUnits = snapshot.PageUnits ?? "",
                DeduplicateOverlaps = deduplicateOverlaps,
                OverlapReport = LayoutOverlapResolver.Analyze(snapshot.LayoutElements)
            };
            plan.Steps.Add(Step("page", "页面尺寸", "pending",
                plan.PageWidth.ToString("0.######", CultureInfo.InvariantCulture) + " × " +
                plan.PageHeight.ToString("0.######", CultureInfo.InvariantCulture) + " " +
                plan.PageUnits,
                "仅核对当前页面尺寸与单位；不一致时不得自动换算或缩放。"));

            HashSet<int> redundantIndices = new HashSet<int>();
            if (deduplicateOverlaps)
            {
                foreach (int index in plan.OverlapReport.RedundantIndices)
                    redundantIndices.Add(index);
            }

            int mapFrameCount = 0;
            for (int index = 0; index < snapshot.LayoutElements.Count; index++)
            {
                ReferenceLayoutElementStyle source = snapshot.LayoutElements[index];
                ReferenceLayoutElementPlan item = new ReferenceLayoutElementPlan
                {
                    Index = index,
                    Name = source.Name ?? "",
                    ElementType = source.ElementType ?? "",
                    GeometryKind = source.GeometryKind ?? "",
                    HasBounds = source.HasBounds,
                    XMin = source.XMin,
                    YMin = source.YMin,
                    XMax = source.XMax,
                    YMax = source.YMax,
                    Text = source.Text ?? "",
                    FontSize = source.FontSize,
                    Color = source.Color ?? "",
                    MapName = source.MapName ?? "",
                    MapSurroundName = source.MapSurroundName ?? "",
                    MapSurroundKind = source.MapSurroundKind ?? "",
                    IsLegend = source.IsLegend,
                    HasMapScale = source.HasMapScale,
                    MapScale = source.MapScale,
                    NativeClassId = source.NativeClassId ?? "",
                    NativePayload = source.NativePayload ?? "",
                    NativeError = source.NativeError ?? "",
                    NativeSurroundClassId = source.NativeSurroundClassId ?? "",
                    NativeSurroundPayload = source.NativeSurroundPayload ?? "",
                    NativeSurroundError = source.NativeSurroundError ?? ""
                };
                string target = "#" + index.ToString(CultureInfo.InvariantCulture) +
                    " " + item.ElementType + " " + item.Name;
                string referenceValue = item.ElementType + "；" +
                    (item.HasBounds ? "bounds=" + Bounds(item) : "bounds=无") +
                    (String.IsNullOrEmpty(item.Text) ? "" : "；text=" + item.Text) +
                    (item.HasMapScale ? "；scale=" + item.MapScale.ToString(
                        "0.######", CultureInfo.InvariantCulture) : "");

                string status = "pending";
                string reason = "按参考原生载荷恢复；不调用近似布局工具。";
                if (redundantIndices.Contains(index))
                {
                    double overlap = 0.0;
                    foreach (LayoutOverlapPair pair in plan.OverlapReport.DuplicatePairs)
                    {
                        if (pair.FirstIndex == index || pair.SecondIndex == index)
                            overlap = Math.Max(overlap, pair.OverlapRatio);
                    }
                    status = "deduplicated";
                    reason = "同名 MapSurroundFrame 与保留实例重叠 " +
                        overlap.ToString("0.0%", CultureInfo.InvariantCulture) +
                        "；默认仅保留参考容器顺序中最后恢复的最上层实例，避免视觉叠压。" +
                        "需要逐元素原样复制时可传 deduplicate_overlaps=false。";
                }
                else if (item.ElementType == "MapFrame")
                {
                    mapFrameCount++;
                    if (mapFrameCount > 1)
                    {
                        status = "unsupported";
                        reason = "当前版本只保留并调整当前文档的主图框，不新增第二个数据框。";
                    }
                }
                else if (!item.HasBounds)
                {
                    status = "unsupported";
                    reason = "参考元素没有可用边界；不能依赖原生载荷的默认位置，否则可能多个元素堆叠。";
                }
                else if (String.IsNullOrEmpty(item.NativePayload) &&
                    String.IsNullOrEmpty(item.NativeSurroundPayload))
                {
                    status = "unsupported";
                    reason = "参考元素没有可用的原生样式载荷；" +
                        (String.IsNullOrEmpty(item.NativeError)
                            ? "不能用近似元素冒充参考。" : item.NativeError);
                }
                item.StepIndex = plan.Steps.Count;
                plan.Steps.Add(Step(item.ElementType == "MapFrame" ? "map-frame" : "layout-element",
                    target, status, referenceValue, reason));
                plan.Elements.Add(item);
                if (status == "pending")
                    plan.ReferenceElements.Add(source);
            }
            return plan;
        }

        private static string Bounds(ReferenceLayoutElementPlan item)
        {
            return "(" + item.XMin.ToString("0.######", CultureInfo.InvariantCulture) + ", " +
                item.YMin.ToString("0.######", CultureInfo.InvariantCulture) + ", " +
                item.XMax.ToString("0.######", CultureInfo.InvariantCulture) + ", " +
                item.YMax.ToString("0.######", CultureInfo.InvariantCulture) + ")";
        }

        private static ReferenceStyleApplyStep Step(string category, string target,
            string status, string referenceValue, string reason)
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
