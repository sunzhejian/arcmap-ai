using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.DataSourcesRaster;
using ESRI.ArcGIS.Display;
using ESRI.ArcGIS.esriSystem;
using ESRI.ArcGIS.Geodatabase;
using ESRI.ArcGIS.Geometry;

namespace ArcMapAI
{
    // Read-only high-fidelity reference extraction. It never switches the active
    // ArcMap document and never saves the reference MXD.
    internal static class MxdStyleReader
    {
        private const int MaxRendererClasses = 64;
        private const int MaxLayoutElements = 100;
        private const int MaxLabelClasses = 8;

        public static object InspectMxdStyle(IDictionary<string, object> args)
        {
            string path = ValidateReferencePath(JsonUtil.String(args, "path", ""));
            bool cacheHit;
            ReferenceStyleSnapshot snapshot = ReadReferenceSnapshot(path, out cacheHit);
            List<ReplicationChecklistItem> checklist = ReferenceStyleChecklist.Build(snapshot);
            List<object> checklistRows = new List<object>();
            foreach (ReplicationChecklistItem item in checklist)
                checklistRows.Add(item.ToDictionary());
            Dictionary<string, object> result = snapshot.ToDictionary();
            result["checklist_count"] = checklistRows.Count;
            result["checklist"] = checklistRows;
            result["current_document_modified"] = false;
            result["reference_file_modified"] = false;
            result["reference_cache_hit"] = cacheHit;
            result["reference_cache"] = ReferenceSnapshotCache.Stats();
            return result;
        }

        public static object CompareMxdStyle(IMxDocument document, IDictionary<string, object> args)
        {
            string referencePath = ValidateReferencePath(JsonUtil.String(args, "reference_path", ""));
            string candidatePath = JsonUtil.String(args, "candidate_path", "").Trim();
            bool referenceCacheHit;
            bool candidateCacheHit = false;
            ReferenceStyleSnapshot reference = ReadReferenceSnapshot(referencePath, out referenceCacheHit);
            ReferenceStyleSnapshot candidate;
            string scope;
            if (candidatePath.Length == 0)
            {
                if (document == null)
                    throw new InvalidOperationException("当前没有可比较的 ArcMap 文档。");
                candidate = InspectCurrentSnapshot(document);
                scope = "reference-vs-current-memory";
            }
            else
            {
                candidatePath = ValidateReferencePath(candidatePath);
                candidate = ReadReferenceSnapshot(candidatePath, out candidateCacheHit);
                scope = "two-mxd-files";
            }
            bool deduplicate = JsonUtil.Bool(args, "deduplicate_overlaps", false);
            bool compareDataSources = JsonUtil.Bool(args, "compare_data_sources", false);
            ReferenceStyleDiffReport report = ReferenceStyleDiff.Compare(
                reference, candidate, deduplicate, compareDataSources);
            Dictionary<string, object> result = report.ToDictionary();
            result["comparison_scope"] = scope;
            result["reference_path"] = referencePath;
            result["candidate_path"] = candidatePath;
            result["deduplicate_overlaps"] = deduplicate;
            result["compare_data_sources"] = compareDataSources;
            result["reference_cache_hit"] = referenceCacheHit;
            result["candidate_cache_hit"] = candidateCacheHit;
            result["read_only"] = true;
            result["current_document_modified"] = false;
            result["reference_file_modified"] = false;
            result["candidate_file_modified"] = false;
            return result;
        }

