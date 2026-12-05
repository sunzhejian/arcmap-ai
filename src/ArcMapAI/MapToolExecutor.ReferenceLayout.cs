using System;
using System.Collections.Generic;
using System.Globalization;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.esriSystem;
using ESRI.ArcGIS.Geometry;

namespace ArcMapAI
{
    // Applies the reference PageLayout to the CURRENT in-memory document.
    // The reference MXD is opened read-only inside ArcMap, the current main
    // MapFrame is preserved, and previously generated replica elements are
    // replaced by their native ArcObjects payloads. No approximate layout tool
    // is used and no document is saved.
    internal sealed partial class MapToolExecutor
    {
        private const string ReplicaElementMarker = "ArcMapAI.ReferenceLayout.v1";
        private const double LayoutTolerance = 0.0001;

        private static object GetLayoutStyle(IMxDocument document)
        {
            return MxdStyleReader.InspectCurrentLayoutStyle(document);
        }

        private object ApplyReferenceLayout(IMxDocument document, IDictionary<string, object> args)
        {
            string referencePath = MxdStyleReader.ValidateReferencePath(
                JsonUtil.String(args, "reference_path", ""));
            bool cacheHit;
            ReferenceStyleSnapshot snapshot = MxdStyleReader.ReadReferenceSnapshot(
                referencePath, out cacheHit);
            bool deduplicateOverlaps = JsonUtil.Bool(args, "deduplicate_overlaps", true);
            ReferenceLayoutApplyPlan plan = ReferenceLayoutApplyPlan.FromSnapshot(
                snapshot, referencePath, deduplicateOverlaps);
            plan.SwitchToLayout = JsonUtil.Bool(args, "switch_to_layout", false);

            IPageLayout pageLayout = document.PageLayout;
            if (pageLayout == null)
                throw new InvalidOperationException("当前 MXD 没有可用的布局视图。");
            IGraphicsContainer container = (IGraphicsContainer)pageLayout;
            IFrameElement frameElement = container.FindFrame(document.FocusMap);
            IMapFrame mapFrame = frameElement as IMapFrame;
            if (mapFrame == null)
                throw new InvalidOperationException("布局中没有当前地图的地图框。");
            IActiveView pageView = (IActiveView)pageLayout;

            if (!VerifyPageSize(pageLayout, plan))
            {
                // Reference bounds are absolute page coordinates. Applying them
                // to a different page would bunch elements into one corner.
                for (int index = 1; index < plan.Steps.Count; index++)
                {
                    plan.Steps[index].Status = "unsupported";
                    plan.Steps[index].Reason = "页面尺寸或单位与参考不一致；已中止全部布局写入，避免坐标错位与重叠。";
                }
                return BuildLayoutApplyResult(plan, 0,
                    new List<Dictionary<string, object>>(), cacheHit);
            }
            List<Dictionary<string, object>> removedElements;
            int removed = RemovePreviousReplicaElements(container, plan.ReferenceElements,
                out removedElements);
            foreach (ReferenceLayoutElementPlan item in plan.Elements)
            {
                ReferenceStyleApplyStep step = plan.Steps[item.StepIndex];
                if (step.Status != "pending")
                    continue;
                try
                {
                    if (item.ElementType == "MapFrame")
                        MarkStep(step, "applied", ApplyReferenceMapFrame(document, mapFrame, item), "");
                    else
                        MarkStep(step, "applied",
                            RestoreReferenceLayoutElement(document, pageView, container,
                                mapFrame, item), "");
                }
                catch (Exception ex)
                {
                    step.Status = "failed";
                    step.Reason = "原生参考布局元素恢复失败；未替换为近似元素。" +
                        ex.GetBaseException().Message;
                    AppLog.Error("apply-reference-layout", ex);
                }
            }

