using System;
using System.Collections.Generic;
using System.Globalization;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.DataSourcesRaster;
using ESRI.ArcGIS.Display;
using ESRI.ArcGIS.Geodatabase;
using ESRI.ArcGIS.Geometry;

namespace ArcMapAI
{
    // Applies one read-only reference layer style to the CURRENT document.
    // The reference MXD is never opened for writing here; only the style
    // object returned by inspect_mxd_style is consumed.
    internal sealed partial class MapToolExecutor
    {
        private static object GetLayerStyle(IMxDocument document, string layerId)
        {
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            Dictionary<string, object> style = MxdStyleReader.InspectCurrentLayerStyle(layer);
            if (style == null)
                throw new InvalidOperationException("无法读取图层样式: " + layerId);
            style["layer"] = layer.Name;
            style["note"] = "本结果是当前文档内存中的真实样式；unsupported 项表示本版无法解析，不得视为已复刻。";
            return style;
        }

        private object ApplyReferenceLayerStyle(IMxDocument document, IDictionary<string, object> args)
        {
            ReferenceStyleApplyPlan plan = ReferenceStyleApplyPlan.Parse(args);
            ILayer layer = FindLayer(document.FocusMap, plan.TargetLayer).Layer;
            IRasterLayer rasterLayer = layer as IRasterLayer;
            if (plan.RendererType == "raster")
            {
                if (rasterLayer == null || rasterLayer.Raster == null)
                {
                    foreach (ReferenceStyleApplyStep step in plan.Steps)
                    {
                        if (step.Status != "pending")
                            continue;
                        step.Status = "unsupported";
                        step.Reason = "参考是栅格 renderer，但当前图层不是可渲染的栅格图层；保持原显示不变。";
                    }
                    return BuildApplyResult(plan, layer, false);
                }
                return ApplyReferenceRasterLayerStyle(document, layer, rasterLayer, plan);
            }
            IFeatureLayer featureLayer = layer as IFeatureLayer;
            IGeoFeatureLayer geoLayer = layer as IGeoFeatureLayer;
            if (featureLayer == null || geoLayer == null || featureLayer.FeatureClass == null)
            {
                // A raster reference must be reported as an unsupported item,
                // not rejected with an exception that hides the itemized plan.
                foreach (ReferenceStyleApplyStep step in plan.Steps)
                {
                    if (step.Status != "pending")
                        continue;
                    step.Status = "unsupported";
                    step.Reason = "当前图层不是可写入样式的矢量图层（如栅格）；本版保留原显示不变。";
                }
                return BuildApplyResult(plan, layer, false);
            }

            bool rendererApplied = false;
            bool rendererBlockedAsUnsupported = false;
            string rendererDetail = "";
            int symbolIndex = 0;
            foreach (ReferenceStyleApplyStep step in plan.Steps)
            {
                try
                {
                    switch (step.Category)
                    {
                        case "visibility":
                            layer.Visible = plan.Visible;
                            MarkApplied(step, "visible=" + layer.Visible, "");
                            break;
                        case "transparency":
                            ILayerEffects effects = layer as ILayerEffects;
                            if (effects == null || !effects.SupportsTransparency)
                                throw new NotSupportedException("当前图层不支持透明度设置。");
                            effects.Transparency = (short)plan.Transparency;
                            MarkApplied(step, "transparency=" + effects.Transparency, "");
                            break;
                        case "renderer":
                            if (step.Status != "pending")
                                break;
                            string unsupportedReason;
                            rendererDetail = BuildReferenceRenderer(featureLayer, geoLayer, plan, out unsupportedReason);
                            if (unsupportedReason != null)
                            {
                                step.Status = "unsupported";
                                step.Reason = unsupportedReason;
                                rendererBlockedAsUnsupported = true;
                            }
                            else
                            {
                                rendererApplied = true;
                                MarkApplied(step, rendererDetail, "");
                            }
                            break;
                        case "symbol":
                            if (step.Status == "unsupported")
                            {
                                symbolIndex++;
                                break;
                            }
                            if (!rendererApplied)
                            {
                                step.Status = rendererBlockedAsUnsupported ? "unsupported" : "failed";
                                step.Reason = rendererBlockedAsUnsupported
                                    ? "renderer 标记为 unsupported，本符号未写入。"
                                    : "renderer 未成功应用，本符号未写入。";
                            }
                            else
                            {
                                ReferenceStyleSymbolPlan symbol = symbolIndex < plan.Symbols.Count
                                    ? plan.Symbols[symbolIndex] : null;
                                MarkApplied(step,
                                    symbol == null ? "" : "color=" + symbol.Color +
                                        (String.IsNullOrEmpty(symbol.NativePayload) ? "" : "；native_payload"),
                                    "");
                            }
                            symbolIndex++;
                            break;
                        case "label":
                            if (step.Status != "pending")
                                break;
                            MarkApplied(step, ApplyReferenceLabel(featureLayer, geoLayer, plan, step), "");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    step.Status = "failed";
                    step.Reason = ex.Message;
                    if (step.Category == "renderer")
                        AppLog.Error("apply-reference-style-renderer", ex);
                }
            }

            if (plan.Refresh)
                RefreshDocument(document);
            return BuildApplyResult(plan, layer, rendererApplied);
        }