        // A layout application reads the same typed snapshot inside ArcMap.
        // This avoids sending large Base64 payloads through the 1 MB local
        // bridge and keeps one definition of reference layout values.
        public static string ValidateReferencePath(string rawPath)
        {
            string path = (rawPath ?? "").Trim().Trim('"');
            if (String.IsNullOrWhiteSpace(path))
                throw new ArgumentException("reference_path 不能为空。");
            try { path = System.IO.Path.GetFullPath(path); }
            catch (Exception ex) { throw new ArgumentException("路径无效: " + path, ex); }
            if (!String.Equals(System.IO.Path.GetExtension(path), ".mxd", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("参考文件仅接受 .mxd 文件。");
            if (!File.Exists(path))
                throw new FileNotFoundException("MXD 文件不存在", path);
            return path;
        }

        public static ReferenceStyleSnapshot ReadReferenceSnapshot(string path)
        {
            bool cacheHit;
            return ReadReferenceSnapshot(path, out cacheHit);
        }

        public static ReferenceStyleSnapshot ReadReferenceSnapshot(string path,
            out bool cacheHit)
        {
            string checkedPath = ValidateReferencePath(path);
            return ReferenceSnapshotCache.GetOrCreate(checkedPath,
                delegate { return OpenReferenceSnapshot(checkedPath); }, out cacheHit);
        }

        private static ReferenceStyleSnapshot OpenReferenceSnapshot(string path)
        {
            IMapDocument mapDocument = new MapDocumentClass();
            try
            {
                mapDocument.Open(path, "");
                return ReadSnapshot(path, mapDocument);
            }
            finally
            {
                try { mapDocument.Close(); } catch { }
                if (Marshal.IsComObject(mapDocument))
                    Marshal.ReleaseComObject(mapDocument);
            }
        }

        // Capture the same typed values for the whole current in-memory document,
        // so reference/candidate comparisons never depend on differently shaped JSON.
        public static ReferenceStyleSnapshot InspectCurrentSnapshot(IMxDocument document)
        {
            if (document == null)
                throw new InvalidOperationException("当前没有可读取的 ArcMap 文档。");
            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot();
            if (document.PageLayout != null)
                ReadPageLayout(document.PageLayout, snapshot, false);
            IMap map = document.FocusMap;
            if (map != null)
            {
                ReferenceDataFrameStyle frame = new ReferenceDataFrameStyle
                {
                    Index = 0,
                    Name = map.Name,
                    SpatialReference = map.SpatialReference == null ? "未定义" : map.SpatialReference.Name
                };
                for (int layerIndex = 0; layerIndex < map.LayerCount; layerIndex++)
                    AddLayer(map.get_Layer(layerIndex), layerIndex.ToString(CultureInfo.InvariantCulture), frame, snapshot);
                frame.LayerCount = frame.Layers.Count;
                snapshot.DataFrames.Add(frame);
            }
            return snapshot;
        }

        // Read the CURRENT in-memory layout, not the base MXD on disk.
        public static Dictionary<string, object> InspectCurrentLayoutStyle(IMxDocument document)
        {
            if (document == null || document.PageLayout == null)
                throw new InvalidOperationException("当前文档没有可用的布局视图。");
            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot();
            ReadPageLayout(document.PageLayout, snapshot, false);
            List<object> elements = new List<object>();
            foreach (ReferenceLayoutElementStyle element in snapshot.LayoutElements)
                elements.Add(element.ToVerificationDictionary());
            return new Dictionary<string, object>
            {
                { "page_width", ReferenceStyleSnapshot.Round(snapshot.PageWidth) },
                { "page_height", ReferenceStyleSnapshot.Round(snapshot.PageHeight) },
                { "page_units", snapshot.PageUnits ?? "" },
                { "active_map_name", document.FocusMap == null ? "" : document.FocusMap.Name },
                { "layout_element_count", elements.Count },
                { "layout_elements", elements },
                { "layout_overlaps", LayoutOverlapResolver.Analyze(snapshot.LayoutElements).ToDictionary() },
                { "read_only", true },
                { "note", "本结果来自当前 ArcMap 内存中的 PageLayout；不是磁盘基准 MXD。" }
            };
        }

        // Reuse the exact same read-only extraction for a layer in the current
        // document, so apply -> read-back comparisons use one definition of
        // renderer / symbol / label / transparency values.
        public static Dictionary<string, object> InspectCurrentLayerStyle(ILayer layer)
        {
            if (layer == null)
                return null;
            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot();
            ReferenceDataFrameStyle frame = new ReferenceDataFrameStyle();
            AddLayer(layer, "0", frame, snapshot);
            if (frame.Layers.Count == 0)
                return null;
            Dictionary<string, object> result = frame.Layers[0].ToDictionary();
            result["unsupported_renderer_count"] = snapshot.UnsupportedRendererCount;
            result["read_only"] = true;
            return result;
        }

        private static ReferenceStyleSnapshot ReadSnapshot(string path, IMapDocument mapDocument)
        {
            FileInfo info = new FileInfo(path);
            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot
            {
                Path = path,
                SizeBytes = info.Length,
                LastWriteTime = info.LastWriteTime.ToString("s", CultureInfo.InvariantCulture)
            };
            ReadPageLayout(mapDocument.PageLayout, snapshot, true);
            for (int mapIndex = 0; mapIndex < mapDocument.MapCount; mapIndex++)
            {
                IMap map = mapDocument.get_Map(mapIndex);
                ReferenceDataFrameStyle frame = new ReferenceDataFrameStyle
                {
                    Index = mapIndex,
                    Name = map.Name,
                    SpatialReference = map.SpatialReference == null ? "未定义" : map.SpatialReference.Name
                };
                for (int layerIndex = 0; layerIndex < map.LayerCount; layerIndex++)
                    AddLayer(map.get_Layer(layerIndex), layerIndex.ToString(CultureInfo.InvariantCulture), frame, snapshot);
                frame.LayerCount = frame.Layers.Count;
                snapshot.DataFrames.Add(frame);
            }
            return snapshot;
        }

        private static void ReadPageLayout(IPageLayout pageLayout,
            ReferenceStyleSnapshot snapshot, bool captureNativePayload)
        {
            if (pageLayout == null)
                return;
            double width;
            double height;
            pageLayout.Page.QuerySize(out width, out height);
            snapshot.PageWidth = width;
            snapshot.PageHeight = height;
            snapshot.PageUnits = pageLayout.Page.Units.ToString();

            IGraphicsContainer container = (IGraphicsContainer)pageLayout;
            container.Reset();
            IElement element;
            while ((element = container.Next()) != null)
            {
                if (snapshot.LayoutElements.Count >= MaxLayoutElements)
                    break;
                snapshot.LayoutElements.Add(ReadLayoutElement(element, captureNativePayload));
            }
        }

        private static ReferenceLayoutElementStyle ReadLayoutElement(IElement element,
            bool captureNativePayload)
        {
            ReferenceLayoutElementStyle style = new ReferenceLayoutElementStyle
            {
                Name = ElementName(element),
                ElementType = ElementTypeName(element)
            };
            if (element.Geometry != null)
            {
                IPoint point = element.Geometry as IPoint;
                if (point != null)
                {
                    style.GeometryKind = "point";
                    style.HasBounds = true;
                    style.XMin = point.X;
                    style.YMin = point.Y;
                    style.XMax = point.X;
                    style.YMax = point.Y;
                }
                else if (element.Geometry.Envelope != null)
                {
                    IEnvelope bounds = element.Geometry.Envelope;
                    style.GeometryKind = "envelope";
                    style.HasBounds = true;
                    style.XMin = bounds.XMin;
                    style.YMin = bounds.YMin;
                    style.XMax = bounds.XMax;
                    style.YMax = bounds.YMax;
                }
            }
            ITextElement textElement = element as ITextElement;
            if (textElement != null)
            {
                style.Text = textElement.Text ?? "";
                if (textElement.Symbol != null)
                {
                    style.FontSize = textElement.Symbol.Size;
                    style.Color = ColorToHex(textElement.Symbol.Color);
                }
            }
            IMapFrame mapFrame = element as IMapFrame;
            if (mapFrame != null)
            {
                if (mapFrame.Map != null)
                    style.MapName = mapFrame.Map.Name;
                style.HasMapScale = true;
                style.MapScale = mapFrame.MapScale;
                return style;
            }

            IMapSurroundFrame surroundFrame = element as IMapSurroundFrame;
            if (surroundFrame != null)
            {
                try { style.MapFrameAssociated = surroundFrame.MapFrame != null; }
                catch { style.MapFrameAssociated = false; }
                IMapSurround surround = surroundFrame.MapSurround;
                if (surround != null)
                {
                    style.MapSurroundName = surround.Name ?? "";
                    style.IsLegend = surround is ILegend;
                    if (style.IsLegend)
                        style.MapSurroundKind = "legend";
                    else if (surround is IScaleBar)
                        style.MapSurroundKind = "scale-bar";
                    else if (surround is INorthArrow)
                        style.MapSurroundKind = "north-arrow";
                    if (surround.Map != null)
                        style.MapName = surround.Map.Name;
                    else if (surroundFrame.MapFrame != null && surroundFrame.MapFrame.Map != null)
                        style.MapName = surroundFrame.MapFrame.Map.Name;
                }
                else if (surroundFrame.MapFrame != null && surroundFrame.MapFrame.Map != null)
                    style.MapName = surroundFrame.MapFrame.Map.Name;
            }
            if (!captureNativePayload)
                return style;

            // MapFrame has a live map back-reference, so it is never persisted.
            // A MapSurroundFrame also points back to its own MapFrame; saving
            // the live object directly can recurse. ObjectCopy produces a
            // detached deep copy whose native state is safe to persist.
            string classId;
            string payload;
            string error;
            if (ArcObjectPayload.TryWriteSafeCopy(element,
                out classId, out payload, out error))
            {
                style.NativeClassId = classId;
                style.NativePayload = payload;
            }
            else
                style.NativeError = error;
            return style;
        }

        internal static ReferenceLayoutElementStyle ReadCurrentLayoutElement(IElement element)
        {
            return ReadLayoutElement(element, false);
        }

        private static string ElementName(IElement element)
        {
            IElementProperties properties = element as IElementProperties;
            return properties == null ? "" : properties.Name ?? "";
        }

        // COM proxies report their class name as __ComObject, which is not
        // informative. Derive the element type from the interfaces it supports.
        private static string ElementTypeName(IElement element)
        {
            if (element is IMapFrame) return "MapFrame";
            if (element is IMapSurroundFrame) return "MapSurroundFrame";
            if (element is ITextElement) return "TextElement";
            if (element is IPictureElement) return "PictureElement";
            if (element is IMarkerElement) return "MarkerElement";
            if (element is ILineElement) return "LineElement";
            if (element is IPolygonElement) return "PolygonElement";
            return "Element";
        }

        private static void AddLayer(ILayer layer, string path, ReferenceDataFrameStyle frame,
            ReferenceStyleSnapshot snapshot)
        {
            if (layer == null)
                return;
            ReferenceLayerStyle style = new ReferenceLayerStyle
            {
                Name = layer.Name ?? "",
                Path = path,
                Type = LayerTypeName(layer),
                Visible = layer.Visible,
                IsGroup = layer is IGroupLayer
            };
            style.DataSource = LayerDataSource(layer);
            ILayerEffects effects = layer as ILayerEffects;
            if (effects != null && effects.SupportsTransparency)
                style.Transparency = effects.Transparency;

            ICompositeLayer composite = layer as ICompositeLayer;
            if (composite != null)
            {
                for (int index = 0; index < composite.Count; index++)
                    AddLayer(composite.get_Layer(index), path + "/" + index.ToString(CultureInfo.InvariantCulture),
                        frame, snapshot);
                frame.Layers.Add(style);
                return;
            }

            IFeatureLayer featureLayer = layer as IFeatureLayer;
            if (featureLayer != null && featureLayer.FeatureClass != null)
            {
                style.GeometryType = featureLayer.FeatureClass.ShapeType.ToString();
                style.Renderer = ReadRenderer(layer, featureLayer, snapshot);
                style.Labels = ReadLabels(layer, featureLayer);
            }
            else if (layer is IRasterLayer)
            {
                style.Renderer = ReadRasterRenderer((IRasterLayer)layer, snapshot);
            }
            frame.Layers.Add(style);
        }

        // Only the stretch-color-ramp raster renderer is read. Anything else
        // keeps an explicit unsupported reason: a raster layer must never be
        // reported as replicated when its colour ramp was not captured.
        private static ReferenceRendererStyle ReadRasterRenderer(IRasterLayer rasterLayer,
            ReferenceStyleSnapshot snapshot)
        {
            ReferenceRendererStyle result = new ReferenceRendererStyle { RendererType = "raster" };
            try
            {
                IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;
                result.BandCount = bands == null ? 0 : bands.Count;
            }
            catch { }

            IRasterRenderer renderer = null;
            try { renderer = rasterLayer.Renderer; }
            catch { }
            if (renderer == null)
            {
                snapshot.UnsupportedRendererCount++;
                result.RasterRendererKind = "none";
                result.UnsupportedReason = "栅格图层没有可读取的 renderer，保持原显示不变。";
                return result;
            }

            IRasterStretchColorRampRenderer stretchRenderer =
                renderer as IRasterStretchColorRampRenderer;
            if (stretchRenderer == null)
            {
                IRasterClassifyColorRampRenderer classifyRenderer =
                    renderer as IRasterClassifyColorRampRenderer;
                if (classifyRenderer != null)
                    return ReadClassifyRenderer(rasterLayer, classifyRenderer, result, snapshot);

                snapshot.UnsupportedRendererCount++;
                result.RasterRendererKind = RasterRendererKindName(renderer);
                result.UnsupportedReason = "本版只读取与写入拉伸色带（stretch-color-ramp）与分级色带（classify-color-ramp）栅格 renderer；" +
                    "当前为 " + result.RasterRendererKind + "，保持原显示不变。";
                return result;
            }

            result.RasterRendererKind = "stretch-color-ramp";
            try { result.BandIndex = stretchRenderer.BandIndex; }
            catch { }

            IRasterStretch stretch = renderer as IRasterStretch;
            if (stretch != null)
            {
                try { result.StretchType = stretch.StretchType.ToString(); }
                catch { }
                try { result.HasInvert = true; result.Invert = stretch.Invert; }
                catch { }
                try { result.HasStandardDeviations = true; result.StandardDeviations = stretch.StandardDeviationsParam; }
                catch { }
            }

            try
            {
                IColorRamp ramp = stretchRenderer.ColorRamp;
                result.ColorRampKind = ColorRampKindName(ramp);
                string rampError;
                result.ColorRampColors = ReadColorRampColors(ramp, out rampError);
                result.ColorRampError = rampError;
            }
            catch (Exception ex)
            {
                result.ColorRampError = "色带读取异常: " + ex.GetBaseException().Message;
            }

            if (String.IsNullOrEmpty(result.StretchType))
            {
                snapshot.UnsupportedRendererCount++;
                result.UnsupportedReason = "栅格拉伸类型未能读取，不猜测拉伸方式，保持原显示不变。";
            }
            else if (result.ColorRampColors.Count < 2)
            {
                snapshot.UnsupportedRendererCount++;
                result.UnsupportedReason = "栅格色带颜色未能读取（" +
                    (String.IsNullOrEmpty(result.ColorRampKind) ? "unknown" : result.ColorRampKind) +
                    "），不猜测色带，保持原显示不变。" +
                    (String.IsNullOrEmpty(result.ColorRampError) ? "" : "诊断: " + result.ColorRampError);
            }
            return result;
        }

        private static string RasterRendererKindName(IRasterRenderer renderer)
        {
            if (renderer is IRasterRGBRenderer) return "rgb";
            if (renderer is IRasterUniqueValueRenderer) return "unique-value";
            if (renderer is IRasterClassifyColorRampRenderer) return "classify-color-ramp";
            if (renderer is IRasterDiscreteColorRenderer) return "discrete-color";
            return "other";
        }

        // A classified raster renderer exposes per-class upper breaks, labels and
        // symbols. Every class must resolve to a colour, otherwise the renderer
        // stays unsupported instead of being guessed.
        private static ReferenceRendererStyle ReadClassifyRenderer(IRasterLayer rasterLayer,
            IRasterClassifyColorRampRenderer classify, ReferenceRendererStyle result,
            ReferenceStyleSnapshot snapshot)
        {
            result.RasterRendererKind = "classify-color-ramp";
            int count = 0;
            try { count = classify.ClassCount; }
            catch { }
            result.ClassCount = count;
            try
            {
                result.HasSortClassesAscending = true;
                result.SortClassesAscending = classify.SortClassesAscending;
            }
            catch { }

            for (int index = 0; index < count && index < MaxRendererClasses; index++)
            {
                ReferenceSymbolStyle symbol = new ReferenceSymbolStyle
                {
                    SymbolType = "raster-class",
                    GeometryType = "raster"
                };
                try
                {
                    symbol.HasBreakValue = true;
                    symbol.BreakValue = classify.get_Break(index);
                }
                catch (Exception ex)
                {
                    symbol.NativeError = "读取分级断点失败: " + ex.GetBaseException().Message;
                }
                try { symbol.Label = classify.get_Label(index) ?? ""; }
                catch { }
                string diagnostic;
                symbol.Color = RasterSymbolColor.Read(classify.get_Symbol(index), out diagnostic);
                if (!String.IsNullOrEmpty(diagnostic))
                    symbol.NativeError = diagnostic;
                result.Symbols.Add(symbol);
                snapshot.ExtractedSymbolCount++;
            }

            // The first class lower bound is the data minimum. Only already
            // computed statistics are read; nothing is written to the raster.
            try
            {
                IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;
                if (bands != null && bands.Count > 0)
                {
                    IRasterBand band = bands.Item(0);
                    IRasterStatistics statistics = band == null ? null : band.Statistics;
                    if (statistics != null && statistics.IsValid)
                    {
                        result.HasMinimumBreak = true;
                        result.MinimumBreak = statistics.Minimum;
                    }
                }
            }
            catch { }

            if (count == 0)
            {
                snapshot.UnsupportedRendererCount++;
                result.UnsupportedReason = "分级色带 renderer 的分级数为 0，无法复刻。";
            }
            else if (result.Symbols.Count < count)
            {
                snapshot.UnsupportedRendererCount++;
                result.UnsupportedReason = "分级色带 renderer 只解析到 " + result.Symbols.Count +
                    " / " + count + " 个分级。";
            }
            else
            {
                foreach (ReferenceSymbolStyle symbol in result.Symbols)
                {
                    if (String.IsNullOrEmpty(symbol.Color))
                    {
                        snapshot.UnsupportedRendererCount++;
                        result.UnsupportedReason = "分级色带 renderer 存在无法解析颜色的分级符号，不猜测颜色。";
                        break;
                    }
                }
            }
            return result;
        }

        private static string ColorRampKindName(IColorRamp ramp)
        {
            if (ramp == null) return "";
            if (ramp is IAlgorithmicColorRamp) return "algorithmic";
            if (ramp is IMultiPartColorRamp) return "multi-part";
            if (ramp is IPresetColorRamp) return "preset";
            if (ramp is IRandomColorRamp) return "random";
            return "other";
        }

        // Algorithmic ramps expose their exact endpoints, which round-trips with
        // the writer. Multi-part ramps are read part by part; any other ramp
        // kind is sampled through IColorRamp so a bounded, honest colour list
        // is still produced. Every failure is recorded instead of guessed.
        private static List<string> ReadColorRampColors(IColorRamp ramp, out string error)
        {
            List<string> colors = new List<string>();
            error = "";
            if (ramp == null)
            {
                error = "色带为空";
                return colors;
            }
            IAlgorithmicColorRamp algorithmic = ramp as IAlgorithmicColorRamp;
            if (algorithmic != null)
            {
                AddRampColor(colors, algorithmic.FromColor);
                AddRampColor(colors, algorithmic.ToColor);
                return colors;
            }

            IMultiPartColorRamp multi = ramp as IMultiPartColorRamp;
            if (multi != null)
            {
                int parts = 0;
                try
                {
                    // IMultiPartColorRamp exposes get_Ramp(index) but no count;
                    // probe a bounded number of parts and stop at the first miss.
                    for (int index = 0; index < 8; index++)
                    {
                        IColorRamp part;
                        try { part = multi.get_Ramp(index); }
                        catch { break; }
                        if (part == null)
                            break;
                        parts++;
                        IAlgorithmicColorRamp partAlgorithmic = part as IAlgorithmicColorRamp;
                        if (partAlgorithmic == null)
                            continue;
                        AddRampColor(colors, partAlgorithmic.FromColor);
                        AddRampColor(colors, partAlgorithmic.ToColor);
                        if (colors.Count >= 8)
                            break;
                    }
                    if (colors.Count >= 2)
                        return colors;
                    error = "multi-part 分段端点不足 2 个（parts=" + parts + "）";
                }
                catch (Exception ex)
                {
                    error = "multi-part: " + ex.GetBaseException().Message;
                }
            }

            try
            {
                int size = ramp.Size;
                if (size > 0)
                {
                    int step = Math.Max(1, size / 8);
                    for (int index = 0; index < size && colors.Count < 8; index += step)
                        AddRampColor(colors, ramp.get_Color(index));
                }
                if (colors.Count >= 2)
                    return colors;
                error = error.Length == 0 ? "采样颜色不足 2 个（size=" + size + "）" : error;
            }
            catch (Exception ex)
            {
                error = (error.Length == 0 ? "" : error + "；") +
                    "sample: " + ex.GetBaseException().Message;
            }

            try
            {
                bool created;
                ramp.CreateRamp(out created);
                int size = ramp.Size;
                if (size > 0)
                {
                    int step = Math.Max(1, size / 8);
                    for (int index = 0; index < size && colors.Count < 8; index += step)
                        AddRampColor(colors, ramp.get_Color(index));
                }
                if (colors.Count < 2)
                    error = (error.Length == 0 ? "" : error + "；") +
                        "create+sample 颜色不足 2 个（size=" + size + "，created=" + created + "）";
            }
            catch (Exception ex)
            {
                error = (error.Length == 0 ? "" : error + "；") +
                    "create+sample: " + ex.GetBaseException().Message;
            }
            return colors;
        }

        private static void AddRampColor(List<string> colors, IColor color)
        {
            if (color == null)
                return;
            try
            {
                string hex = ArcObjectPayload.ColorToHex(color);
                if (!String.IsNullOrEmpty(hex) && !colors.Contains(hex))
                    colors.Add(hex);
            }
            catch { }
        }

        private static string LayerTypeName(ILayer layer)
        {
            if (layer is IGroupLayer) return "group";
            if (layer is IFeatureLayer) return "feature";
            if (layer is IRasterLayer) return "raster";
            return layer.GetType().Name;
        }

        private static string LayerDataSource(ILayer layer)
        {
            try
            {
                IDataLayer dataLayer = layer as IDataLayer;
                if (dataLayer == null || dataLayer.DataSourceName == null)
                    return "";
                IName name = (IName)dataLayer.DataSourceName;
                return name == null ? "" : name.NameString ?? "";
            }
            catch
            {
                return "";
            }
        }

        private static ReferenceRendererStyle ReadRenderer(ILayer layer, IFeatureLayer featureLayer,
            ReferenceStyleSnapshot snapshot)
        {
            IGeoFeatureLayer geoLayer = layer as IGeoFeatureLayer;
            if (geoLayer == null || geoLayer.Renderer == null)
                return UnsupportedRenderer("未读取到矢量 renderer。", snapshot);
            IFeatureRenderer renderer = geoLayer.Renderer;

            ISimpleRenderer simple = renderer as ISimpleRenderer;
            if (simple != null)
            {
                ReferenceRendererStyle result = new ReferenceRendererStyle
                {
                    RendererType = "simple",
                    ClassCount = 1
                };
                ReferenceSymbolStyle symbol = DescribeSymbol(simple.Symbol);
                if (symbol != null)
                {
                    symbol.GeometryType = GeometryName(featureLayer);
                    result.Symbols.Add(symbol);
                    snapshot.ExtractedSymbolCount++;
                }
                return result;
            }

            IUniqueValueRenderer unique = renderer as IUniqueValueRenderer;
            if (unique != null)
            {
                ReferenceRendererStyle result = new ReferenceRendererStyle
                {
                    RendererType = "unique-values",
                    ClassCount = unique.ValueCount
                };
                if (unique.FieldCount > 0)
                    result.Field = unique.get_Field(0);
                if (unique.ValueCount > MaxRendererClasses)
                    result.UnsupportedReason = "唯一值超过 " + MaxRendererClasses + " 个，仅返回前 " + MaxRendererClasses + " 个。";
                int limit = Math.Min(unique.ValueCount, MaxRendererClasses);
                for (int index = 0; index < limit; index++)
                {
                    string value = unique.get_Value(index);
                    ReferenceSymbolStyle symbol = DescribeSymbol(unique.get_Symbol(value));
                    if (symbol == null)
                        continue;
                    symbol.GeometryType = GeometryName(featureLayer);
                    symbol.Value = value ?? "";
                    symbol.Label = SafeText(unique.get_Label(value));
                    result.Symbols.Add(symbol);
                    snapshot.ExtractedSymbolCount++;
                }
                return result;
            }

            IClassBreaksRenderer classBreaks = renderer as IClassBreaksRenderer;
            if (classBreaks != null)
            {
                ReferenceRendererStyle result = new ReferenceRendererStyle
                {
                    RendererType = "class-breaks",
                    Field = classBreaks.Field ?? "",
                    ClassCount = classBreaks.BreakCount,
                    MinimumBreak = classBreaks.MinimumBreak,
                    HasMinimumBreak = true
                };
                if (classBreaks.BreakCount > MaxRendererClasses)
                    result.UnsupportedReason = "分级数超过 " + MaxRendererClasses + "，仅返回前 " + MaxRendererClasses + " 个。";
                int limit = Math.Min(classBreaks.BreakCount, MaxRendererClasses);
                for (int index = 0; index < limit; index++)
                {
                    ReferenceSymbolStyle symbol = DescribeSymbol(classBreaks.get_Symbol(index));
                    if (symbol == null)
                        continue;
                    symbol.GeometryType = GeometryName(featureLayer);
                    symbol.Value = index.ToString(CultureInfo.InvariantCulture);
                    symbol.Label = SafeText(classBreaks.get_Label(index));
                    symbol.HasBreakValue = true;
                    symbol.BreakValue = classBreaks.get_Break(index);
                    result.Symbols.Add(symbol);
                    snapshot.ExtractedSymbolCount++;
                }
                return result;
            }

            return UnsupportedRenderer("未支持的 renderer 类型: " + renderer.GetType().Name, snapshot);
        }

        private static ReferenceRendererStyle UnsupportedRenderer(string reason, ReferenceStyleSnapshot snapshot)
        {
            snapshot.UnsupportedRendererCount++;
            return new ReferenceRendererStyle
            {
                RendererType = "unsupported",
                UnsupportedReason = reason
            };
        }

        private static List<ReferenceLabelStyle> ReadLabels(ILayer layer, IFeatureLayer featureLayer)
        {
            List<ReferenceLabelStyle> labels = new List<ReferenceLabelStyle>();
            IGeoFeatureLayer geoLayer = layer as IGeoFeatureLayer;
            if (geoLayer == null)
                return labels;
            IAnnotateLayerPropertiesCollection collection = geoLayer.AnnotationProperties;
            if (collection == null || collection.Count == 0)
                return labels;
            int limit = Math.Min(collection.Count, MaxLabelClasses);
            for (int index = 0; index < limit; index++)
            {
                IAnnotateLayerProperties properties;
                IElementCollection placed;
                IElementCollection unplaced;
                collection.QueryItem(index, out properties, out placed, out unplaced);
                if (properties == null)
                    continue;
                ReferenceLabelStyle label = new ReferenceLabelStyle
                {
                    Enabled = properties.DisplayAnnotation,
                    ClassName = SafeText(properties.Class),
                    WhereClause = SafeText(properties.WhereClause)
                };
                string nativeClassId;
                string nativePayload;
                string nativeError;
                if (ArcObjectPayload.TryWrite(properties, out nativeClassId,
                    out nativePayload, out nativeError))
                {
                    label.NativeClassId = nativeClassId;
                    label.NativePayload = nativePayload;
                }
                else
                    label.NativeError = nativeError;
                ILabelEngineLayerProperties engine = properties as ILabelEngineLayerProperties;
                if (engine != null)
                {
                    label.Expression = SafeText(engine.Expression);
                    label.Field = FieldFromExpression(label.Expression);
                    if (engine.Symbol != null)
                    {
                        label.FontSize = engine.Symbol.Size;
                        label.Color = ColorToHex(engine.Symbol.Color);
                    }
                }
                labels.Add(label);
            }
            return labels;
        }

        private static string FieldFromExpression(string expression)
        {
            string value = expression ?? "";
            int start = value.IndexOf('[');
            int end = value.IndexOf(']');
            if (start >= 0 && end > start + 1)
                return value.Substring(start + 1, end - start - 1).Trim();
            return "";
        }

        private static ReferenceSymbolStyle DescribeSymbol(ISymbol symbol)
        {
            if (symbol == null)
                return null;
            ReferenceSymbolStyle style = new ReferenceSymbolStyle();
            string nativeClassId;
            string nativePayload;
            string nativeError;
            if (ArcObjectPayload.TryWrite(symbol, out nativeClassId, out nativePayload, out nativeError))
            {
                style.NativeClassId = nativeClassId;
                style.NativePayload = nativePayload;
            }
            else
                style.NativeError = nativeError;
            style.SymbolType = ArcObjectPayload.SymbolFamily(symbol);

            ICharacterMarkerSymbol characterMarker = symbol as ICharacterMarkerSymbol;
            if (characterMarker != null)
            {
                style.Color = ArcObjectPayload.ColorToHex(characterMarker.Color);
                style.HasSize = true;
                style.Size = characterMarker.Size;
                return style;
            }

            ISimpleMarkerSymbol marker = symbol as ISimpleMarkerSymbol;
            if (marker != null)
            {
                style.SymbolType = "simple-marker";
                style.Color = ColorToHex(marker.Color);
                style.HasSize = true;
                style.Size = marker.Size;
                return style;
            }

            ISimpleLineSymbol line = symbol as ISimpleLineSymbol;
            if (line != null)
            {
                style.SymbolType = "line";
                style.Color = ColorToHex(line.Color);
                style.HasSize = true;
                style.Size = line.Width;
                return style;
            }

            ISimpleFillSymbol fill = symbol as ISimpleFillSymbol;
            if (fill != null)
            {
                style.SymbolType = "fill";
                style.Color = ColorToHex(fill.Color);
                ISimpleLineSymbol outline = fill.Outline as ISimpleLineSymbol;
                if (outline != null)
                {
                    style.HasOutlineWidth = true;
                    style.OutlineColor = ColorToHex(outline.Color);
                    style.OutlineWidth = outline.Width;
                }
                return style;
            }

            // Composite/cartographic objects are not reduced to a guessed
            // simple symbol. The native payload remains authoritative; these
            // readable values are only used for reporting and verification.
            ILineSymbol genericLine = symbol as ILineSymbol;
            if (genericLine != null)
            {
                style.SymbolType = ArcObjectPayload.SymbolFamily(symbol);
                style.Color = ColorToHex(genericLine.Color);
                style.HasSize = true;
                style.Size = genericLine.Width;
                return style;
            }
            IMarkerSymbol genericMarker = symbol as IMarkerSymbol;
            if (genericMarker != null)
            {
                style.SymbolType = ArcObjectPayload.SymbolFamily(symbol);
                style.Color = ColorToHex(genericMarker.Color);
                style.HasSize = true;
                style.Size = genericMarker.Size;
                return style;
            }
            IFillSymbol genericFill = symbol as IFillSymbol;
            if (genericFill != null)
            {
                style.SymbolType = ArcObjectPayload.SymbolFamily(symbol);
                style.Color = ColorToHex(genericFill.Color);
                ILineSymbol outline = genericFill.Outline as ILineSymbol;
                if (outline != null)
                {
                    style.HasOutlineWidth = true;
                    style.OutlineColor = ColorToHex(outline.Color);
                    style.OutlineWidth = outline.Width;
                }
                return style;
            }

            ITextSymbol text = symbol as ITextSymbol;
            if (text != null)
            {
                style.SymbolType = "text";
                style.Color = ColorToHex(text.Color);
                style.HasSize = true;
                style.Size = text.Size;
                return style;
            }

            style.SymbolType = "unsupported";
            style.Label = "未支持的符号类型";
            return style;
        }

        private static string GeometryName(IFeatureLayer featureLayer)
        {
            if (featureLayer == null || featureLayer.FeatureClass == null)
                return "";
            return featureLayer.FeatureClass.ShapeType.ToString();
        }

        private static string SafeText(object value)
        {
            return value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static string ColorToHex(IColor color)
        {
            if (color == null)
                return "";
            int rgb = color.RGB;
            int red = rgb & 0xFF;
            int green = (rgb >> 8) & 0xFF;
            int blue = (rgb >> 16) & 0xFF;
            StringBuilder builder = new StringBuilder(7);
            builder.Append('#');
            builder.Append(red.ToString("X2", CultureInfo.InvariantCulture));
            builder.Append(green.ToString("X2", CultureInfo.InvariantCulture));
            builder.Append(blue.ToString("X2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }
    }
}
