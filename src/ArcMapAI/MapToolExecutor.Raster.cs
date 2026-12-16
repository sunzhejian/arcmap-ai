using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Path = System.IO.Path;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.DataSourcesGDB;
using ESRI.ArcGIS.DataSourcesRaster;
using ESRI.ArcGIS.Display;
using ESRI.ArcGIS.esriSystem;
using ESRI.ArcGIS.Geodatabase;
using ESRI.ArcGIS.Geometry;

namespace ArcMapAI
{
    // Raster tools: read-only raster facts, classified colour ramp renderer,
    // layer ordering, raster loading (including ESRI Grid directories) and the
    // Contour / HillShade geoprocessing tools.
    internal sealed partial class MapToolExecutor
    {
        private static IRasterLayer RequireRasterLayer(IMxDocument document, string layerId)
        {
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            IRasterLayer rasterLayer = layer as IRasterLayer;
            if (rasterLayer == null || rasterLayer.Raster == null)
                throw new InvalidOperationException("该图层不是可渲染的栅格图层: " + layerId);
            return rasterLayer;
        }

        private static string DescribeRasterRendererKind(IRasterRenderer renderer)
        {
            if (renderer == null) return "none";
            if (renderer is IRasterStretchColorRampRenderer) return "stretch-color-ramp";
            if (renderer is IRasterRGBRenderer) return "rgb";
            if (renderer is IRasterUniqueValueRenderer) return "unique-value";
            if (renderer is IRasterClassifyColorRampRenderer) return "classify-color-ramp";
            if (renderer is IRasterDiscreteColorRenderer) return "discrete-color";
            return "other";
        }

        private static IRasterBand BandAt(IRasterLayer rasterLayer, int bandIndex)
        {
            IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;
            if (bands == null || bands.Count == 0)
                return null;
            if (bandIndex < 0 || bandIndex >= bands.Count)
                throw new ArgumentOutOfRangeException("band_index",
                    "栅格只有 " + bands.Count + " 个波段，band_index 超出范围。");
            return bands.Item(bandIndex);
        }

        // Statistics are only read, never computed, so a read-only tool can
        // never write a statistics sidecar next to the source raster.
        private static bool TryReadBandStatistics(IRasterBand band, out double minimum, out double maximum,
            out double mean, out double standardDeviation, out string diagnostic)
        {
            minimum = 0;
            maximum = 0;
            mean = 0;
            standardDeviation = 0;
            diagnostic = "";
            if (band == null)
            {
                diagnostic = "没有可读取的波段。";
                return false;
            }
            IRasterStatistics statistics;
            try { statistics = band.Statistics; }
            catch (Exception ex)
            {
                diagnostic = "读取统计失败: " + ex.GetBaseException().Message;
                return false;
            }
            if (statistics == null)
            {
                diagnostic = "栅格没有统计信息。";
                return false;
            }
            bool valid;
            try { valid = statistics.IsValid; }
            catch { valid = false; }
            if (!valid)
            {
                diagnostic = "栅格统计尚未计算（IsValid=false）；本工具不自动写盘计算统计。";
                return false;
            }
            try
            {
                minimum = statistics.Minimum;
                maximum = statistics.Maximum;
                mean = statistics.Mean;
                standardDeviation = statistics.StandardDeviation;
            }
            catch (Exception ex)
            {
                diagnostic = "读取统计值失败: " + ex.GetBaseException().Message;
                return false;
            }
            return true;
        }

        private static bool TryReadHistogram(IRasterBand band, out List<double> counts,
            out List<double> binUpperEdges, out string diagnostic)
        {
            counts = new List<double>();
            binUpperEdges = new List<double>();
            diagnostic = "";
            if (band == null)
            {
                diagnostic = "没有可读取的波段。";
                return false;
            }
            IRasterHistogram histogram;
            try { histogram = band.Histogram; }
            catch (Exception ex)
            {
                diagnostic = "读取直方图失败: " + ex.GetBaseException().Message;
                return false;
            }
            if (histogram == null)
            {
                diagnostic = "栅格没有直方图。";
                return false;
            }
            object rawCounts;
            try { rawCounts = histogram.Counts; }
            catch (Exception ex)
            {
                diagnostic = "读取直方图计数失败: " + ex.GetBaseException().Message;
                return false;
            }
            System.Array array = rawCounts as System.Array;
            if (array == null || array.Length == 0)
            {
                diagnostic = "直方图计数为空或类型无法解析。";
                return false;
            }
            IBinFunction binFunction = null;
            try { binFunction = histogram.BinFunction; }
            catch { }
            if (binFunction == null)
            {
                diagnostic = "直方图缺少分箱函数，无法还原分箱边界。";
                return false;
            }
            for (int index = 0; index < array.Length; index++)
            {
                double count;
                try { count = Convert.ToDouble(array.GetValue(index), CultureInfo.InvariantCulture); }
                catch
                {
                    diagnostic = "直方图计数包含无法解析的值。";
                    return false;
                }
                double low = 0;
                double high = 0;
                try { binFunction.Invert(index, out low, out high); }
                catch
                {
                    diagnostic = "无法还原直方图分箱边界。";
                    return false;
                }
                counts.Add(count);
                binUpperEdges.Add(high);
            }
            for (int index = 1; index < binUpperEdges.Count; index++)
            {
                if (binUpperEdges[index] <= binUpperEdges[index - 1])
                {
                    diagnostic = "直方图分箱边界不是严格递增。";
                    return false;
                }
            }
            return true;
        }