            if (plan.SwitchToLayout && !(document.ActiveView is IPageLayout))
                document.ActiveView = pageView;
            try { pageView.Refresh(); } catch { }
            plan.EnforcedGeometryCount = EnforceReplicaGeometry(container, plan);
            RefreshDocument(document);
            try { plan.ZOrderNormalizedCount = NormalizeReferenceZOrder(container, plan); }
            catch (Exception ex)
            {
                plan.ZOrderError = ex.GetBaseException().Message;
                AppLog.Error("normalize-reference-z-order", ex);
            }
            // A full document refresh can make native legend/scale frames
            // auto-fit once more. Reassert every reference bound afterwards.
            plan.EnforcedGeometryCount += EnforceReplicaGeometry(container, plan);
            try { pageView.Refresh(); } catch { }
            return BuildLayoutApplyResult(plan, removed, removedElements, cacheHit);
        }

        private static bool VerifyPageSize(IPageLayout pageLayout, ReferenceLayoutApplyPlan plan)
        {
            ReferenceStyleApplyStep step = plan.Steps[0];
            double width;
            double height;
            pageLayout.Page.QuerySize(out width, out height);
            string units = pageLayout.Page.Units.ToString();
            if (Math.Abs(width - plan.PageWidth) > LayoutTolerance ||
                Math.Abs(height - plan.PageHeight) > LayoutTolerance ||
                !String.Equals(units, plan.PageUnits, StringComparison.Ordinal))
            {
                step.Status = "unsupported";
                step.Reason = "当前页面为 " + width.ToString("0.######", CultureInfo.InvariantCulture) +
                    " × " + height.ToString("0.######", CultureInfo.InvariantCulture) + " " + units +
                    "，与参考不一致；未自动换算或缩放，布局元素位置不能视为已准确复刻。";
                step.ActualValue = width.ToString("0.######", CultureInfo.InvariantCulture) +
                    " × " + height.ToString("0.######", CultureInfo.InvariantCulture) + " " + units;
                return false;
            }
            step.Status = "verified";
            step.ActualValue = width.ToString("0.######", CultureInfo.InvariantCulture) +
                " × " + height.ToString("0.######", CultureInfo.InvariantCulture) + " " + units;
            step.Reason = "当前页面尺寸与单位已核对，无需修改。";
            return true;
        }

        private static int RemovePreviousReplicaElements(IGraphicsContainer container,
            IList<ReferenceLayoutElementStyle> referenceElements,
            out List<Dictionary<string, object>> removedElements)
        {
            List<IElement> matches = new List<IElement>();
            removedElements = new List<Dictionary<string, object>>();
            container.Reset();
            IElement element;
            while ((element = container.Next()) != null)
            {
                // Never replace the live MapFrame: map surrounds still need it
                // and its extent is restored by ApplyReferenceMapFrame.
                if (element is IMapFrame)
                    continue;
                bool marked = false;
                string marker = "";
                IElementProperties2 properties = element as IElementProperties2;
                if (properties != null)
                {
                    try
                    {
                        marker = Convert.ToString(properties.CustomProperty,
                            CultureInfo.InvariantCulture) ?? "";
                        marked = marker == ReplicaElementMarker ||
                            marker.StartsWith(ReplicaElementMarker + "|", StringComparison.Ordinal);
                    }
                    catch { }
                }
                IMapSurroundFrame surroundFrame = element as IMapSurroundFrame;
                bool isLegend = false;
                if (surroundFrame != null && surroundFrame.MapSurround != null)
                    isLegend = surroundFrame.MapSurround is ILegend;
                ReferenceLayoutElementStyle existing = MxdStyleReader.ReadCurrentLayoutElement(element);
                existing.IsLegend = isLegend;
                bool sameKind = LayoutOverlapResolver.ShouldReplaceExistingElement(
                    existing, referenceElements);
                if (!marked && !sameKind)
                    continue;
                matches.Add(element);
                removedElements.Add(new Dictionary<string, object>
                {
                    { "name", existing.Name ?? "" },
                    { "element_type", existing.ElementType ?? "" },
                    { "map_surround_name", existing.MapSurroundName ?? "" },
                    { "map_surround_kind", existing.MapSurroundKind ?? "" },
                    { "reason", marked ? "plugin-marker" : "same-kind-existing-element" },
                    { "custom_property", marker }
                });
            }
            foreach (IElement match in matches)
                container.DeleteElement(match);
            return matches.Count;
        }

