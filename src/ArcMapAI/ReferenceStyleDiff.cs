using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcMapAI
{
    internal sealed class ReferenceStyleDifference
    {
        public string Category { get; set; }
        public string Target { get; set; }
        public string Field { get; set; }
        public object ReferenceValue { get; set; }
        public object CandidateValue { get; set; }
        public string Status { get; set; }
        public string Reason { get; set; }

        public Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                { "category", Category ?? "" },
                { "target", Target ?? "" },
                { "field", Field ?? "" },
                { "reference_value", ReferenceValue },
                { "candidate_value", CandidateValue },
                { "status", Status ?? "different" },
                { "reason", Reason ?? "" }
            };
        }
    }

    internal sealed class ReferenceStyleDiffReport
    {
        public int MatchedValueCount { get; set; }
        public int DeduplicatedReferenceCount { get; set; }
        public readonly List<ReferenceStyleDifference> Differences =
            new List<ReferenceStyleDifference>();

        public Dictionary<string, object> ToDictionary()
        {
            int missing = 0;
            int extra = 0;
            int warning = 0;
            int unsupported = 0;
            int mismatch = 0;
            Dictionary<string, int> categories = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<object> rows = new List<object>();
            foreach (ReferenceStyleDifference difference in Differences)
            {
                rows.Add(difference.ToDictionary());
                if (difference.Status == "missing") { missing++; mismatch++; }
                else if (difference.Status == "extra") { extra++; mismatch++; }
                else if (difference.Status == "warning") warning++;
                else if (difference.Status == "unsupported") unsupported++;
                else mismatch++;
                string category = difference.Category ?? "";
                categories[category] = categories.ContainsKey(category) ? categories[category] + 1 : 1;
            }
            Dictionary<string, object> categorySummary = new Dictionary<string, object>();
            foreach (KeyValuePair<string, int> pair in categories)
                categorySummary[pair.Key] = pair.Value;
            return new Dictionary<string, object>
            {
                { "identical", Differences.Count == 0 },
                { "style_values_match", mismatch == 0 && unsupported == 0 },
                { "difference_count", Differences.Count },
                { "mismatch_count", mismatch },
                { "missing_count", missing },
                { "extra_count", extra },
                { "warning_count", warning },
                { "unsupported_count", unsupported },
                { "matched_value_count", MatchedValueCount },
                { "deduplicated_reference_count", DeduplicatedReferenceCount },
                { "category_summary", categorySummary },
                { "differences", rows },
                { "note", "reference_value 为参考值，candidate_value 为候选/当前值；warning 需人工确认，unsupported 不得视为已精准复刻。" }
            };
        }
    }

    // ArcObjects-free value comparator shared by MXD-file and current-memory comparisons.
    internal static class ReferenceStyleDiff
    {
        private const double NumberTolerance = 0.0001;

        public static ReferenceStyleDiffReport Compare(ReferenceStyleSnapshot reference,
            ReferenceStyleSnapshot candidate, bool deduplicateOverlaps = false,
            bool compareDataSources = false)
        {
            if (reference == null) throw new ArgumentNullException("reference");
            if (candidate == null) throw new ArgumentNullException("candidate");
            Builder builder = new Builder(compareDataSources);
            builder.CompareSnapshots(reference, candidate, deduplicateOverlaps);
            return builder.Report;
        }

        private sealed class Builder
        {
            internal readonly ReferenceStyleDiffReport Report = new ReferenceStyleDiffReport();
            private readonly bool _compareDataSources;

            internal Builder(bool compareDataSources)
            {
                _compareDataSources = compareDataSources;
            }

            internal void CompareSnapshots(ReferenceStyleSnapshot reference,
                ReferenceStyleSnapshot candidate, bool deduplicateOverlaps)
            {
                Number("page", "页面", "page_width", reference.PageWidth, candidate.PageWidth);
                Number("page", "页面", "page_height", reference.PageHeight, candidate.PageHeight);
                Text("page", "页面", "page_units", reference.PageUnits, candidate.PageUnits);
                CompareFrames(reference.DataFrames, candidate.DataFrames);
                CompareLayouts(reference, candidate, deduplicateOverlaps);
            }

            private void CompareFrames(IList<ReferenceDataFrameStyle> reference,
                IList<ReferenceDataFrameStyle> candidate)
            {
                HashSet<ReferenceDataFrameStyle> used = new HashSet<ReferenceDataFrameStyle>();
                foreach (ReferenceDataFrameStyle expected in reference)
                {
                    ReferenceDataFrameStyle actual = Find(candidate, used, expected.Name,
                        delegate(ReferenceDataFrameStyle item) { return item.Name; });
                    string target = "数据框[" + expected.Name + "]";
                    if (actual == null)
                    {
                        Missing("data-frame", target, "frame", expected.Name);
                        continue;
                    }
                    Match();
                    Number("data-frame", target, "index", expected.Index, actual.Index);
                    Text("data-frame", target, "spatial_reference", expected.SpatialReference, actual.SpatialReference);
                    CompareLayers(expected, actual, target);
                }
                foreach (ReferenceDataFrameStyle actual in candidate)
                    if (!used.Contains(actual))
                        Extra("data-frame", "数据框[" + actual.Name + "]", "frame", actual.Name);
            }

            private void CompareLayers(ReferenceDataFrameStyle expectedFrame,
                ReferenceDataFrameStyle actualFrame, string frameTarget)
            {
                HashSet<ReferenceLayerStyle> used = new HashSet<ReferenceLayerStyle>();
                foreach (ReferenceLayerStyle expected in expectedFrame.Layers)
                {
                    ReferenceLayerStyle actual = Find(actualFrame.Layers, used, expected.Name,
                        delegate(ReferenceLayerStyle item) { return item.Name; });
                    string target = frameTarget + "/图层[" + expected.Name + "]";
                    if (actual == null)
                    {
                        Missing("layer", target, "layer", expected.Name);
                        continue;
                    }
                    Match();
                    Text("layer", target, "path", expected.Path, actual.Path);
                    Text("layer", target, "type", expected.Type, actual.Type);
                    Text("layer", target, "geometry_type", expected.GeometryType, actual.GeometryType);
                    Boolean("layer", target, "visible", expected.Visible, actual.Visible);
                    Number("layer", target, "transparency", expected.Transparency, actual.Transparency);
                    Boolean("layer", target, "is_group", expected.IsGroup, actual.IsGroup);
                    if (_compareDataSources)
                        Text("layer", target, "data_source", expected.DataSource, actual.DataSource, false,
                            "数据源路径不同不一定是显示样式偏差，需确认是否使用同一数据。");
                    CompareRenderer(expected, actual, target);
                    CompareLabels(expected.Labels, actual.Labels, target);
                }
                foreach (ReferenceLayerStyle actual in actualFrame.Layers)
                    if (!used.Contains(actual))
                        Extra("layer", frameTarget + "/图层[" + actual.Name + "]", "layer", actual.Name);
            }

            private void CompareRenderer(ReferenceLayerStyle expected, ReferenceLayerStyle actual,
                string target)
            {
                if (expected.Renderer == null || actual.Renderer == null)
                {
                    if (expected.Renderer == null && actual.Renderer == null) { Match(); return; }
                    Different("renderer", target, "renderer",
                        expected.Renderer == null ? "未提供" : expected.Renderer.RendererType,
                        actual.Renderer == null ? "未提供" : actual.Renderer.RendererType, "different", "");
                    return;
                }
                ReferenceRendererStyle reference = expected.Renderer;
                ReferenceRendererStyle candidate = actual.Renderer;
                Text("renderer", target, "renderer_type", reference.RendererType, candidate.RendererType);
                Text("renderer", target, "field", reference.Field, candidate.Field);
                Number("renderer", target, "class_count", reference.ClassCount, candidate.ClassCount);
                OptionalNumber("renderer", target, "minimum_break", reference.HasMinimumBreak,
                    reference.MinimumBreak, candidate.HasMinimumBreak, candidate.MinimumBreak, null);
                if (!String.IsNullOrEmpty(reference.UnsupportedReason))
                    Different("renderer", target, "unsupported_reason", reference.UnsupportedReason,
                        candidate.UnsupportedReason ?? "", "unsupported", "参考 renderer 未被完整解析，不能据此宣称精准复刻。");
                CompareSymbols(reference.Symbols, candidate.Symbols, target);
            }

            private void CompareSymbols(IList<ReferenceSymbolStyle> reference,
                IList<ReferenceSymbolStyle> candidate, string target)
            {
                int shared = Math.Min(reference.Count, candidate.Count);
                for (int index = 0; index < shared; index++)
                {
                    ReferenceSymbolStyle expected = reference[index];
                    ReferenceSymbolStyle actual = candidate[index];
                    string symbolTarget = target + "/符号[#" + index + " " + expected.Value + "]";
                    Match();
                    Text("symbol", symbolTarget, "symbol_type", expected.SymbolType, actual.SymbolType);
                    Text("symbol", symbolTarget, "geometry_type", expected.GeometryType, actual.GeometryType);
                    Text("symbol", symbolTarget, "value", expected.Value, actual.Value);
                    Text("symbol", symbolTarget, "label", expected.Label, actual.Label);
                    Text("symbol", symbolTarget, "color", expected.Color, actual.Color, true);
                    Text("symbol", symbolTarget, "outline_color", expected.OutlineColor, actual.OutlineColor, true);
                    OptionalNumber("symbol", symbolTarget, "outline_width", expected.HasOutlineWidth,
                        expected.OutlineWidth, actual.HasOutlineWidth, actual.OutlineWidth, null);
                    OptionalNumber("symbol", symbolTarget, "size", expected.HasSize,
                        expected.Size, actual.HasSize, actual.Size, null);
                    OptionalNumber("symbol", symbolTarget, "break_value", expected.HasBreakValue,
                        expected.BreakValue, actual.HasBreakValue, actual.BreakValue, null);
                    if (!String.IsNullOrEmpty(expected.NativeError))
                        Different("symbol", symbolTarget, "native_error", expected.NativeError,
                            actual.NativeError ?? "", "unsupported", "参考原生符号读取失败。");
                }
                for (int index = shared; index < reference.Count; index++)
                    Missing("symbol", target + "/符号[#" + index + "]", "symbol", reference[index].Value);
                for (int index = shared; index < candidate.Count; index++)
                    Extra("symbol", target + "/符号[#" + index + "]", "symbol", candidate[index].Value);
            }

            private void CompareLabels(IList<ReferenceLabelStyle> reference,
                IList<ReferenceLabelStyle> candidate, string target)
            {
                HashSet<ReferenceLabelStyle> used = new HashSet<ReferenceLabelStyle>();
                foreach (ReferenceLabelStyle expected in reference)
                {
                    ReferenceLabelStyle actual = Find(candidate, used, expected.ClassName,
                        delegate(ReferenceLabelStyle item) { return item.ClassName; });
                    string labelTarget = target + "/标注[" + expected.ClassName + "]";
                    if (actual == null)
                    {
                        Missing("label", labelTarget, "label_class", expected.ClassName);
                        continue;
                    }
                    Match();
                    Boolean("label", labelTarget, "enabled", expected.Enabled, actual.Enabled);
                    Text("label", labelTarget, "expression", expected.Expression, actual.Expression);
                    Text("label", labelTarget, "field", expected.Field, actual.Field);
                    Number("label", labelTarget, "font_size", expected.FontSize, actual.FontSize);
                    Text("label", labelTarget, "color", expected.Color, actual.Color, true);
                    Text("label", labelTarget, "where_clause", expected.WhereClause, actual.WhereClause);
                    if (!String.IsNullOrEmpty(expected.NativeError))
                        Different("label", labelTarget, "native_error", expected.NativeError,
                            actual.NativeError ?? "", "unsupported", "参考原生标注读取失败。");
                }
                foreach (ReferenceLabelStyle actual in candidate)
                    if (!used.Contains(actual))
                        Extra("label", target + "/标注[" + actual.ClassName + "]", "label_class", actual.ClassName);
            }

            private void CompareLayouts(ReferenceStyleSnapshot reference,
                ReferenceStyleSnapshot candidate, bool deduplicateOverlaps)
            {
                HashSet<int> redundant = new HashSet<int>();
                if (deduplicateOverlaps)
                    foreach (int index in LayoutOverlapResolver.Analyze(reference.LayoutElements).RedundantIndices)
                        redundant.Add(index);
                Report.DeduplicatedReferenceCount = redundant.Count;
                List<ReferenceLayoutElementStyle> expectedElements = new List<ReferenceLayoutElementStyle>();
                for (int index = 0; index < reference.LayoutElements.Count; index++)
                    if (!redundant.Contains(index))
                        expectedElements.Add(reference.LayoutElements[index]);

                HashSet<ReferenceLayoutElementStyle> used = new HashSet<ReferenceLayoutElementStyle>();
                foreach (ReferenceLayoutElementStyle expected in expectedElements)
                {
                    string key = LayoutKey(expected);
                    ReferenceLayoutElementStyle actual = Find(candidate.LayoutElements, used, key, LayoutKey);
                    string target = "布局[" + expected.ElementType + " " + expected.Name + "]";
                    if (actual == null)
                    {
                        Missing("layout", target, "element", expected.ElementType);
                        continue;
                    }
                    Match();
                    int expectedIndex = expectedElements.IndexOf(expected);
                    int actualIndex = candidate.LayoutElements.IndexOf(actual);
                    Number("layout", target, "container_index", expectedIndex, actualIndex);
                    Text("layout", target, "geometry_kind", expected.GeometryKind, actual.GeometryKind);
                    bool legendBounds = expected.IsLegend || expected.MapSurroundKind.IndexOf(
                        "legend", StringComparison.OrdinalIgnoreCase) >= 0;
                    string warning = legendBounds ? "原生图例可能按当前内容自适应边界；需单独视觉确认，不伪装成完全一致。" : null;
                    OptionalBounds(expected, actual, target, warning);
                    Text("layout", target, "text", expected.Text, actual.Text);
                    Number("layout", target, "font_size", expected.FontSize, actual.FontSize);
                    Text("layout", target, "color", expected.Color, actual.Color, true);
                    OptionalNumber("layout", target, "map_scale", expected.HasMapScale,
                        expected.MapScale, actual.HasMapScale, actual.MapScale, null);
                    LayoutAssociation(expected, actual, target);
                    Text("layout", target, "map_surround_name", expected.MapSurroundName, actual.MapSurroundName);
                    Text("layout", target, "map_surround_kind", expected.MapSurroundKind, actual.MapSurroundKind);
                    if (!String.IsNullOrEmpty(expected.NativeError) ||
                        !String.IsNullOrEmpty(expected.NativeSurroundError) ||
                        (expected.ElementType != "MapFrame" &&
                            String.IsNullOrEmpty(expected.NativePayload) &&
                            String.IsNullOrEmpty(expected.NativeSurroundPayload)))
                        Different("layout", target, "native_payload",
                            String.IsNullOrEmpty(expected.NativeError)
                                ? (String.IsNullOrEmpty(expected.NativeSurroundError) ? "未提取到原生载荷" : expected.NativeSurroundError)
                                : expected.NativeError,
                            "当前值不参与载荷文本比较", "unsupported", "参考布局原生载荷未完整提取，不能保证精准恢复。");
                }
                foreach (ReferenceLayoutElementStyle actual in candidate.LayoutElements)
                    if (!used.Contains(actual))
                        Extra("layout", "布局[" + actual.ElementType + " " + actual.Name + "]", "element", actual.ElementType);
            }

            private void LayoutAssociation(ReferenceLayoutElementStyle expected,
                ReferenceLayoutElementStyle actual, string target)
            {
                const string reason = "只读参考 MXD 未解析地图环绕关联；当前内存已补全关联，属于信息补全而非样式回退，仍需视觉确认。";
                if (String.IsNullOrEmpty(expected.MapName) && !String.IsNullOrEmpty(actual.MapName))
                    Different("layout", target, "map_name", expected.MapName ?? "", actual.MapName,
                        "warning", reason);
                else
                    Text("layout", target, "map_name", expected.MapName, actual.MapName);
                if (!expected.MapFrameAssociated && actual.MapFrameAssociated)
                    Different("layout", target, "map_frame_associated", false, true, "warning", reason);
                else
                    Boolean("layout", target, "map_frame_associated", expected.MapFrameAssociated, actual.MapFrameAssociated);
            }

            private void OptionalBounds(ReferenceLayoutElementStyle expected,
                ReferenceLayoutElementStyle actual, string target, string warning)
            {
                if (!expected.HasBounds || !actual.HasBounds)
                {
                    if (!expected.HasBounds && !actual.HasBounds) { Match(); return; }
                    Different("layout", target, "bounds", expected.HasBounds ? "有" : "无",
                        actual.HasBounds ? "有" : "无", "different", warning ?? "");
                    return;
                }
                Number("layout", target, "bounds.xmin", expected.XMin, actual.XMin, warning);
                Number("layout", target, "bounds.ymin", expected.YMin, actual.YMin, warning);
                Number("layout", target, "bounds.xmax", expected.XMax, actual.XMax, warning);
                Number("layout", target, "bounds.ymax", expected.YMax, actual.YMax, warning);
            }

            private static string LayoutKey(ReferenceLayoutElementStyle item)
            {
                return (item.ElementType ?? "") + "\n" + (item.Name ?? "");
            }

            private void OptionalNumber(string category, string target, string field,
                bool hasReference, double reference, bool hasCandidate, double candidate,
                string warning)
            {
                if (!hasReference || !hasCandidate)
                {
                    if (!hasReference && !hasCandidate) { Match(); return; }
                    Different(category, target, field, hasReference ? (object)Round(reference) : "未提供",
                        hasCandidate ? (object)Round(candidate) : "未提供", "different", warning ?? "");
                    return;
                }
                Number(category, target, field, reference, candidate, warning);
            }

            private void Text(string category, string target, string field,
                string reference, string candidate, bool ignoreCase = false,
                string warning = null)
            {
                string expected = reference ?? "";
                string actual = candidate ?? "";
                StringComparison comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (String.Equals(expected, actual, comparison)) { Match(); return; }
                Different(category, target, field, expected, actual,
                    String.IsNullOrEmpty(warning) ? "different" : "warning", warning ?? "");
            }

            private void Number(string category, string target, string field,
                double reference, double candidate, string warning = null)
            {
                if (Math.Abs(reference - candidate) <= NumberTolerance) { Match(); return; }
                Different(category, target, field, Round(reference), Round(candidate),
                    String.IsNullOrEmpty(warning) ? "different" : "warning", warning ?? "");
            }

            private void Boolean(string category, string target, string field,
                bool reference, bool candidate)
            {
                if (reference == candidate) { Match(); return; }
                Different(category, target, field, reference, candidate, "different", "");
            }

            private void Missing(string category, string target, string field, object value)
            {
                Different(category, target, field, value, null, "missing", "参考有而候选缺少。");
            }

            private void Extra(string category, string target, string field, object value)
            {
                Different(category, target, field, null, value, "extra", "候选有而参考没有。");
            }

            private void Different(string category, string target, string field,
                object reference, object candidate, string status, string reason)
            {
                Report.Differences.Add(new ReferenceStyleDifference
                {
                    Category = category,
                    Target = target,
                    Field = field,
                    ReferenceValue = reference,
                    CandidateValue = candidate,
                    Status = status,
                    Reason = reason
                });
            }

            private void Match()
            {
                Report.MatchedValueCount++;
            }

            private static double Round(double value)
            {
                return ReferenceStyleSnapshot.Round(value);
            }

            private static T Find<T>(IList<T> candidates, HashSet<T> used, string key,
                Func<T, string> selector) where T : class
            {
                foreach (T candidate in candidates)
                {
                    if (used.Contains(candidate) ||
                        !String.Equals(selector(candidate) ?? "", key ?? "", StringComparison.OrdinalIgnoreCase))
                        continue;
                    used.Add(candidate);
                    return candidate;
                }
                return null;
            }
        }
    }
}