        private static object GetRasterInfo(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            IRasterLayer rasterLayer = RequireRasterLayer(document, layerId);
            int bandIndex = JsonUtil.Int(args, "band_index", 0);
            IRasterBand band = BandAt(rasterLayer, bandIndex);
            IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;

            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "layer", rasterLayer.Name },
                { "band_count", bands == null ? 0 : bands.Count },
                { "band_index", bandIndex },
                { "column_count", rasterLayer.ColumnCount },
                { "row_count", rasterLayer.RowCount },
                { "file_path", rasterLayer.FilePath ?? "" }
            };

            IEnvelope extent = null;
            ISpatialReference spatialReference = null;
            if (band != null)
            {
                try
                {
                    IGeoDataset geoDataset = band.RasterDataset as IGeoDataset;
                    if (geoDataset != null)
                    {
                        extent = geoDataset.Extent;
                        spatialReference = geoDataset.SpatialReference;
                    }
                }
                catch { }
                IRasterProps properties = band as IRasterProps;
                if (properties != null)
                {
                    try { result["pixel_type"] = properties.PixelType.ToString(); }
                    catch { }
                    try { result["is_integer"] = properties.IsInteger; }
                    catch { }
                    try
                    {
                        IPnt cell = properties.MeanCellSize();
                        if (cell != null)
                        {
                            result["cell_size_x"] = cell.X;
                            result["cell_size_y"] = cell.Y;
                        }
                    }
                    catch { }
                    if (extent == null)
                    {
                        try { extent = properties.Extent; }
                        catch { }
                    }
                    if (spatialReference == null)
                    {
                        try { spatialReference = properties.SpatialReference; }
                        catch { }
                    }
                }
            }
            if (extent != null && !extent.IsEmpty)
                result["extent"] = EnvelopeInfo(extent);
            result["spatial_reference"] = spatialReference == null ? "未定义" : spatialReference.Name;

            double minimum;
            double maximum;
            double mean;
            double standardDeviation;
            string diagnostic;
            bool hasStatistics = TryReadBandStatistics(band, out minimum, out maximum, out mean,
                out standardDeviation, out diagnostic);
            result["statistics_available"] = hasStatistics;
            if (hasStatistics)
            {
                result["minimum"] = minimum;
                result["maximum"] = maximum;
                result["mean"] = mean;
                result["standard_deviation"] = standardDeviation;
            }
            else
            {
                result["statistics_diagnostic"] = diagnostic;
            }

            IRasterRenderer renderer = null;
            try { renderer = rasterLayer.Renderer; }
            catch { }
            result["raster_renderer_kind"] = DescribeRasterRendererKind(renderer);
            IRasterClassifyColorRampRenderer classify = renderer as IRasterClassifyColorRampRenderer;
            if (classify != null)
            {
                try { result["class_count"] = classify.ClassCount; }
                catch { }
            }