        private static int RemovePreviousReplicaElements(IGraphicsContainer container)
        {
            List<Dictionary<string, object>> ignored;
            return RemovePreviousReplicaElements(container,
                new List<ReferenceLayoutElementStyle>(), out ignored);
        }

        private static string ApplyReferenceMapFrame(IMxDocument document,
            IMapFrame mapFrame, ReferenceLayoutElementPlan item)
        {
            if (!item.HasBounds)
                throw new ArgumentException("参考 MapFrame 没有可用边界。");
            IEnvelope envelope = new EnvelopeClass();
            envelope.PutCoords(item.XMin, item.YMin, item.XMax, item.YMax);
            IElement frameElement = (IElement)mapFrame;
            frameElement.Geometry = envelope;
            if (item.HasMapScale)
                mapFrame.MapScale = item.MapScale;
            if (!String.IsNullOrEmpty(item.MapName) && document.FocusMap != null &&
                !String.Equals(document.FocusMap.Name, item.MapName, StringComparison.Ordinal))
                document.FocusMap.Name = item.MapName;

            IEnvelope actual = frameElement.Geometry.Envelope;
            double actualScale = mapFrame.MapScale;
            if (actual == null || Math.Abs(actual.XMin - item.XMin) > LayoutTolerance ||
                Math.Abs(actual.YMin - item.YMin) > LayoutTolerance ||
                Math.Abs(actual.XMax - item.XMax) > LayoutTolerance ||
                Math.Abs(actual.YMax - item.YMax) > LayoutTolerance ||
                (item.HasMapScale && Math.Abs(actualScale - item.MapScale) > 0.01))
                throw new InvalidOperationException("MapFrame 边界或比例回读与参考不一致。");
            return "bounds=(" + actual.XMin.ToString("0.######", CultureInfo.InvariantCulture) +
                "," + actual.YMin.ToString("0.######", CultureInfo.InvariantCulture) + "," +
                actual.XMax.ToString("0.######", CultureInfo.InvariantCulture) + "," +
                actual.YMax.ToString("0.######", CultureInfo.InvariantCulture) +
                ")；map_scale=" + actualScale.ToString("0.######", CultureInfo.InvariantCulture) +
                "；map=" + (document.FocusMap == null ? "" : document.FocusMap.Name);
        }

        private static string RestoreReferenceLayoutElement(IMxDocument document,
            IActiveView pageView, IGraphicsContainer container, IMapFrame mapFrame,
            ReferenceLayoutElementPlan item)
        {
            IElement element = LoadReferenceElement(document, mapFrame, item);
            bool legendFixedFrame = PrepareNativeLegendFrame(element);
            if (item.ElementType == "TextElement" && !String.IsNullOrEmpty(item.Text))
            {
                ITextElement textElement = element as ITextElement;
                if (textElement == null)
                    throw new ArgumentException("参考 TextElement 载荷未恢复为文本元素。");
                textElement.Text = item.Text;
            }
            ApplyElementGeometry(element, item);
            TagReplicaElement(element, item);
            try { element.Activate(pageView.ScreenDisplay); } catch { }
            container.AddElement(element, 0);
            // Legends recalculate their own bounds when activated and inserted.
            // Reapply the exact reference geometry after insertion and notify
            // the container; otherwise the frame silently auto-fits.
            if (item.HasBounds)
            {
                ApplyElementGeometry(element, item);
                container.UpdateElement(element);
            }
            IEnvelope actual = element.Geometry == null ? null : element.Geometry.Envelope;
            if (item.HasBounds && !BoundsMatch(actual, item))
            {
                // A legend can keep recalculating its content size. Ask the
                // native map surround to fit the exact reference frame, then
                // reapply the frame geometry one final time.
                IMapSurroundFrame surroundFrame = element as IMapSurroundFrame;
                if (surroundFrame != null && surroundFrame.MapSurround != null)
                {
                    IEnvelope target = new EnvelopeClass();
                    target.PutCoords(item.XMin, item.YMin, item.XMax, item.YMax);
                    bool changed;
                    try
                    {
                        surroundFrame.MapSurround.FitToBounds(
                            pageView.ScreenDisplay, target, out changed);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Error("layout-fit-bounds", ex);
                    }
                    ApplyElementGeometry(element, item);
                    container.UpdateElement(element);
                    actual = element.Geometry == null ? null : element.Geometry.Envelope;
                }
            }
            // Some ArcObjects elements replace their property bag during
            // UpdateElement/FitToBounds. Reapply the idempotence marker last;
            // do not call UpdateElement again after this point.
            TagReplicaElement(element, item);
            if (item.HasBounds && !BoundsMatch(actual, item))
                throw new InvalidOperationException("布局元素边界回读与参考不一致。");
            return item.ElementType + "；name=" + item.Name +
                "；native_payload=" + (String.IsNullOrEmpty(item.NativePayload) ? "surround" : "frame") +
                (legendFixedFrame ? "；legend_fixed_frame=true" : "") +
                (String.IsNullOrEmpty(item.Text) ? "" : "；text=" + item.Text);
        }