        private static object BuildApplyResult(ReferenceStyleApplyPlan plan, ILayer layer,
            bool rendererApplied)
        {
            int applied = 0;
            int failed = 0;
            int unsupported = 0;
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
                else if (step.Status == "failed") failed++;
                else unsupported++;
                items.Add(step.ToDictionary());
            }
            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "reference_layer", plan.ReferenceLayerName },
                { "renderer_applied", rendererApplied },
                { "deferred_refresh", !plan.Refresh },
                { "applied", applied },
                { "failed", failed },
                { "unsupported", unsupported },
                { "items", items },
                { "source_data_modified", false },
                { "reference_document_modified", false },
                { "note", "failed/unsupported 项不得在复刻汇报中写成已完成；当前 MXD 显示已更改但未保存。" }
            };
        }

        private static void MarkApplied(ReferenceStyleApplyStep step, string actualValue, string reason)
        {
            step.Status = "applied";
            step.ActualValue = actualValue ?? "";
            if (!String.IsNullOrEmpty(reason))
                step.Reason = reason;
        }

        // Raster layers only accept visibility, transparency and the stretch
        // colour-ramp renderer. Labels and vector symbols do not apply and are
        // reported as unsupported instead of being silently dropped.
        private object ApplyReferenceRasterLayerStyle(IMxDocument document, ILayer layer,
            IRasterLayer rasterLayer, ReferenceStyleApplyPlan plan)
        {
            bool rendererApplied = false;
            foreach (ReferenceStyleApplyStep step in plan.Steps)
            {
                try
                {
                    switch (step.Category)
                    {
                        case "visibility":
                            layer.Visible = plan.Visible;
                            MarkApplied(step, "visible=" + layer.Visible, "");
                            break;
                        case "transparency":
                            ILayerEffects effects = layer as ILayerEffects;
                            if (effects == null || !effects.SupportsTransparency)
                                throw new NotSupportedException("当前栅格图层不支持透明度设置。");
                            effects.Transparency = (short)plan.Transparency;
                            MarkApplied(step, "transparency=" + effects.Transparency, "");
                            break;
                        case "renderer":
                            if (step.Status != "pending")
                                break;
                            string unsupportedReason;
                            string detail = BuildReferenceRasterRenderer(rasterLayer, plan,
                                out unsupportedReason);
                            if (unsupportedReason != null)
                            {
                                step.Status = "unsupported";
                                step.Reason = unsupportedReason;
                            }
                            else
                            {
                                rendererApplied = true;
                                MarkApplied(step, detail, "");
                            }
                            break;
                        default:
                            if (step.Status == "pending")
                            {
                                step.Status = "unsupported";
                                step.Reason = "栅格图层不适用该类别（" + step.Category +
                                    "），保持原显示不变。";
                            }
                            break;
                    }
                }
                catch (Exception ex)
                {
                    step.Status = "failed";
                    step.Reason = ex.Message;
                    if (step.Category == "renderer")
                        AppLog.Error("apply-reference-raster-renderer", ex);
                }
            }

            if (plan.Refresh)
                RefreshDocument(document);
            return BuildApplyResult(plan, layer, rendererApplied);
        }

        private static string BuildReferenceRasterRenderer(IRasterLayer rasterLayer,
            ReferenceStyleApplyPlan plan, out string unsupportedReason)
        {
            unsupportedReason = null;
            if (String.Equals(plan.RasterRendererKind, "classify-color-ramp", StringComparison.Ordinal))
                return BuildReferenceClassifyRenderer(rasterLayer, plan, out unsupportedReason);
            if (plan.ColorRampColors.Count < 2)
            {
                unsupportedReason = "参考色带可解析颜色不足 2 个，不猜测色带。";
                return "";
            }
            IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;
            if (bands != null && plan.BandIndex >= bands.Count)
            {
                unsupportedReason = "当前栅格只有 " + bands.Count + " 个波段，参考 band_index=" +
                    plan.BandIndex + " 超出范围；未修改 renderer。";
                return "";
            }
            esriRasterStretchTypesEnum stretchType;
            try
            {
                stretchType = (esriRasterStretchTypesEnum)Enum.Parse(
                    typeof(esriRasterStretchTypesEnum), plan.StretchType, true);
            }
            catch
            {
                unsupportedReason = "参考 stretch_type 无法解析: " + plan.StretchType +
                    "；未修改 renderer。";
                return "";
            }

            IRasterStretchColorRampRenderer stretchRenderer =
                new RasterStretchColorRampRendererClass();
            IRasterRenderer renderer = (IRasterRenderer)stretchRenderer;
            renderer.Raster = rasterLayer.Raster;
            renderer.Update();
            stretchRenderer.BandIndex = plan.BandIndex;
            stretchRenderer.ColorRamp = BuildColorRamp(plan.ColorRampColors, 255);
            IRasterStretch stretch = (IRasterStretch)renderer;
            stretch.StretchType = stretchType;
            if (plan.HasInvert)
                stretch.Invert = plan.Invert;
            if (plan.HasStandardDeviations &&
                stretchType == esriRasterStretchTypesEnum.esriRasterStretch_StandardDeviations)
                stretch.StandardDeviationsParam = plan.StandardDeviations;
            rasterLayer.Renderer = renderer;
            return "stretch-color-ramp；band_index=" + plan.BandIndex +
                "；stretch_type=" + plan.StretchType +
                "；colors=" + String.Join(",", plan.ColorRampColors.ToArray());
        }

        // Rebuilds a classified raster renderer from the reference breaks,
        // colours and labels, then reads it back. A mismatch is reported as
        // unsupported instead of being claimed as replicated.
        private static string BuildReferenceClassifyRenderer(IRasterLayer rasterLayer,
            ReferenceStyleApplyPlan plan, out string unsupportedReason)
        {
            unsupportedReason = null;
            if (plan.ClassBreaks.Count < 2 || plan.ClassColors.Count != plan.ClassBreaks.Count)
            {
                unsupportedReason = "参考分级断点或颜色数量不足，不猜测 renderer。";
                return "";
            }
            IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;
            if (bands != null && bands.Count > 1 && plan.BandIndex > 0)
            {
                unsupportedReason = "classify-color-ramp renderer 只使用第一个波段；参考 band_index=" +
                    plan.BandIndex + " 无法写入。";
                return "";
            }

            RasterClassifyColorRampRendererClass classifyClass = new RasterClassifyColorRampRendererClass();
            IRasterClassifyColorRampRenderer classify = (IRasterClassifyColorRampRenderer)classifyClass;
            IRasterRenderer renderer = (IRasterRenderer)classifyClass;
            renderer.Raster = rasterLayer.Raster;
            classify.ClassCount = plan.ClassBreaks.Count;
            renderer.Update();
            for (int index = 0; index < plan.ClassBreaks.Count; index++)
            {
                classify.set_Break(index, plan.ClassBreaks[index]);
                classify.set_Symbol(index, CreateRasterClassSymbol(plan.ClassColors[index]));
                if (index < plan.ClassLabels.Count && plan.ClassLabels[index].Length > 0)
                    classify.set_Label(index, plan.ClassLabels[index]);
            }
            if (plan.HasSortClassesAscending)
                classify.SortClassesAscending = plan.SortClassesAscending;
            rasterLayer.Renderer = renderer;

            // The renderer regenerates labels from its breaks; writing the closing
            // boundary keeps the last legend row ending at the raster maximum.
            try
            {
                IRasterBandCollection bandCollection = rasterLayer.Raster as IRasterBandCollection;
                if (bandCollection != null && bandCollection.Count > 0)
                {
                    IRasterBand band = bandCollection.Item(0);
                    IRasterStatistics statistics = band == null ? null : band.Statistics;
                    IRasterClassifyColorRampRenderer attached =
                        rasterLayer.Renderer as IRasterClassifyColorRampRenderer;
                    if (statistics != null && statistics.IsValid && attached != null)
                        attached.set_Break(plan.ClassBreaks.Count, statistics.Maximum);
                }
            }
            catch { }

            IRasterClassifyColorRampRenderer applied = rasterLayer.Renderer as IRasterClassifyColorRampRenderer;
            if (applied == null)
            {
                unsupportedReason = "写入后回读 renderer 不是 classify-color-ramp，不能声称已复刻。";
                return "";
            }
            int appliedCount = applied.ClassCount;
            if (appliedCount != plan.ClassBreaks.Count)
            {
                unsupportedReason = "写入后回读分级数为 " + appliedCount + "，参考为 " +
                    plan.ClassBreaks.Count + "。";
                return "";
            }
            for (int index = 0; index < appliedCount; index++)
            {
                double actualBreak = applied.get_Break(index);
                if (Math.Abs(actualBreak - plan.ClassBreaks[index]) > 1e-6)
                {
                    unsupportedReason = "写入后回读第 " + index + " 级断点为 " +
                        actualBreak.ToString("R", CultureInfo.InvariantCulture) + "，参考为 " +
                        plan.ClassBreaks[index].ToString("R", CultureInfo.InvariantCulture) + "。";
                    return "";
                }
                string diagnostic;
                string actualColor = RasterSymbolColor.Read(applied.get_Symbol(index), out diagnostic);
                if (!String.Equals(actualColor, plan.ClassColors[index], StringComparison.OrdinalIgnoreCase))
                {
                    unsupportedReason = "写入后回读第 " + index + " 级颜色为 " + actualColor +
                        "，参考为 " + plan.ClassColors[index] + "。" + diagnostic;
                    return "";
                }
            }
            return "classify-color-ramp；class_count=" + appliedCount +
                "；colors=" + String.Join(",", plan.ClassColors.ToArray());
        }

        private static string BuildReferenceRenderer(IFeatureLayer featureLayer,
            IGeoFeatureLayer geoLayer, ReferenceStyleApplyPlan plan, out string unsupportedReason)
        {
            unsupportedReason = null;
            esriGeometryType shapeType = featureLayer.FeatureClass.ShapeType;
            List<ReferenceStyleSymbolPlan> usable = new List<ReferenceStyleSymbolPlan>();
            foreach (ReferenceStyleSymbolPlan symbol in plan.Symbols)
            {
                if (!String.IsNullOrEmpty(symbol.Color) ||
                    !String.IsNullOrEmpty(symbol.NativePayload))
                    usable.Add(symbol);
            }

            if (plan.RendererType == "simple")
            {
                if (usable.Count == 0)
                {
                    unsupportedReason = "参考简单符号没有可解析的颜色，当前 renderer 保持不变。";
                    return "";
                }
                ISimpleRenderer renderer = new SimpleRendererClass();
                string detail;
                renderer.Symbol = CreateReferenceSymbol(shapeType, usable[0], out detail);
                geoLayer.Renderer = (IFeatureRenderer)renderer;
                return "simple；" + detail;
            }

            if (String.IsNullOrEmpty(plan.RendererField))
            {
                unsupportedReason = "参考 renderer 未提供分类/分级字段，不猜测字段。";
                return "";
            }
            int fieldIndex = featureLayer.FeatureClass.Fields.FindField(plan.RendererField);
            if (fieldIndex < 0)
            {
                unsupportedReason = "当前图层不存在参考字段 " + plan.RendererField +
                    "；请用 get_layer_fields 核对后调整，未修改 renderer。";
                return "";
            }
            string fieldName = featureLayer.FeatureClass.Fields.get_Field(fieldIndex).Name;

            if (plan.RendererType == "unique-values")
            {
                if (usable.Count == 0)
                {
                    unsupportedReason = "参考唯一值 renderer 没有可解析的颜色，当前 renderer 保持不变。";
                    return "";
                }
                IUniqueValueRenderer renderer = new UniqueValueRendererClass();
                renderer.FieldCount = 1;
                renderer.set_Field(0, fieldName);
                int count = 0;
                foreach (ReferenceStyleSymbolPlan symbol in usable)
                {
                    if (String.IsNullOrEmpty(symbol.Value))
                        continue;
                    string detail;
                    ISymbol built = CreateReferenceSymbol(shapeType, symbol, out detail);
                    renderer.AddValue(symbol.Value, "", built);
                    renderer.set_Label(symbol.Value,
                        String.IsNullOrEmpty(symbol.Label) ? symbol.Value : symbol.Label);
                    count++;
                }
                if (count == 0)
                {
                    unsupportedReason = "参考唯一值没有可用的分类值，当前 renderer 保持不变。";
                    return "";
                }
                string defaultDetail;
                renderer.DefaultSymbol = CreateReferenceSymbol(shapeType,
                    new ReferenceStyleSymbolPlan { Color = "#D9D9D9" }, out defaultDetail);
                renderer.UseDefaultSymbol = true;
                geoLayer.Renderer = (IFeatureRenderer)renderer;
                return "unique-values；field=" + fieldName + "；categories=" + count;
            }

            if (plan.RendererType == "class-breaks")
            {
                List<ReferenceStyleSymbolPlan> breaks = new List<ReferenceStyleSymbolPlan>();
                foreach (ReferenceStyleSymbolPlan symbol in usable)
                {
                    if (symbol.HasBreakValue)
                        breaks.Add(symbol);
                }
                if (breaks.Count == 0)
                {
                    unsupportedReason = "参考分级 renderer 未提供断点数值，当前 renderer 保持不变。";
                    return "";
                }
                IClassBreaksRenderer renderer = new ClassBreaksRendererClass();
                renderer.Field = fieldName;
                renderer.BreakCount = breaks.Count;
                if (plan.HasMinimumBreak)
                    renderer.MinimumBreak = plan.MinimumBreak;
                for (int index = 0; index < breaks.Count; index++)
                {
                    string detail;
                    renderer.set_Break(index, breaks[index].BreakValue);
                    renderer.set_Symbol(index,
                        CreateReferenceSymbol(shapeType, breaks[index], out detail));
                    renderer.set_Label(index, String.IsNullOrEmpty(breaks[index].Label)
                        ? breaks[index].BreakValue.ToString(CultureInfo.InvariantCulture)
                        : breaks[index].Label);
                }
                geoLayer.Renderer = (IFeatureRenderer)renderer;
                return "class-breaks；field=" + fieldName + "；classes=" + breaks.Count;
            }

            unsupportedReason = "未支持的 renderer 类型: " + plan.RendererType;
            return "";
        }

        private static ISymbol CreateReferenceSymbol(esriGeometryType shapeType,
            ReferenceStyleSymbolPlan plan, out string detail)
        {
            if (!String.IsNullOrEmpty(plan.NativePayload))
            {
                try
                {
                    object loaded = ArcObjectPayload.Read(plan.NativeClassId, plan.NativePayload);
                    if (shapeType == esriGeometryType.esriGeometryPoint ||
                        shapeType == esriGeometryType.esriGeometryMultipoint)
                    {
                        if (!(loaded is IMarkerSymbol))
                            throw new ArgumentException("参考点符号载荷与目标几何类型不匹配。");
                    }
                    else if (shapeType == esriGeometryType.esriGeometryPolyline)
                    {
                        if (!(loaded is ILineSymbol))
                            throw new ArgumentException("参考线符号载荷与目标几何类型不匹配。");
                    }
                    else if (shapeType == esriGeometryType.esriGeometryPolygon)
                    {
                        if (!(loaded is IFillSymbol))
                            throw new ArgumentException("参考面符号载荷与目标几何类型不匹配。");
                    }
                    ISymbol native = loaded as ISymbol;
                    if (native == null)
                        throw new ArgumentException("载荷未恢复为 ArcObjects ISymbol。");
                    detail = "native_symbol=" + ArcObjectPayload.SymbolFamily(native);
                    return native;
                }
                catch (Exception ex)
                {
                    throw new ArgumentException("原生参考符号恢复失败；未替换为近似符号。" +
                        ex.GetBaseException().Message, ex);
                }
            }
            IColor primary = ParseColor(String.IsNullOrEmpty(plan.Color) ? "#4E79A7" : plan.Color);
            double lineWidth = Clamp(plan.HasOutlineWidth ? plan.OutlineWidth : 0.4, 0.1, 20.0);
            double size = Clamp(plan.HasSize ? plan.Size : 1.0, 0.1, 50.0);
            string outlineColor = String.IsNullOrEmpty(plan.OutlineColor)
                ? (plan.Color ?? "") : plan.OutlineColor;
            IColor outline = ParseColor(String.IsNullOrEmpty(outlineColor) ? "#6E6E6E" : outlineColor);
            detail = "symbol_color=" + (plan.Color ?? "") + "；size=" +
                size.ToString(CultureInfo.InvariantCulture);

            if (shapeType == esriGeometryType.esriGeometryPoint ||
                shapeType == esriGeometryType.esriGeometryMultipoint)
            {
                ISimpleMarkerSymbol marker = new SimpleMarkerSymbolClass();
                marker.Style = esriSimpleMarkerStyle.esriSMSCircle;
                marker.Color = primary;
                marker.Size = Clamp(size, 2.0, 50.0);
                return (ISymbol)marker;
            }
            if (shapeType == esriGeometryType.esriGeometryPolyline)
            {
                ISimpleLineSymbol line = new SimpleLineSymbolClass();
                line.Style = esriSimpleLineStyle.esriSLSSolid;
                line.Color = primary;
                line.Width = size;
                return (ISymbol)line;
            }
            if (shapeType == esriGeometryType.esriGeometryPolygon)
            {
                ISimpleFillSymbol fill = new SimpleFillSymbolClass();
                fill.Style = esriSimpleFillStyle.esriSFSSolid;
                fill.Color = primary;
                ISimpleLineSymbol border = new SimpleLineSymbolClass();
                border.Style = esriSimpleLineStyle.esriSLSSolid;
                border.Color = outline;
                border.Width = lineWidth;
                fill.Outline = border;
                return (ISymbol)fill;
            }
            throw new NotSupportedException("暂不支持该几何类型的参考符号: " + shapeType);
        }

        private static double Clamp(double value, double minimum, double maximum)
        {
            if (value < minimum) return minimum;
            if (value > maximum) return maximum;
            return value;
        }

        private static string ApplyReferenceLabel(IFeatureLayer featureLayer,
            IGeoFeatureLayer geoLayer, ReferenceStyleApplyPlan plan, ReferenceStyleApplyStep step)
        {
            if (plan.Labels.Count == 0)
                return "no-label";
            ReferenceStyleLabelPlan label = plan.Labels[0];
            // A disabled reference label class still carries expression/size/color.
            // Rebuild it when the reference data is usable, then match the
            // enabled flag; otherwise only the display flag can be trusted.
            if (String.IsNullOrEmpty(label.Field))
            {
                geoLayer.DisplayAnnotation = label.Enabled;
                step.Status = "unsupported";
                step.Reason = "参考标注无法解析出字段名，未重建标注类，仅同步显示开关。";
                return "labels_visible=" + label.Enabled;
            }
            // Validate the reference field against the real feature class, but
            // keep the reference spelling in the expression. ArcMap field
            // lookup is case-insensitive, and preserving "[Name]" vs "[NAME]"
            // matters for an exact style comparison.
            string fieldName = label.Field.Trim();
            int fieldIndex = featureLayer.FeatureClass.Fields.FindField(fieldName);
            if (fieldIndex < 0)
            {
                geoLayer.DisplayAnnotation = label.Enabled;
                step.Status = "unsupported";
                step.Reason = "当前图层不存在参考字段 " + label.Field + "，未重建标注类，仅同步显示开关。";
                return "labels_visible=" + label.Enabled;
            }
            if (fieldName.IndexOf('[') >= 0 || fieldName.IndexOf(']') >= 0)
            {
                step.Status = "unsupported";
                step.Reason = "字段名包含方括号，无法安全生成标注表达式。";
                return "";
            }
            if (label.FontSize < 4 || label.FontSize > 72)
            {
                step.Status = "unsupported";
                step.Reason = "参考字号 " + label.FontSize.ToString(CultureInfo.InvariantCulture) +
                    " 超出插件支持范围 4-72，未修改标注。";
                return "";
            }
            string color = label.Color;
            bool colorFallback = String.IsNullOrEmpty(color);
            if (colorFallback)
                color = "#333333";

            IAnnotateLayerPropertiesCollection annotations = geoLayer.AnnotationProperties;
            if (!String.IsNullOrEmpty(label.NativePayload))
            {
                object loaded = ArcObjectPayload.Read(label.NativeClassId, label.NativePayload);
                IAnnotateLayerProperties nativeProperties = loaded as IAnnotateLayerProperties;
                ILabelEngineLayerProperties nativeEngine = loaded as ILabelEngineLayerProperties;
                if (nativeProperties == null || nativeEngine == null)
                    throw new ArgumentException("参考标注载荷未恢复为标准标注引擎属性。");
                nativeProperties.WhereClause = label.WhereClause ?? "";
                nativeProperties.Class = String.IsNullOrEmpty(label.ClassName)
                    ? "Default" : label.ClassName;
                nativeProperties.FeatureLayer = featureLayer;
                if (nativeProperties.WhereClause.Length > 0)
                {
                    IQueryFilter nativeValidation = new QueryFilterClass();
                    nativeValidation.WhereClause = nativeProperties.WhereClause;
                    featureLayer.FeatureClass.FeatureCount(nativeValidation);
                }
                nativeProperties.DisplayAnnotation = label.Enabled;
                // Clear only after the native object and its SQL filter have
                // been validated; a failed load must not erase existing labels.
                annotations.Clear();
                annotations.Add(nativeProperties);
                geoLayer.DisplayAnnotation = label.Enabled;
                return "native_label；field=" + label.Field + "；font_size=" +
                    nativeEngine.Symbol.Size.ToString(CultureInfo.InvariantCulture) +
                    "；where_clause=" + nativeProperties.WhereClause +
                    "；labels_visible=" + label.Enabled;
            }
            ILabelEngineLayerProperties engine = new LabelEngineLayerPropertiesClass();
            engine.Expression = "[" + fieldName + "]";
            ITextSymbol textSymbol = new TextSymbolClass();
            textSymbol.Size = label.FontSize;
            textSymbol.Color = ParseColor(color);
            engine.Symbol = textSymbol;
            IAnnotateLayerProperties properties = (IAnnotateLayerProperties)engine;
            // Restore the reference filter, never a residual filter on the current layer.
            properties.WhereClause = label.WhereClause ?? "";
            if (properties.WhereClause.Length > 0)
            {
                IQueryFilter validation = new QueryFilterClass();
                validation.WhereClause = properties.WhereClause;
                featureLayer.FeatureClass.FeatureCount(validation);
            }
            properties.Class = String.IsNullOrEmpty(label.ClassName) ? "Default" : label.ClassName;
            annotations.Clear();
            annotations.Add(properties);
            geoLayer.DisplayAnnotation = label.Enabled;
            if (colorFallback)
                step.Reason = "参考标注颜色为空，已使用插件默认色 #333333；该颜色非高保真。";
            return "field=" + fieldName + "；font_size=" +
                label.FontSize.ToString(CultureInfo.InvariantCulture) + "；color=" + color +
                "；where_clause=" + properties.WhereClause + "；labels_visible=" + label.Enabled;
        }
    }
}