            result["read_only"] = true;
            result["source_data_modified"] = false;
            return result;
        }

        private static ISymbol CreateRasterClassSymbol(string color)
        {
            // Raster classify renderers expect a colour symbol, not a polygon
            // fill symbol; a simple fill is only used as a last-resort fallback.
            IColorSymbol colorSymbol = new ColorSymbolClass();
            colorSymbol.Color = ParseColor(color);
            return (ISymbol)colorSymbol;
        }

        private static ISymbol CreateFallbackClassSymbol(string color)
        {
            ISimpleFillSymbol fill = new SimpleFillSymbolClass();
            fill.Color = ParseColor(color);
            fill.Style = esriSimpleFillStyle.esriSFSSolid;
            return (ISymbol)fill;
        }

        private static object SetRasterClassifiedColors(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            IRasterLayer rasterLayer = RequireRasterLayer(document, layerId);
            return ApplyRasterClasses(rasterLayer, args, document);
        }

        private static Dictionary<string, object> ApplyRasterClasses(IRasterLayer rasterLayer,
            IDictionary<string, object> args, IMxDocument document)
        {
            int bandIndex = JsonUtil.Int(args, "band_index", 0);
            if (bandIndex != 0)
                throw new ArgumentException("classify-color-ramp renderer 只使用栅格第一个波段；band_index 必须为 0。");
            IRasterBand band = BandAt(rasterLayer, 0);

            List<object> rawBreaks = JsonUtil.List(args, "breaks");
            bool manual = rawBreaks.Count > 0;
            string method = JsonUtil.String(args, "method", "manual").Trim().ToLowerInvariant();
            int requestedClassCount = JsonUtil.Int(args, "class_count", 5);
            if (requestedClassCount < 2 || requestedClassCount > RasterToolSupport.MaximumClasses)
                throw new ArgumentOutOfRangeException("class_count",
                    "class_count 必须在 2-" + RasterToolSupport.MaximumClasses + " 之间。");
            if (!manual && method != "equal-interval" && method != "quantile" && method != "natural-breaks")
                throw new ArgumentException("method 仅支持 manual（需同时提供 breaks）、equal-interval、quantile、natural-breaks。");

            double[] manualBreaks = manual ? RasterToolSupport.ValidateBreaks(rawBreaks) : null;
            List<string> stageNotes = new List<string>();

            RasterClassifyColorRampRendererClass classifyClass;
            IRasterClassifyColorRampRenderer classify;
            IRasterRenderer renderer;
            try
            {
                classifyClass = new RasterClassifyColorRampRendererClass();
                classify = (IRasterClassifyColorRampRenderer)classifyClass;
                renderer = (IRasterRenderer)classifyClass;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("创建 classify-color-ramp renderer 失败: " +
                    ex.GetBaseException().Message, ex);
            }

            try { renderer.Raster = rasterLayer.Raster; }
            catch (Exception ex) { stageNotes.Add("设置 Raster: " + ex.GetBaseException().Message); }

            // Update() needs a classification method. Manual breaks are written
            // afterwards and overwrite whatever that method computed.
            UID methodId = ResolveClassificationMethodId(manual ? "natural-breaks" : method);
            if (methodId != null)
            {
                try { classifyClass.ClassificationMethod = methodId; }
                catch (Exception ex) { stageNotes.Add("设置分类方法: " + ex.GetBaseException().Message); }
            }
            else
            {
                stageNotes.Add("未能解析分类方法 UID。");
            }

            int initialCount = manual ? manualBreaks.Length : requestedClassCount;
            try { classify.ClassCount = initialCount; }
            catch (Exception ex) { stageNotes.Add("设置分级数: " + ex.GetBaseException().Message); }

            try { renderer.Update(); }
            catch (Exception ex) { stageNotes.Add("Update: " + ex.GetBaseException().Message); }

            double[] breaks;
            string methodUsed;
            string fallbackNote = "";
            if (manual)
            {
                breaks = manualBreaks;
                methodUsed = "manual";
            }
            else
            {
                breaks = ReadClassBreaks(classify);
                methodUsed = method;
                if (breaks == null || breaks.Length != requestedClassCount)
                {
                    double minimum;
                    double maximum;
                    double mean;
                    double standardDeviation;
                    string diagnostic;
                    if (!TryReadBandStatistics(band, out minimum, out maximum, out mean,
                        out standardDeviation, out diagnostic))
                        throw new InvalidOperationException("无法按 " + method +
                            " 自动分级，且读取栅格统计失败: " + diagnostic);
                    if (method == "quantile")
                    {
                        List<double> counts;
                        List<double> edges;
                        string histogramDiagnostic;
                        if (!TryReadHistogram(band, out counts, out edges, out histogramDiagnostic))
                            throw new InvalidOperationException("无法按 quantile 自动分级，且读取直方图失败: " +
                                histogramDiagnostic);
                        breaks = RasterToolSupport.QuantileLowerBreaks(counts, edges, minimum, requestedClassCount);
                    }
                    else
                    {
                        breaks = RasterToolSupport.EqualIntervalLowerBreaks(minimum, maximum, requestedClassCount);
                    }
                    methodUsed = method + "（ArcObjects 未按请求分级，已用统计值回退）";
                    fallbackNote = "ArcObjects 分类结果与请求不一致，已按统计值计算断点。";
                }
                try { classify.ClassCount = breaks.Length; }
                catch (Exception ex) { stageNotes.Add("设置回退分级数: " + ex.GetBaseException().Message); }
            }

            int count = breaks.Length;
            List<string> colors = RasterToolSupport.ValidateClassColors(JsonUtil.List(args, "colors"), count);
            List<string> labels = RasterToolSupport.ValidateClassLabels(JsonUtil.List(args, "labels"), count);
            bool sortAscending = JsonUtil.Bool(args, "sort_ascending", true);

            for (int index = 0; index < count; index++)
            {
                try { classify.set_Break(index, breaks[index]); }
                catch (Exception ex) { stageNotes.Add("写入断点[" + index + "]: " + ex.GetBaseException().Message); }

                try
                {
                    classify.set_Symbol(index, CreateRasterClassSymbol(colors[index]));
                }
                catch (Exception ex)
                {
                    stageNotes.Add("写入颜色符号[" + index + "]（ColorSymbol）: " + ex.GetBaseException().Message);
                    try
                    {
                        classify.set_Symbol(index, CreateFallbackClassSymbol(colors[index]));
                        stageNotes.Add("颜色符号[" + index + "] 已回退为 SimpleFillSymbol。");
                    }
                    catch (Exception fallbackError)
                    {
                        stageNotes.Add("写入颜色符号[" + index + "]（SimpleFillSymbol）: " +
                            fallbackError.GetBaseException().Message);
                    }
                }

                if (labels != null)
                {
                    try { classify.set_Label(index, labels[index]); }
                    catch (Exception ex) { stageNotes.Add("写入标签[" + index + "]: " + ex.GetBaseException().Message); }
                }
            }

            try { classify.SortClassesAscending = sortAscending; }
            catch (Exception ex) { stageNotes.Add("设置排序: " + ex.GetBaseException().Message); }

            try { rasterLayer.Renderer = renderer; }
            catch (Exception ex) { stageNotes.Add("赋给图层: " + ex.GetBaseException().Message); }

            RefreshDocument(document);

            // The renderer regenerates labels from its breaks, so the closing
            // boundary and any explicit labels are written after the renderer is
            // attached; otherwise the last legend row would end at "0".
            double closingMaximum = 0;
            bool hasClosingMaximum = false;
            double closingMinimum;
            double closingMean;
            double closingStandardDeviation;
            string closingDiagnostic;
            if (TryReadBandStatistics(band, out closingMinimum, out closingMaximum, out closingMean,
                out closingStandardDeviation, out closingDiagnostic))
            {
                hasClosingMaximum = true;
            }
            IRasterClassifyColorRampRenderer attached = rasterLayer.Renderer as IRasterClassifyColorRampRenderer;
            if (attached != null)
            {
                if (hasClosingMaximum)
                {
                    try { attached.set_Break(count, closingMaximum); }
                    catch (Exception ex) { stageNotes.Add("写入收尾边界: " + ex.GetBaseException().Message); }
                }
                if (labels != null)
                {
                    for (int index = 0; index < labels.Count; index++)
                    {
                        try { attached.set_Label(index, labels[index]); }
                        catch (Exception ex)
                        {
                            stageNotes.Add("赋值后写入标签[" + index + "]: " + ex.GetBaseException().Message);
                        }
                    }
                }
            }

            List<object> appliedBreaks = new List<object>();
            List<object> appliedColors = new List<object>();
            List<object> appliedLabels = new List<object>();
            bool breaksMatch = true;
            bool colorsMatch = true;
            bool labelsMatch = true;
            string readbackError = "";
            IRasterRenderer applied = rasterLayer.Renderer as IRasterRenderer;
            IRasterClassifyColorRampRenderer appliedClassify = applied as IRasterClassifyColorRampRenderer;
            if (appliedClassify == null)
            {
                readbackError = "回读 renderer 不是 classify-color-ramp。";
                breaksMatch = false;
                colorsMatch = false;
                labelsMatch = false;
            }
            else
            {
                int appliedCount = appliedClassify.ClassCount;
                if (appliedCount != count)
                {
                    breaksMatch = false;
                    colorsMatch = false;
                    labelsMatch = false;
                    readbackError = "回读分级数为 " + appliedCount + "，请求为 " + count + "。";
                }
                for (int index = 0; index < Math.Min(appliedCount, count); index++)
                {
                    double actualBreak = appliedClassify.get_Break(index);
                    appliedBreaks.Add(actualBreak);
                    if (Math.Abs(actualBreak - breaks[index]) > 1e-6)
                        breaksMatch = false;
                    string symbolDiagnostic;
                    string actualColor = RasterSymbolColor.Read(appliedClassify.get_Symbol(index), out symbolDiagnostic);
                    appliedColors.Add(actualColor);
                    if (!String.Equals(actualColor, colors[index], StringComparison.OrdinalIgnoreCase))
                        colorsMatch = false;
                    string actualLabel = appliedClassify.get_Label(index) ?? "";
                    appliedLabels.Add(actualLabel);
                    if (labels != null && !String.Equals(actualLabel, labels[index], StringComparison.Ordinal))
                        labelsMatch = false;
                }
            }

            if (!breaksMatch || !colorsMatch)
            {
                throw new InvalidOperationException("set_raster_classified_colors 未达到预期。" +
                    (readbackError.Length > 0 ? readbackError : "回读断点或颜色与请求不一致。") +
                    " 阶段记录: " + String.Join("；", stageNotes.ToArray()));
            }

            string coverageNote = "";
            double statMinimum;
            double statMaximum;
            double statMean;
            double statStandardDeviation;
            string statDiagnostic;
            if (TryReadBandStatistics(band, out statMinimum, out statMaximum, out statMean,
                out statStandardDeviation, out statDiagnostic))
            {
                if (breaks[0] > statMinimum + 1e-9)
                    coverageNote = "第一级下界 " + breaks[0].ToString("R", CultureInfo.InvariantCulture) +
                        " 高于栅格最小值 " + statMinimum.ToString("R", CultureInfo.InvariantCulture) +
                        "；低于该值的像元不落在任何分级内。";
            }

            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "layer", rasterLayer.Name },
                { "renderer", "classify-color-ramp" },
                { "method", methodUsed },
                { "class_count", count },
                { "requested_breaks", ToObjectList(breaks) },
                { "colors", colors },
                { "labels", labels == null ? new List<object>() : ToObjectList(labels) },
                { "sort_ascending", sortAscending },
                { "applied_breaks", appliedBreaks },
                { "applied_colors", appliedColors },
                { "applied_labels", appliedLabels },
                { "breaks_match", breaksMatch },
                { "colors_match", colorsMatch },
                { "labels_match", labelsMatch },
                { "closing_boundary_written", hasClosingMaximum },
                { "source_data_modified", false }
            };
            if (fallbackNote.Length > 0)
                result["fallback_note"] = fallbackNote;
            if (coverageNote.Length > 0)
                result["coverage_note"] = coverageNote;
            if (stageNotes.Count > 0)
                result["stage_notes"] = stageNotes;
            return result;
        }

        private static List<object> ToObjectList(IList<double> values)
        {
            List<object> result = new List<object>();
            foreach (double value in values)
                result.Add(value);
            return result;
        }

        private static List<object> ToObjectList(IList<string> values)
        {
            List<object> result = new List<object>();
            foreach (string value in values)
                result.Add(value);
            return result;
        }

        private static double[] ReadClassBreaks(IRasterClassifyColorRampRenderer classify)
        {
            try
            {
                int count = classify.ClassCount;
                if (count < 2)
                    return null;
                double[] breaks = new double[count];
                for (int index = 0; index < count; index++)
                    breaks[index] = classify.get_Break(index);
                for (int index = 1; index < count; index++)
                {
                    if (breaks[index] <= breaks[index - 1])
                        return null;
                }
                return breaks;
            }
            catch
            {
                return null;
            }
        }

        private static UID ResolveClassificationMethodId(string method)
        {
            try
            {
                object instance;
                switch (method)
                {
                    case "equal-interval":
                        instance = new EqualIntervalClass();
                        break;
                    case "quantile":
                        instance = new QuantileClass();
                        break;
                    case "natural-breaks":
                        instance = new NaturalBreaksClass();
                        break;
                    default:
                        return null;
                }
                IClassifyGEN classify = instance as IClassifyGEN;
                if (classify == null)
                    return null;
                return classify.ClassID;
            }
            catch
            {
                return null;
            }
        }

        private static object MoveLayer(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            string position = JsonUtil.String(args, "position", "").Trim().ToLowerInvariant();
            if (position != "top" && position != "bottom" && position != "up" && position != "down")
                throw new ArgumentException("position 仅支持 top、bottom、up、down。");
            IMap map = document.FocusMap;
            LayerEntry entry = FindLayer(map, layerId);
            if (entry.Path.IndexOf('/') >= 0)
                throw new NotSupportedException("图层位于图层组内，本工具只移动数据框顶层图层: " + entry.Path);

            int count = map.LayerCount;
            int current = -1;
            int parsed;
            if (Int32.TryParse(entry.Path, out parsed) && parsed >= 0 && parsed < count)
            {
                current = parsed;
            }
            else
            {
                int matches = 0;
                for (int index = 0; index < count; index++)
                {
                    if (String.Equals(map.get_Layer(index).Name, entry.Layer.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        current = index;
                        matches++;
                    }
                }
                if (matches != 1)
                    throw new InvalidOperationException("顶层存在同名图层，请使用 list_layers 返回的 path: " + entry.Layer.Name);
            }

            int target;
            switch (position)
            {
                case "top":
                    target = 0;
                    break;
                case "bottom":
                    target = count - 1;
                    break;
                case "up":
                    target = Math.Max(0, current - 1);
                    break;
                default:
                    target = Math.Min(count - 1, current + 1);
                    break;
            }

            map.MoveLayer(entry.Layer, target);
            RefreshDocument(document);

            int actual = -1;
            int actualMatches = 0;
            for (int index = 0; index < map.LayerCount; index++)
            {
                if (String.Equals(map.get_Layer(index).Name, entry.Layer.Name, StringComparison.OrdinalIgnoreCase))
                {
                    actual = index;
                    actualMatches++;
                }
            }
            return new Dictionary<string, object>
            {
                { "layer", entry.Layer.Name },
                { "requested_position", position },
                { "from_index", current },
                { "target_index", target },
                { "actual_index", actualMatches == 1 ? actual : -1 },
                { "moved", actualMatches == 1 && actual == target },
                { "layer_count", map.LayerCount },
                { "source_data_modified", false }
            };
        }

        private static object AddRasterLayer(IMxDocument document, IDictionary<string, object> args)
        {
            string dataPath = Required(args, "data_path");
            if (dataPath.Length > 2 && dataPath[0] == '/' && Char.IsLetter(dataPath[1]) && dataPath[2] == '/')
                dataPath = dataPath.Substring(1, 1).ToUpperInvariant() + ":\\" + dataPath.Substring(3).Replace('/', '\\');
            else
                dataPath = Path.GetFullPath(dataPath);
            string displayName = JsonUtil.String(args, "layer_name", "");
            string stage = "识别栅格数据源";
            try
            {
                IRasterLayer rasterLayer = new RasterLayerClass();
                int gdbIndex = dataPath.IndexOf(".gdb\\", StringComparison.OrdinalIgnoreCase);
                if (gdbIndex >= 0)
                {
                    stage = "打开文件地理数据库栅格";
                    string workspacePath = dataPath.Substring(0, gdbIndex + 4);
                    string datasetName = dataPath.Substring(gdbIndex + 5);
                    if (!Directory.Exists(workspacePath) || String.IsNullOrWhiteSpace(datasetName))
                        throw new FileNotFoundException("文件地理数据库路径无效: " + dataPath);
                    IWorkspaceFactory factory = new FileGDBWorkspaceFactoryClass();
                    IRasterWorkspace workspace = (IRasterWorkspace)factory.OpenFromFile(workspacePath, 0);
                    IRasterDataset dataset = workspace.OpenRasterDataset(datasetName);
                    rasterLayer.CreateFromDataset(dataset);
                }
                else if (Directory.Exists(dataPath))
                {
                    stage = "打开 ESRI Grid 目录栅格";
                    if (!File.Exists(Path.Combine(dataPath, "hdr.adf")))
                        throw new NotSupportedException("目录栅格仅支持包含 hdr.adf 的 ESRI Grid: " + dataPath);
                    IWorkspaceFactory factory = new RasterWorkspaceFactoryClass();
                    IRasterWorkspace workspace = (IRasterWorkspace)factory.OpenFromFile(Path.GetDirectoryName(dataPath), 0);
                    IRasterDataset dataset = workspace.OpenRasterDataset(Path.GetFileName(dataPath));
                    rasterLayer.CreateFromDataset(dataset);
                }
                else if (File.Exists(dataPath))
                {
                    stage = "打开栅格文件";
                    IWorkspaceFactory factory = new RasterWorkspaceFactoryClass();
                    IRasterWorkspace workspace = (IRasterWorkspace)factory.OpenFromFile(Path.GetDirectoryName(dataPath), 0);
                    IRasterDataset dataset = workspace.OpenRasterDataset(Path.GetFileName(dataPath));
                    rasterLayer.CreateFromDataset(dataset);
                }
                else
                {
                    throw new FileNotFoundException("栅格数据不存在: " + dataPath);
                }

                stage = "添加图层到地图";
                rasterLayer.Name = String.IsNullOrWhiteSpace(displayName) ? DefaultLayerName(dataPath) : displayName;
                document.FocusMap.AddLayer(rasterLayer);
                RefreshDocument(document);
                return new Dictionary<string, object>
                {
                    { "layer", rasterLayer.Name },
                    { "data_path", dataPath },
                    { "band_count", rasterLayer.BandCount },
                    { "column_count", rasterLayer.ColumnCount },
                    { "row_count", rasterLayer.RowCount },
                    { "added", true },
                    { "source_data_modified", false }
                };
            }
            catch (Exception ex)
            {
                ex.Data["ArcMapAI.Stage"] = stage;
                throw;
            }
        }

        private static bool AnalysisOutputExists(string outputPath)
        {
            string directory = Path.GetDirectoryName(outputPath);
            if (String.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return false;
            string baseName = Path.GetFileNameWithoutExtension(outputPath);
            if (File.Exists(outputPath) || Directory.Exists(outputPath))
                return true;
            return Directory.GetFiles(directory, baseName + ".*").Length > 0;
        }

        // Geoprocessing raster parameters accept a raster path, a raster dataset
        // or a raster object. The on-disk path is the most reliable form.
        private static object RasterInputForGeoProcessor(IRasterLayer rasterLayer)
        {
            try
            {
                string path = rasterLayer.FilePath;
                if (!String.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path)))
                    return path;
            }
            catch { }
            try
            {
                IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;
                if (bands != null && bands.Count > 0)
                {
                    IRasterBand band = bands.Item(0);
                    if (band != null && band.RasterDataset != null)
                        return band.RasterDataset;
                }
            }
            catch { }
            return rasterLayer.Raster;
        }

        private static object SetLayerTransparency(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            int transparency = JsonUtil.Int(args, "transparency", 0);
            if (transparency < 0 || transparency > 100)
                throw new ArgumentOutOfRangeException("transparency", "transparency 必须在 0-100 之间。");
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            ILayerEffects effects = layer as ILayerEffects;
            if (effects == null || !effects.SupportsTransparency)
                throw new NotSupportedException("该图层不支持透明度设置: " + layer.Name);
            effects.Transparency = (short)transparency;
            RefreshDocument(document);
            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "transparency", (int)effects.Transparency },
                { "source_data_modified", false }
            };
        }

        private static string RunFirstAvailableGeoProcessor(string[] candidates, string outputPath,
            object[] values, out string messages)
        {
            messages = "";
            Exception lastError = null;
            foreach (string tool in candidates)
            {
                if (AnalysisOutputExists(outputPath))
                    break;
                try
                {
                    messages = RunAnalysisGeoProcessor(tool, outputPath, values);
                    return tool;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }
            throw new InvalidOperationException("GP 工具执行失败（已尝试 " + String.Join(", ", candidates) + "）: " +
                (lastError == null ? "未知错误" : lastError.Message));
        }

        private static object CreateContours(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            IRasterLayer rasterLayer = RequireRasterLayer(document, layerId);
            double interval = RasterToolSupport.ValidateContourInterval(RequiredDouble(args, "contour_interval"));
            double baseContour = Number(args, "base_contour", 0, -1e12, 1e12, "base_contour");
            double zFactor = RasterToolSupport.ValidateZFactor(Number(args, "z_factor", 1, 0.000001, 1000000, "z_factor"));
            string outputPath = AnalysisToolSupport.ValidateOutputPath(Required(args, "output_path"));

            string messages;
            string usedTool = RunFirstAvailableGeoProcessor(new[] { "Contour_sa", "Contour_3d" }, outputPath,
                new object[] { RasterInputForGeoProcessor(rasterLayer), outputPath, interval, baseContour, zFactor },
                out messages);

            ShapefileInspection inspection = InspectShapefile(outputPath);
            if (inspection.ShapeType != esriGeometryType.esriGeometryPolyline)
                throw new InvalidOperationException("Contour 输出不是线要素: " + outputPath);

            string elevationField = "";
            foreach (AnalysisFieldInfo field in inspection.Fields)
            {
                bool numeric = field.Type == esriFieldType.esriFieldTypeSmallInteger ||
                    field.Type == esriFieldType.esriFieldTypeInteger ||
                    field.Type == esriFieldType.esriFieldTypeSingle ||
                    field.Type == esriFieldType.esriFieldTypeDouble;
                if (!numeric)
                    continue;
                if (String.Equals(field.Name, "Contour", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(field.Name, "contour", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(field.Name, "elevation", StringComparison.OrdinalIgnoreCase))
                {
                    elevationField = field.Name;
                    break;
                }
                if (elevationField.Length == 0)
                    elevationField = field.Name;
            }

            List<Dictionary<string, object>> fields = new List<Dictionary<string, object>>();
            foreach (AnalysisFieldInfo field in inspection.Fields)
                fields.Add(new Dictionary<string, object> { { "name", field.Name }, { "type", field.Type.ToString() } });
            object addLayer = AddLayer(document, new Dictionary<string, object> { { "data_path", outputPath } });
            return new Dictionary<string, object>
            {
                { "tool", "create_contours" },
                { "gp_tool", usedTool },
                { "input_layer", rasterLayer.Name },
                { "contour_interval", interval },
                { "base_contour", baseContour },
                { "z_factor", zFactor },
                { "output_path", outputPath },
                { "feature_count", inspection.FeatureCount },
                { "geometry_type", inspection.ShapeType.ToString() },
                { "fields", fields },
                { "elevation_field", elevationField },
                { "spatial_reference", inspection.SpatialReference },
                { "gp_messages", messages },
                { "auto_loaded", true },
                { "add_layer", addLayer },
                { "source_data_modified", false },
                { "mxd_saved", false }
            };
        }

        private static object CreateHillShade(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            IRasterLayer rasterLayer = RequireRasterLayer(document, layerId);
            double azimuth = RasterToolSupport.ValidateAzimuth(Number(args, "azimuth", 315, 0, 360, "azimuth"));
            double altitude = RasterToolSupport.ValidateAltitude(Number(args, "altitude", 45, 0, 90, "altitude"));
            double zFactor = RasterToolSupport.ValidateZFactor(Number(args, "z_factor", 1, 0.000001, 1000000, "z_factor"));
            string modelShadows = JsonUtil.String(args, "model_shadows", "no-shadows").Trim().ToLowerInvariant();
            string modelShadowsValue;
            if (modelShadows == "no-shadows" || modelShadows == "no_shadows" || modelShadows == "false")
                modelShadowsValue = "NO_SHADOWS";
            else if (modelShadows == "shadows" || modelShadows == "true")
                modelShadowsValue = "SHADOWS";
            else
                throw new ArgumentException("model_shadows 仅支持 no-shadows 或 shadows。");
            string outputPath = RasterToolSupport.ValidateRasterOutputPath(Required(args, "output_path"));

            // HillShade_sa / HillShade_3d parameter order is
            // (in_raster, out_raster, azimuth, altitude, model_shadows, z_factor).
            string messages;
            string usedTool = RunFirstAvailableGeoProcessor(new[] { "HillShade_sa", "HillShade_3d" }, outputPath,
                new object[] { RasterInputForGeoProcessor(rasterLayer), outputPath, azimuth, altitude,
                    modelShadowsValue, zFactor },
                out messages);

            if (!File.Exists(outputPath) && !Directory.Exists(outputPath))
                throw new InvalidOperationException("HillShade 未生成输出: " + outputPath);

            object addLayer = AddRasterLayer(document, new Dictionary<string, object> { { "data_path", outputPath } });
            return new Dictionary<string, object>
            {
                { "tool", "create_hillshade" },
                { "gp_tool", usedTool },
                { "input_layer", rasterLayer.Name },
                { "azimuth", azimuth },
                { "altitude", altitude },
                { "model_shadows", modelShadowsValue },
                { "z_factor", zFactor },
                { "output_path", outputPath },
                { "gp_messages", messages },
                { "auto_loaded", true },
                { "add_layer", addLayer },
                { "source_data_modified", false },
                { "mxd_saved", false }
            };
        }
    }

    // Shared by the reference reader and the classified renderer writer so a
    // class colour is parsed with one definition only.
    internal static class RasterSymbolColor
    {
        public static string Read(ISymbol symbol, out string diagnostic)
        {
            diagnostic = "";
            if (symbol == null)
            {
                diagnostic = "符号为空。";
                return "";
            }
            IColor color = null;
            try
            {
                IColorSymbol colorSymbol = symbol as IColorSymbol;
                if (colorSymbol != null)
                    color = colorSymbol.Color;
                if (color == null)
                {
                    ISimpleFillSymbol fill = symbol as ISimpleFillSymbol;
                    if (fill != null)
                        color = fill.Color;
                }
                if (color == null)
                {
                    ISimpleLineSymbol line = symbol as ISimpleLineSymbol;
                    if (line != null)
                        color = line.Color;
                }
                if (color == null)
                {
                    ISimpleMarkerSymbol marker = symbol as ISimpleMarkerSymbol;
                    if (marker != null)
                        color = marker.Color;
                }
            }
            catch (Exception ex)
            {
                diagnostic = "读取符号颜色失败: " + ex.GetBaseException().Message;
                return "";
            }
            if (color == null)
            {
                diagnostic = "符号类型不是 colour/simple fill/line/marker，无法解析颜色。";
                return "";
            }
            string hex = ToHex(color);
            if (hex.Length == 0)
                diagnostic = "颜色类型无法转换为 RGB。";
            return hex;
        }

        // ArcObjects symbols may carry RGB, CMYK, HSV or gray colours; every
        // supported type is converted explicitly instead of guessing a packing.
        public static string ToHex(IColor color)
        {
            if (color == null)
                return "";
            try
            {
                if (color.NullColor)
                    return "";
                IRgbColor rgb = color as IRgbColor;
                if (rgb != null)
                    return FormatRgb(rgb.Red, rgb.Green, rgb.Blue);
                ICmykColor cmyk = color as ICmykColor;
                if (cmyk != null)
                {
                    double c = cmyk.Cyan / 100.0;
                    double m = cmyk.Magenta / 100.0;
                    double y = cmyk.Yellow / 100.0;
                    double k = cmyk.Black / 100.0;
                    return FormatRgb(
                        (int)Math.Round(255 * (1 - c) * (1 - k)),
                        (int)Math.Round(255 * (1 - m) * (1 - k)),
                        (int)Math.Round(255 * (1 - y) * (1 - k)));
                }
                IHsvColor hsv = color as IHsvColor;
                if (hsv != null)
                    return FormatRgb(HsvToRed(hsv), HsvToGreen(hsv), HsvToBlue(hsv));
                IGrayColor gray = color as IGrayColor;
                if (gray != null)
                    return FormatRgb(gray.Level, gray.Level, gray.Level);
            }
            catch
            {
                return "";
            }
            return "";
        }

        private static int HsvToRed(IHsvColor hsv)
        {
            double[] rgb = HsvToRgb(hsv);
            return (int)Math.Round(rgb[0]);
        }

        private static int HsvToGreen(IHsvColor hsv)
        {
            double[] rgb = HsvToRgb(hsv);
            return (int)Math.Round(rgb[1]);
        }

        private static int HsvToBlue(IHsvColor hsv)
        {
            double[] rgb = HsvToRgb(hsv);
            return (int)Math.Round(rgb[2]);
        }

        private static double[] HsvToRgb(IHsvColor hsv)
        {
            double hue = hsv.Hue % 360;
            if (hue < 0)
                hue += 360;
            double saturation = hsv.Saturation / 100.0;
            double value = hsv.Value / 100.0;
            double chroma = value * saturation;
            double second = chroma * (1 - Math.Abs((hue / 60.0) % 2 - 1));
            double match = value - chroma;
            double red = 0;
            double green = 0;
            double blue = 0;
            if (hue < 60) { red = chroma; green = second; }
            else if (hue < 120) { red = second; green = chroma; }
            else if (hue < 180) { green = chroma; blue = second; }
            else if (hue < 240) { green = second; blue = chroma; }
            else if (hue < 300) { red = second; blue = chroma; }
            else { red = chroma; blue = second; }
            return new double[] { (red + match) * 255, (green + match) * 255, (blue + match) * 255 };
        }

        private static string FormatRgb(int red, int green, int blue)
        {
            int value = (Clamp(red) << 16) | (Clamp(green) << 8) | Clamp(blue);
            return "#" + value.ToString("X6", CultureInfo.InvariantCulture);
        }

        private static int Clamp(int channel)
        {
            if (channel < 0)
                return 0;
            return channel > 255 ? 255 : channel;
        }
    }
}