        private static IElement LoadReferenceElement(IMxDocument document,
            IMapFrame mapFrame, ReferenceLayoutElementPlan item)
        {
            Exception frameFailure = null;
            if (!String.IsNullOrEmpty(item.NativePayload))
            {
                try
                {
                    object loaded = ArcObjectPayload.Read(item.NativeClassId, item.NativePayload);
                    IElement element = loaded as IElement;
                    if (element == null)
                        throw new ArgumentException("原生载荷未恢复为 IElement。");
                    IMapSurroundFrame surroundFrame = element as IMapSurroundFrame;
                    if (surroundFrame != null)
                        ReattachMapSurround(document, mapFrame, surroundFrame, item);
                    return element;
                }
                catch (Exception ex)
                {
                    frameFailure = ex;
                }
            }
            if (!String.IsNullOrEmpty(item.NativeSurroundPayload))
            {
                object loaded = ArcObjectPayload.Read(
                    item.NativeSurroundClassId, item.NativeSurroundPayload);
                IMapSurround surround = loaded as IMapSurround;
                if (surround == null)
                    throw new ArgumentException("地图环绕元素载荷未恢复为 IMapSurround。");
                UID uid = new UIDClass();
                uid.Value = item.NativeSurroundClassId;
                IMapSurroundFrame surroundFrame = mapFrame.CreateSurroundFrame(uid, null);
                if (surroundFrame == null)
                    throw new InvalidOperationException("无法为当前地图创建参考地图环绕框。");
                surroundFrame.MapSurround = surround;
                ReattachMapSurround(document, mapFrame, surroundFrame, item);
                return (IElement)surroundFrame;
            }
            if (frameFailure != null)
                throw new InvalidOperationException("原生布局框及地图环绕载荷均无法恢复。", frameFailure);
            throw new ArgumentException("参考布局元素没有可用原生载荷。");
        }

        private static void ReattachMapSurround(IMxDocument document, IMapFrame mapFrame,
            IMapSurroundFrame surroundFrame, ReferenceLayoutElementPlan item)
        {
            surroundFrame.MapFrame = mapFrame;
            IMapSurround surround = surroundFrame.MapSurround;
            if (surround == null)
                throw new InvalidOperationException("参考地图环绕框内没有可用的地图环绕对象。");
            if (document.FocusMap != null)
                surround.Map = document.FocusMap;
            if (!String.IsNullOrEmpty(item.MapSurroundName))
                surround.Name = item.MapSurroundName;
        }

        private static bool PrepareNativeLegendFrame(IElement element)
        {
            IMapSurroundFrame surroundFrame = element as IMapSurroundFrame;
            if (surroundFrame == null || surroundFrame.MapSurround == null)
                return false;
            ILegend3 legend = surroundFrame.MapSurround as ILegend3;
            if (legend == null)
                return false;
            try
            {
                // Keep the reference frame exactly sized. AutoFit must stay off:
                // when surrounding layers are re-rendered, ArcMap otherwise
                // silently shrinks the last surviving legend's frame.
                legend.FixedFrame = true;
                if (legend.SupportsAutoColumns)
                    legend.AutoColumns = true;
                legend.AutoFit = false;
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("legend-fixed-frame", ex);
                return false;
            }
        }

        private static bool BoundsMatch(IEnvelope actual, ReferenceLayoutElementPlan item)
        {
            return actual != null &&
                Math.Abs(actual.XMin - item.XMin) <= LayoutTolerance &&
                Math.Abs(actual.YMin - item.YMin) <= LayoutTolerance &&
                Math.Abs(actual.XMax - item.XMax) <= LayoutTolerance &&
                Math.Abs(actual.YMax - item.YMax) <= LayoutTolerance;
        }

        private static void ApplyElementGeometry(IElement element,
            ReferenceLayoutElementPlan item)
        {
            if (!item.HasBounds)
                return;
            if (String.Equals(item.GeometryKind, "point", StringComparison.Ordinal))
            {
                IPoint point = new PointClass();
                point.PutCoords(item.XMin, item.YMin);
                element.Geometry = point;
            }
            else
            {
                IEnvelope envelope = new EnvelopeClass();
                envelope.PutCoords(item.XMin, item.YMin, item.XMax, item.YMax);
                element.Geometry = envelope;
            }
        }

        private static void TagReplicaElement(IElement element,
            ReferenceLayoutElementPlan item)
        {
            IElementProperties properties = element as IElementProperties;
            if (properties != null && !String.IsNullOrEmpty(item.Name))
                properties.Name = item.Name;
            IElementProperties2 properties2 = element as IElementProperties2;
            if (properties2 == null)
                throw new NotSupportedException("布局元素不支持 CustomProperty，无法保证重复执行不产生副本。");
            properties2.CustomProperty = ReplicaElementMarker + "|" +
                item.Index.ToString(CultureInfo.InvariantCulture);
            properties2.AutoTransform = false;
        }

        private static int EnforceReplicaGeometry(IGraphicsContainer container,
            ReferenceLayoutApplyPlan plan)
        {
            List<IElement> matches = new List<IElement>();
            container.Reset();
            IElement element;
            while ((element = container.Next()) != null)
            {
                IElementProperties2 properties = element as IElementProperties2;
                if (properties == null)
                    continue;
                string marker;
                try
                {
                    marker = Convert.ToString(properties.CustomProperty,
                        CultureInfo.InvariantCulture);
                }
                catch { continue; }
                if (marker != null &&
                    marker.StartsWith(ReplicaElementMarker + "|", StringComparison.Ordinal))
                    matches.Add(element);
            }

            int enforced = 0;
            foreach (IElement match in matches)
            {
                IElementProperties2 properties = match as IElementProperties2;
                if (properties == null)
                    continue;
                string marker = Convert.ToString(properties.CustomProperty,
                    CultureInfo.InvariantCulture);
                string rawIndex = marker.Substring(ReplicaElementMarker.Length + 1);
                int index;
                if (!int.TryParse(rawIndex, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out index))
                    continue;
                ReferenceLayoutElementPlan item = plan.Elements.Find(
                    delegate(ReferenceLayoutElementPlan candidate)
                    {
                        return candidate.Index == index;
                    });
                if (item == null || !item.HasBounds)
                    continue;
                IMapSurroundFrame surroundFrame = match as IMapSurroundFrame;
                if (surroundFrame != null && surroundFrame.MapSurround is ILegend3)
                {
                    ILegend3 legend = (ILegend3)surroundFrame.MapSurround;
                    try { legend.FixedFrame = true; legend.AutoFit = false; }
                    catch { }
                }
                ApplyElementGeometry(match, item);
                container.UpdateElement(match);
                TagReplicaElement(match, item);
                enforced++;
            }
            return enforced;
        }

        private static void MarkStep(ReferenceStyleApplyStep step, string status,
            string actualValue, string reason)
        {
            step.Status = status;
            step.ActualValue = actualValue ?? "";
            if (!String.IsNullOrEmpty(reason))
                step.Reason = reason;
        }

        private static int NormalizeReferenceZOrder(IGraphicsContainer container,
            ReferenceLayoutApplyPlan plan)
        {
            List<ReferenceLayoutElementPlan> expected = new List<ReferenceLayoutElementPlan>();
            foreach (ReferenceLayoutElementPlan item in plan.Elements)
                if (plan.Steps[item.StepIndex].Status == "applied")
                    expected.Add(item);
            if (expected.Count == 0)
                return 0;

            List<IElement> current = new List<IElement>();
            List<ReferenceLayoutElementStyle> currentStyles = new List<ReferenceLayoutElementStyle>();
            container.Reset();
            IElement element;
            while ((element = container.Next()) != null)
            {
                current.Add(element);
                currentStyles.Add(MxdStyleReader.ReadCurrentLayoutElement(element));
            }
            HashSet<IElement> used = new HashSet<IElement>();
            List<IElement> ordered = new List<IElement>();
            foreach (ReferenceLayoutElementPlan wanted in expected)
            {
                IElement match = null;
                for (int index = 0; index < current.Count; index++)
                {
                    if (used.Contains(current[index]))
                        continue;
                    ReferenceLayoutElementStyle style = currentStyles[index];
                    if (!String.Equals(style.ElementType, wanted.ElementType, StringComparison.Ordinal) ||
                        !String.Equals(style.Name ?? "", wanted.Name ?? "", StringComparison.Ordinal))
                        continue;
                    if (!String.IsNullOrEmpty(wanted.MapSurroundKind) &&
                        !String.Equals(style.MapSurroundKind, wanted.MapSurroundKind, StringComparison.OrdinalIgnoreCase))
                        continue;
                    match = current[index];
                    break;
                }
                if (match == null)
                    return 0;
                used.Add(match);
                ordered.Add(match);
            }

            // AddElement(..., 0) inserts at the beginning of the Reset/Next
            // sequence. Reinsert in reverse reference order to reproduce it.
            for (int index = ordered.Count - 1; index >= 0; index--)
            {
                container.DeleteElement(ordered[index]);
                container.AddElement(ordered[index], 0);
            }
            return ordered.Count;
        }

        private static object BuildLayoutApplyResult(ReferenceLayoutApplyPlan plan,
            int removed, List<Dictionary<string, object>> removedElements, bool cacheHit)
        {
            int applied = 0;
            int verified = 0;
            int failed = 0;
            int unsupported = 0;
            int deduplicated = 0;
            List<object> items = new List<object>();
            foreach (ReferenceStyleApplyStep step in plan.Steps)
            {
                if (step.Status == "pending")
                {
                    step.Status = "unsupported";
                    if (String.IsNullOrEmpty(step.Reason))
                        step.Reason = "该项未被应用，不能视为已完成。";
                }
                if (step.Status == "applied") applied++;
                else if (step.Status == "verified") verified++;
                else if (step.Status == "failed") failed++;
                else if (step.Status == "deduplicated") deduplicated++;
                else unsupported++;
                items.Add(step.ToDictionary());
            }
            return new Dictionary<string, object>
            {
                { "reference_path", plan.ReferencePath },
                { "reference_cache_hit", cacheHit },
                { "reference_cache", ReferenceSnapshotCache.Stats() },
                { "layout_element_count", plan.Elements.Count },
                { "replaced_previous_elements", removed },
                { "replaced_element_details", removedElements },
                { "deduplicate_overlaps", plan.DeduplicateOverlaps },
                { "deduplicated", deduplicated },
                { "layout_overlaps", plan.OverlapReport.ToDictionary() },
                { "expected_remaining_collision_count", plan.OverlapReport.RemainingCollisions.Count },
                { "final_geometry_enforced", plan.EnforcedGeometryCount },
                { "z_order_normalized", plan.ZOrderNormalizedCount },
                { "z_order_error", plan.ZOrderError ?? "" },
                { "applied", applied },
                { "verified", verified },
                { "failed", failed },
                { "unsupported", unsupported },
                { "items", items },
                { "current_document_modified", true },
                { "current_document_saved", false },
                { "reference_document_modified", false },
                { "source_data_modified", false },
                { "note", "保留当前主图框并恢复参考边界/比例；默认跳过同名高重叠的最下层重复地图环绕元素，保留最上层可见实例，其余元素按原生载荷逐个恢复。页面不一致时不写绝对坐标；完整刷新前后会重设参考边界，但 ArcMap 原生图例仍可能按内容自适应，边界差异由回读报告如实列出。failed/unsupported 不得写成完成。" }
            };
        }
    }
}
