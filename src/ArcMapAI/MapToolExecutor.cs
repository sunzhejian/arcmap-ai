using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Path = System.IO.Path;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.DataSourcesFile;
using ESRI.ArcGIS.DataSourcesGDB;
using ESRI.ArcGIS.DataSourcesRaster;
using ESRI.ArcGIS.Display;
using ESRI.ArcGIS.esriSystem;
using ESRI.ArcGIS.Framework;
using ESRI.ArcGIS.Geodatabase;
using ESRI.ArcGIS.Geometry;
using ESRI.ArcGIS.Output;

namespace ArcMapAI
{
    internal sealed partial class MapToolExecutor
    {
        private static readonly string[] CategoricalPalette =
        {
            "#1B9E77", "#D95F02", "#7570B3", "#E7298A",
            "#66A61E", "#E6AB02", "#A6761D", "#666666"
        };

        // Agent tool rounds can invoke several map-changing tools back to back.
        // Only the outermost scope may flush; an inner scope must not clear or
        // prematurely finish its parent's pending refresh.
        private static readonly object BatchSync = new object();
        private static int _batchDepth;
        private static bool _batchRefreshPending;
        private static IMxDocument _batchDocument;

        public sealed class BatchScope : IDisposable
        {
            private bool _disposed;

            public BatchScope()
            {
                BeginBatch();
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                EndBatch();
            }
        }

        public object Execute(string tool, IDictionary<string, object> args)
        {
            // Keep per-call accounting in memory. Writing one synchronous log
            // line to disk for every tool call was measurable UI-thread I/O.
            Stopwatch watch = Stopwatch.StartNew();
            string outcome = "failed";
            try
            {
                object result = ExecuteCore(tool, args);
                outcome = ToolExecutionTrace.ClassifyOutcome(true, result);
                return result;
            }
            finally
            {
                watch.Stop();
                double elapsed = watch.Elapsed.TotalMilliseconds;
                ToolPerformanceStats.Record(tool, elapsed, outcome);
                if (outcome != "done" || elapsed >= ToolPerformanceStats.SlowCallMilliseconds)
                {
                    AppLog.Info("tool", tool + " outcome=" + outcome + " " +
                        elapsed.ToString("0.0", CultureInfo.InvariantCulture) + "ms");
                }
            }
        }

        private object ExecuteCore(string tool, IDictionary<string, object> args)
        {
            IMxDocument document = FileTools.RunsWithoutDocument(tool) ? null : RequireDocument();
            switch (tool)
            {
                case "list_directory": return FileTools.ListDirectory(args);
                case "read_text_file": return FileTools.ReadTextFile(args);
                case "inspect_mxd": return FileTools.InspectMxd(args);
                case "inspect_mxd_style": return MxdStyleReader.InspectMxdStyle(args);
                case "inspect_map_image": return MapImageAnalysis.Inspect(args);
                case "compare_map_images": return MapImageAnalysis.Compare(args);
                case "compare_mxd_style": return MxdStyleReader.CompareMxdStyle(document, args);
                case "apply_reference_layer_style": return ApplyReferenceLayerStyle(document, args);
                case "apply_reference_layout": return ApplyReferenceLayout(document, args);
                case "get_layout_style": return GetLayoutStyle(document);
                case "open_mxd": return FileTools.OpenMxd(args);
                case "copy_file": return FileTools.CopyFile(args);
                case "delete_file": return FileTools.DeleteFile(args);
                case "get_cartography_guidelines": return CartographyGuidelines.Snapshot();
                case "get_map_info": return GetMapInfo(document);
                case "get_layer_spatial_info": return GetLayerSpatialInfo(document, Required(args, "layer"));
                case "list_layers": return ListLayers(document);
                case "get_layer_fields": return GetLayerFields(document, Required(args, "layer"));
                case "get_layer_style": return GetLayerStyle(document, Required(args, "layer"));
                case "zoom_to_layer": return ZoomToLayer(document, Required(args, "layer"));
                case "zoom_to_full_extent": return ZoomToFullExtent(document);
                case "zoom_to_selection": return ZoomToSelection(document);
                case "set_layer_visibility": return SetLayerVisibility(document, Required(args, "layer"), JsonUtil.Bool(args, "visible", true));
                case "set_raster_symbology": return SetRasterSymbology(document, args);
                case "set_vector_symbology": return SetVectorSymbology(document, args);
                case "set_graduated_colors": return SetGraduatedColors(document, args);
                case "set_unique_value_colors": return SetUniqueValueColors(document, args);
                case "set_layer_labels": return SetLayerLabels(document, args);
                case "compose_map_layout": return ComposeMapLayout(document, args);
                case "select_features": return SelectFeatures(document, args);
                case "clear_selection": return ClearSelection(document, JsonUtil.String(args, "layer", ""));
                case "buffer_features": return BufferFeatures(document, args);
                case "clip_features": return ClipFeatures(document, args);
                case "spatial_join_features": return SpatialJoinFeatures(document, args);
                case "add_feature_layer": return AddLayer(document, args);
                case "remove_layer": return RemoveLayer(document, Required(args, "layer"));
                case "export_map": return ExportMap(document, args);
                default: throw new ArgumentException("未知工具: " + tool);
            }
        }

        private static IMxDocument RequireDocument()
        {
            IMxDocument document = ArcMap.Document;
            if (document == null || document.FocusMap == null || document.ActiveView == null)
                throw new InvalidOperationException("ArcMap 当前没有可用地图文档。");
            return document;
        }

        public static void BeginBatch()
        {
            lock (BatchSync)
            {
                _batchDepth++;
                if (_batchDepth == 1)
                {
                    _batchRefreshPending = false;
                    _batchDocument = null;
                }
            }
        }

        public static void EndBatch()
        {
            IMxDocument document = null;
            lock (BatchSync)
            {
                if (_batchDepth <= 0)
                    return;
                _batchDepth--;
                if (_batchDepth > 0)
                    return;
                if (_batchRefreshPending)
                    document = _batchDocument;
                _batchRefreshPending = false;
                _batchDocument = null;
            }
            if (document == null)
                return;
            try
            {
                // LlmAgent resumes on ArcMap's UI synchronization context.
                RefreshDocument(document);
            }
            catch (Exception ex)
            {
                AppLog.Error("batch-refresh", ex);
            }
        }

        private static void RefreshDocument(IMxDocument document)
        {
            RefreshDocument(document, true);
        }

        private static void RefreshDocument(IMxDocument document, bool updateContents)
        {
            if (document == null)
                return;
            lock (BatchSync)
            {
                if (_batchDepth > 0)
                {
                    _batchDocument = document;
                    _batchRefreshPending = true;
                    return;
                }
            }
            if (document.ActiveView != null)
                document.ActiveView.Refresh();
            if (updateContents)
                document.UpdateContents();
        }

        private static string Required(IDictionary<string, object> args, string key)
        {
            string value = JsonUtil.String(args, key, "");
            if (String.IsNullOrWhiteSpace(value))
                throw new ArgumentException("缺少参数: " + key);
            return value.Trim();
        }

        private static object GetMapInfo(IMxDocument document)
        {
            IActiveView view = document.ActiveView;
            IMap map = document.FocusMap;
            IDocumentInfo2 documentInfo = document as IDocumentInfo2;
            return new Dictionary<string, object>
            {
                { "document", documentInfo == null ? "" : documentInfo.Path },
                { "plugin_version", ArcMapAIInfo.Version },
                { "active_view", view is IPageLayout ? "layout" : "data" },
                { "map_name", map.Name },
                { "layer_count_including_groups", GetLayers(map).Count },
                { "spatial_reference", map.SpatialReference == null ? "未定义" : map.SpatialReference.Name },
                { "extent", EnvelopeInfo(view.Extent) }
            };
        }

        // Read native dataset metadata, not the on-the-fly display projection.
        private static object GetLayerSpatialInfo(IMxDocument document, string layer)
        {
            IMap map = document.FocusMap;
            LayerEntry entry = FindLayer(map, layer);
            IFeatureLayer vector = entry.Layer as IFeatureLayer;
            IRasterLayer rasterLayer = entry.Layer as IRasterLayer;
            IGeoDataset dataset = null;
            IRasterBandCollection nativeBands = null;
            if (vector != null)
                dataset = vector.FeatureClass as IGeoDataset;
            else if (rasterLayer != null)
            {
                IRaster2 raster = rasterLayer.Raster as IRaster2;
                IRasterDataset rasterDataset = raster == null ? null : raster.RasterDataset;
                dataset = rasterDataset as IGeoDataset;
                nativeBands = rasterDataset as IRasterBandCollection;
            }
            else
                throw new ArgumentException("此检查只支持矢量或栅格图层: " + layer);

            ISpatialReference source = dataset == null ? null : dataset.SpatialReference;
            AnalysisSpatialReferenceKind kind = SpatialReferenceKind(source);
            ISpatialReference mapReference = map.SpatialReference;
            AnalysisSpatialReferenceKind mapKind = SpatialReferenceKind(mapReference);
            List<string> warnings = new List<string>();
            bool? matches = null;
            if (kind == AnalysisSpatialReferenceKind.Unknown)
                warnings.Add("未能核实源数据坐标系，不能假定单位、面积或距离。");
            else
            {
                if (mapKind != AnalysisSpatialReferenceKind.Unknown)
                {
                    matches = SpatialReferencesEqual(source, mapReference, kind, mapKind);
                    if (matches == false)
                        warnings.Add("源坐标系与地图显示坐标系不同，显示对齐不能证明数据网格一致。");
                }
                else
                    warnings.Add("地图显示坐标系未定义，不能与源坐标系比较。");
                if (kind == AnalysisSpatialReferenceKind.Geographic)
                    warnings.Add("源坐标系使用角度单位，像元大小不能直接当作米；请按分析范围选择适当的投影或测地方法。");
            }

            object cellSize = null;
            if (nativeBands != null && nativeBands.Count > 0)
            {
                IRasterProps firstBand = nativeBands.Item(0) as IRasterProps;
                IPnt cell = firstBand == null ? null : firstBand.MeanCellSize();
                if (cell != null && ValidSpatialSize(cell.X) && ValidSpatialSize(cell.Y))
                    cellSize = new Dictionary<string, object>
                    {
                        { "x", cell.X }, { "y", cell.Y }, { "band_index", 0 },
                        { "spatial_reference", SpatialReferenceSummary(firstBand.SpatialReference) }
                    };
            }
            if (rasterLayer != null && cellSize == null)
                warnings.Add("未能核实源栅格像元大小；不会以当前地图显示分辨率代替。");

            return new Dictionary<string, object>
            {
                { "layer", entry.Layer.Name }, { "path", entry.Path }, { "type", LayerType(entry.Layer) },
                { "source_spatial_reference", SpatialReferenceSummary(source) },
                { "map_spatial_reference", SpatialReferenceSummary(mapReference) },
                { "source_matches_map", matches }, { "native_cell_size", cellSize },
                { "warnings", warnings.ToArray() }
            };
        }

        private static Dictionary<string, object> SpatialReferenceSummary(ISpatialReference reference)
        {
            IProjectedCoordinateSystem projected = reference as IProjectedCoordinateSystem;
            IGeographicCoordinateSystem geographic = reference as IGeographicCoordinateSystem;
            ILinearUnit linear = projected == null ? null : projected.CoordinateUnit;
            IAngularUnit angular = geographic == null ? null : geographic.CoordinateUnit;
            ISpatialReferenceInfo info = reference as ISpatialReferenceInfo;
            double metersPerUnit = linear == null ? 0 : linear.MetersPerUnit;
            return new Dictionary<string, object>
            {
                { "name", reference == null ? null : reference.Name },
                { "kind", SpatialReferenceKind(reference).ToString().ToLowerInvariant() },
                { "wkid", info == null || info.FactoryCode <= 0 ? (int?)null : info.FactoryCode },
                { "horizontal_unit", linear != null ? linear.Name : (angular == null ? null : angular.Name) },
                { "meters_per_horizontal_unit", ValidSpatialSize(metersPerUnit) ? (double?)metersPerUnit : null }
            };
        }

        private static bool ValidSpatialSize(double value)
        {
            return value > 0 && !Double.IsInfinity(value);
        }

        private static object ListLayers(IMxDocument document)
        {
            List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>();
            foreach (LayerEntry entry in GetLayers(document.FocusMap))
            {
                IFeatureLayer featureLayer = entry.Layer as IFeatureLayer;
                rows.Add(new Dictionary<string, object>
                {
                    { "path", entry.Path },
                    { "name", entry.Layer.Name },
                    { "type", LayerType(entry.Layer) },
                    { "visible", entry.Layer.Visible },
                    { "is_group", entry.Layer is IGroupLayer },
                    { "selectable", featureLayer != null && featureLayer.Selectable }
                });
            }
            return new Dictionary<string, object> { { "layers", rows }, { "count", rows.Count } };
        }

        private static object GetLayerFields(IMxDocument document, string layer)
        {
            IFeatureLayer featureLayer = FindLayer(document.FocusMap, layer).Layer as IFeatureLayer;
            if (featureLayer == null || featureLayer.FeatureClass == null)
                throw new InvalidOperationException("该图层不是具有要素类的矢量图层: " + layer);
            List<Dictionary<string, object>> fields = new List<Dictionary<string, object>>();
            for (int i = 0; i < featureLayer.FeatureClass.Fields.FieldCount; i++)
            {
                IField field = featureLayer.FeatureClass.Fields.Field[i];
                fields.Add(new Dictionary<string, object>
                {
                    { "name", field.Name },
                    { "alias", field.AliasName },
                    { "type", field.Type.ToString() },
                    { "length", field.Length },
                    { "nullable", field.IsNullable }
                });
            }
            return new Dictionary<string, object> { { "layer", featureLayer.Name }, { "fields", fields } };
        }

        private static object ZoomToLayer(IMxDocument document, string layer)
        {
            ILayer target = FindLayer(document.FocusMap, layer).Layer;
            IEnvelope source = target.AreaOfInterest;
            if (source == null || source.IsEmpty)
            {
                IGeoDataset dataset = target as IGeoDataset;
                if (dataset != null)
                    source = dataset.Extent;
            }
            if (source == null || source.IsEmpty)
                throw new InvalidOperationException("图层没有可用范围: " + target.Name);
            IEnvelope extent = CloneEnvelope(source);
            PadExtent(extent, document.ActiveView.Extent);
            document.ActiveView.Extent = extent;
            RefreshDocument(document, false);
            return new Dictionary<string, object> { { "layer", target.Name }, { "extent", EnvelopeInfo(extent) } };
        }

        private static object ZoomToFullExtent(IMxDocument document)
        {
            IActiveView view = document.ActiveView;
            view.Extent = view.FullExtent;
            view.Refresh();
            return new Dictionary<string, object> { { "extent", EnvelopeInfo(view.Extent) } };
        }

        private static object ZoomToSelection(IMxDocument document)
        {
            IEnvelope selectedExtent = null;
            int selectedCount = 0;
            foreach (LayerEntry entry in GetLayers(document.FocusMap))
            {
                IFeatureSelection selection = entry.Layer as IFeatureSelection;
                if (selection == null || selection.SelectionSet == null || selection.SelectionSet.Count == 0)
                    continue;
                IFeatureCursor cursor = null;
                ICursor selectionCursor = null;
                try
                {
                    selection.SelectionSet.Search(null, true, out selectionCursor);
                    cursor = (IFeatureCursor)selectionCursor;
                    IFeature feature;
                    while ((feature = cursor.NextFeature()) != null)
                    {
                        try
                        {
                            if (feature.Shape == null || feature.Shape.IsEmpty)
                                continue;
                            selectedCount++;
                            if (selectedExtent == null)
                                selectedExtent = CloneEnvelope(feature.Shape.Envelope);
                            else
                                selectedExtent.Union(feature.Shape.Envelope);
                        }
                        finally
                        {
                            if (Marshal.IsComObject(feature))
                                Marshal.ReleaseComObject(feature);
                        }
                    }
                }
                finally
                {
                    if (cursor != null && Marshal.IsComObject(cursor))
                        Marshal.ReleaseComObject(cursor);
                }
            }
            if (selectedExtent == null || selectedCount == 0)
                throw new InvalidOperationException("当前地图没有带几何的选中要素。");
            PadExtent(selectedExtent, document.ActiveView.Extent);
            document.ActiveView.Extent = selectedExtent;
            RefreshDocument(document, false);
            return new Dictionary<string, object> { { "selected_features", selectedCount }, { "extent", EnvelopeInfo(selectedExtent) } };
        }

        private static object SetLayerVisibility(IMxDocument document, string layer, bool visible)
        {
            ILayer target = FindLayer(document.FocusMap, layer).Layer;
            target.Visible = visible;
            RefreshDocument(document);
            return new Dictionary<string, object> { { "layer", target.Name }, { "visible", visible } };
        }

        private static object SetRasterSymbology(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            IRasterLayer rasterLayer = layer as IRasterLayer;
            if (rasterLayer == null || rasterLayer.Raster == null)
                throw new InvalidOperationException("该图层不是可渲染的栅格图层: " + layerId);

            int bandIndex = JsonUtil.Int(args, "band_index", 0);
            if (bandIndex < 0)
                throw new ArgumentOutOfRangeException("band_index", "band_index 不能小于 0。");
            IRasterBandCollection bands = rasterLayer.Raster as IRasterBandCollection;
            if (bands != null && bandIndex >= bands.Count)
                throw new ArgumentOutOfRangeException("band_index", "栅格只有 " + bands.Count + " 个波段，band_index 超出范围。");

            List<string> colors = CustomColors(args);
            string rampName = JsonUtil.String(args, "color_ramp", "").Trim().ToLowerInvariant();
            if (colors.Count == 0)
            {
                if (String.IsNullOrEmpty(rampName))
                    rampName = "viridis";
                colors = NamedColorRamp(rampName);
            }
            else
            {
                rampName = "custom";
            }
            if (colors.Count < 2 || colors.Count > 8)
                throw new ArgumentException("色带需要 2-8 个十六进制颜色。");

            string stretchName = JsonUtil.String(args, "stretch_type", "min-max").Trim().ToLowerInvariant();
            esriRasterStretchTypesEnum stretchType;
            switch (stretchName)
            {
                case "min-max":
                case "minmax":
                case "minimum-maximum":
                    stretchType = esriRasterStretchTypesEnum.esriRasterStretch_MinimumMaximum;
                    stretchName = "min-max";
                    break;
                case "std-dev":
                case "stddev":
                case "standard-deviations":
                    stretchType = esriRasterStretchTypesEnum.esriRasterStretch_StandardDeviations;
                    stretchName = "std-dev";
                    break;
                case "histogram":
                case "equalize":
                    stretchType = esriRasterStretchTypesEnum.esriRasterStretch_HistogramEqualize;
                    stretchName = "histogram";
                    break;
                case "none":
                    stretchType = esriRasterStretchTypesEnum.esriRasterStretch_NONE;
                    break;
                default:
                    throw new ArgumentException("stretch_type 仅支持 min-max、std-dev、histogram、none。");
            }

            IColorRamp colorRamp = BuildColorRamp(colors, 255);
            IRasterStretchColorRampRenderer stretchRenderer = new RasterStretchColorRampRendererClass();
            IRasterRenderer renderer = (IRasterRenderer)stretchRenderer;
            renderer.Raster = rasterLayer.Raster;
            renderer.Update();
            stretchRenderer.BandIndex = bandIndex;
            stretchRenderer.ColorRamp = colorRamp;
            IRasterStretch stretch = (IRasterStretch)renderer;
            stretch.StretchType = stretchType;
            if (stretchType == esriRasterStretchTypesEnum.esriRasterStretch_StandardDeviations)
                stretch.StandardDeviationsParam = 2.0;
            stretch.Invert = JsonUtil.Bool(args, "invert", false);
            rasterLayer.Renderer = renderer;
            RefreshDocument(document);
            return new Dictionary<string, object>
            {
                { "layer", rasterLayer.Name },
                { "renderer", "stretch-color-ramp" },
                { "color_ramp", rampName },
                { "colors", colors },
                { "stretch_type", stretchName },
                { "band_index", bandIndex },
                { "invert", stretch.Invert },
                { "source_data_modified", false }
            };
        }

        private static object SetVectorSymbology(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            IFeatureLayer featureLayer = layer as IFeatureLayer;
            IGeoFeatureLayer geoLayer = layer as IGeoFeatureLayer;
            if (featureLayer == null || geoLayer == null || featureLayer.FeatureClass == null)
                throw new InvalidOperationException("该图层不是可设置符号的矢量图层: " + layerId);

            string fillColor = JsonUtil.String(args, "fill_color", "#4E79A7").Trim();
            string outlineColor = JsonUtil.String(args, "outline_color", "#FFFFFF").Trim();
            string lineColor = JsonUtil.String(args, "line_color", "#4E79A7").Trim();
            double lineWidth = Number(args, "line_width", 1.0, 0.1, 20.0, "line_width");
            double markerSize = Number(args, "marker_size", 6.0, 2.0, 50.0, "marker_size");
            int transparency = JsonUtil.Int(args, "transparency", 0);
            if (transparency < 0 || transparency > 100)
                throw new ArgumentOutOfRangeException("transparency", "transparency 必须在 0-100 之间。");

            ISimpleRenderer renderer = new SimpleRendererClass();
            esriGeometryType shapeType = featureLayer.FeatureClass.ShapeType;
            string symbolType;
            if (shapeType == esriGeometryType.esriGeometryPoint || shapeType == esriGeometryType.esriGeometryMultipoint)
            {
                ISimpleMarkerSymbol marker = new SimpleMarkerSymbolClass();
                marker.Style = esriSimpleMarkerStyle.esriSMSCircle;
                marker.Size = markerSize;
                marker.Color = ParseColor(fillColor);
                renderer.Symbol = (ISymbol)marker;
                symbolType = "marker";
            }
            else if (shapeType == esriGeometryType.esriGeometryPolyline)
            {
                ISimpleLineSymbol line = new SimpleLineSymbolClass();
                line.Style = esriSimpleLineStyle.esriSLSSolid;
                line.Width = lineWidth;
                line.Color = ParseColor(lineColor);
                renderer.Symbol = (ISymbol)line;
                symbolType = "line";
            }
            else if (shapeType == esriGeometryType.esriGeometryPolygon)
            {
                ISimpleFillSymbol fill = new SimpleFillSymbolClass();
                fill.Style = esriSimpleFillStyle.esriSFSSolid;
                fill.Color = ParseColor(fillColor);
                ISimpleLineSymbol outline = new SimpleLineSymbolClass();
                outline.Style = esriSimpleLineStyle.esriSLSSolid;
                outline.Width = lineWidth;
                outline.Color = ParseColor(outlineColor);
                fill.Outline = outline;
                renderer.Symbol = (ISymbol)fill;
                symbolType = "fill";
            }
            else
            {
                throw new NotSupportedException("暂不支持该几何类型的单色符号: " + shapeType);
            }

            geoLayer.Renderer = (IFeatureRenderer)renderer;
            ILayerEffects effects = geoLayer as ILayerEffects;
            if (effects != null && effects.SupportsTransparency)
                effects.Transparency = (short)transparency;
            RefreshDocument(document);
            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "renderer", "single-symbol" },
                { "geometry_type", shapeType.ToString() },
                { "symbol_type", symbolType },
                { "fill_color", fillColor },
                { "outline_color", outlineColor },
                { "line_color", lineColor },
                { "transparency", transparency },
                { "source_data_modified", false }
            };
        }

        private static object SetGraduatedColors(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            IFeatureLayer featureLayer = layer as IFeatureLayer;
            IGeoFeatureLayer geoLayer = layer as IGeoFeatureLayer;
            if (featureLayer == null || geoLayer == null || featureLayer.FeatureClass == null)
                throw new InvalidOperationException("该图层不是可做分级配色的矢量图层: " + layerId);

            string fieldName = Required(args, "field");
            int fieldIndex = featureLayer.FeatureClass.Fields.FindField(fieldName);
            if (fieldIndex < 0)
                throw new ArgumentException("图层中不存在字段: " + fieldName);
            IField field = featureLayer.FeatureClass.Fields.get_Field(fieldIndex);
            if (!IsNumericField(field))
                throw new ArgumentException("分级配色需要数值字段；字段 " + field.Name + " 的类型是 " + field.Type);

            int classCount = JsonUtil.Int(args, "class_count", 5);
            if (classCount < 2 || classCount > 10)
                throw new ArgumentOutOfRangeException("class_count", "class_count 必须在 2-10 之间。");
            string method = JsonUtil.String(args, "method", "quantile").Trim().ToLowerInvariant();
            if (method != "quantile" && method != "equal-interval" && method != "equalinterval")
                throw new ArgumentException("method 仅支持 quantile 或 equal-interval。");
            method = method == "equalinterval" ? "equal-interval" : method;

            List<string> colors = CustomColors(args);
            string rampName = JsonUtil.String(args, "color_ramp", "").Trim().ToLowerInvariant();
            if (colors.Count == 0)
            {
                if (String.IsNullOrEmpty(rampName))
                    rampName = "viridis";
                colors = NamedColorRamp(rampName);
            }
            else
            {
                rampName = "custom";
            }
            if (colors.Count < 2 || colors.Count > 8)
                throw new ArgumentException("色带需要 2-8 个十六进制颜色。");

            IClassBreaksRenderer renderer = new ClassBreaksRendererClass();
            renderer.Field = field.Name;
            List<double> fieldValues = new List<double>();
            IFeatureCursor cursor = null;
            try
            {
                cursor = featureLayer.FeatureClass.Search(null, false);
                IFeature feature;
                while ((feature = cursor.NextFeature()) != null)
                {
                    try
                    {
                        object raw = feature.get_Value(fieldIndex);
                        if (raw != null && raw != DBNull.Value)
                        {
                            double value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                            if (!Double.IsNaN(value) && !Double.IsInfinity(value))
                                fieldValues.Add(value);
                        }
                        if (fieldValues.Count > 500000)
                            throw new InvalidOperationException("字段值超过 50 万条，请先筛选数据再做分级配色。");
                    }
                    finally
                    {
                        if (Marshal.IsComObject(feature))
                            Marshal.ReleaseComObject(feature);
                    }
                }
            }
            finally
            {
                if (cursor != null && Marshal.IsComObject(cursor))
                    Marshal.ReleaseComObject(cursor);
            }
            if (fieldValues.Count < 2)
                throw new InvalidOperationException("字段没有足够的非空数值，无法分级。");
            fieldValues.Sort();
            if (fieldValues[0] == fieldValues[fieldValues.Count - 1])
                throw new InvalidOperationException("字段所有值都相同，无法分级。");
            double[] breaks = method == "equal-interval"
                ? CartographyMath.EqualIntervalBreaks(fieldValues, classCount)
                : CartographyMath.QuantileBreaks(fieldValues, classCount);
            int actualClasses = breaks.Length - 1;
            if (actualClasses < 1)
                throw new InvalidOperationException("字段无法生成有效分级。");

            renderer.BreakCount = actualClasses;
            renderer.MinimumBreak = breaks[0];
            IColorRamp colorRamp = BuildColorRamp(colors, actualClasses);
            IEnumColors enumColors = colorRamp.Colors;
            enumColors.Reset();
            IColor outline = ParseColor(JsonUtil.String(args, "outline_color", "#FFFFFF"));
            for (int i = 0; i < actualClasses; i++)
            {
                IColor color = enumColors.Next();
                if (color == null)
                    color = ParseColor(colors[Math.Min(i, colors.Count - 1)]);
                string symbolType;
                ISymbol symbol = CreateFeatureSymbol(featureLayer.FeatureClass.ShapeType, color, outline,
                    Number(args, "line_width", 0.6, 0.1, 20.0, "line_width"),
                    Number(args, "marker_size", 6.0, 2.0, 50.0, "marker_size"), out symbolType);
                renderer.set_Break(i, breaks[i + 1]);
                renderer.set_Symbol(i, symbol);
                renderer.set_Label(i, RangeLabel(breaks[i], breaks[i + 1]));
            }
            geoLayer.Renderer = (IFeatureRenderer)renderer;
            RefreshDocument(document);
            List<object> classInfo = new List<object>();
            for (int i = 0; i < actualClasses; i++)
            {
                classInfo.Add(new Dictionary<string, object>
                {
                    { "min", breaks[i] },
                    { "max", breaks[i + 1] },
                    { "label", RangeLabel(breaks[i], breaks[i + 1]) }
                });
            }
            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "renderer", "graduated-colors" },
                { "field", field.Name },
                { "method", method },
                { "class_count", actualClasses },
                { "color_ramp", rampName },
                { "classes", classInfo },
                { "guideline_note", actualClasses > 7 ? "分级超过 7 级，建议合并到 3-7 级以提高可读性。" : (actualClasses < 3 ? "当前只有不到 3 个有效分级，建议检查字段分布或合并类别。" : "") },
                { "source_data_modified", false }
            };
        }

        private static object SetUniqueValueColors(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            IFeatureLayer featureLayer = layer as IFeatureLayer;
            IGeoFeatureLayer geoLayer = layer as IGeoFeatureLayer;
            if (featureLayer == null || geoLayer == null || featureLayer.FeatureClass == null)
                throw new InvalidOperationException("该图层不是可做唯一值配色的矢量图层: " + layerId);

            string fieldName = Required(args, "field");
            int fieldIndex = featureLayer.FeatureClass.Fields.FindField(fieldName);
            if (fieldIndex < 0)
                throw new ArgumentException("图层中不存在字段: " + fieldName);
            IField field = featureLayer.FeatureClass.Fields.get_Field(fieldIndex);
            if (field.Type == esriFieldType.esriFieldTypeGeometry || field.Type == esriFieldType.esriFieldTypeBlob)
                throw new ArgumentException("字段类型不支持唯一值配色: " + field.Type);

            List<string> values = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            IFeatureCursor cursor = null;
            try
            {
                cursor = featureLayer.FeatureClass.Search(null, false);
                IFeature feature;
                while ((feature = cursor.NextFeature()) != null)
                {
                    try
                    {
                        string value = FormatFieldValue(feature.get_Value(fieldIndex));
                        if (!String.IsNullOrEmpty(value) && seen.Add(value))
                        {
                            values.Add(value);
                            if (values.Count > 64)
                                throw new InvalidOperationException("唯一值超过 64 个，不建议使用唯一值配色；请改用分级配色或先筛选数据。");
                        }
                    }
                    finally
                    {
                        if (Marshal.IsComObject(feature))
                            Marshal.ReleaseComObject(feature);
                    }
                }
            }
            finally
            {
                if (cursor != null && Marshal.IsComObject(cursor))
                    Marshal.ReleaseComObject(cursor);
            }
            if (values.Count == 0)
                throw new InvalidOperationException("字段没有可用的唯一值。");
            values.Sort(StringComparer.CurrentCulture);

            IUniqueValueRenderer renderer = new UniqueValueRendererClass();
            renderer.FieldCount = 1;
            renderer.set_Field(0, field.Name);
            List<string> customColors = CustomColors(args);
            if (customColors.Count == 1 || customColors.Count > 8)
                throw new ArgumentException("自定义分类颜色需要 2-8 个。");
            string schemeName = customColors.Count > 0 ? "custom" : "Dark2";
            List<IColor> palette = new List<IColor>();
            if (customColors.Count > 0)
            {
                foreach (string color in customColors)
                    palette.Add(ParseColor(color));
            }
            else
            {
                foreach (string color in CategoricalPalette)
                    palette.Add(ParseColor(color));
            }

            IColor outline = ParseColor(JsonUtil.String(args, "outline_color", "#FFFFFF"));
            double lineWidth = Number(args, "line_width", 0.5, 0.1, 20.0, "line_width");
            double markerSize = Number(args, "marker_size", 6.0, 2.0, 50.0, "marker_size");
            for (int i = 0; i < values.Count; i++)
            {
                IColor color = palette[i % palette.Count];
                string symbolType;
                ISymbol symbol = CreateFeatureSymbol(featureLayer.FeatureClass.ShapeType, color, outline, lineWidth, markerSize, out symbolType);
                renderer.AddValue(values[i], "", symbol);
                renderer.set_Label(values[i], values[i]);
            }
            string defaultSymbolType;
            renderer.DefaultSymbol = CreateFeatureSymbol(featureLayer.FeatureClass.ShapeType,
                ParseColor("#D9D9D9"), outline, lineWidth, markerSize, out defaultSymbolType);
            renderer.UseDefaultSymbol = true;
            geoLayer.Renderer = (IFeatureRenderer)renderer;
            RefreshDocument(document);
            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "renderer", "unique-values" },
                { "field", field.Name },
                { "category_count", values.Count },
                { "categories", values },
                { "color_scheme", schemeName },
                { "guideline_note", values.Count > 8 ? "分类超过 8 个时颜色会重复；建议合并小类或改用分级配色。" : "" },
                { "source_data_modified", false }
            };
        }

        private static object ComposeMapLayout(IMxDocument document, IDictionary<string, object> args)
        {
            IPageLayout pageLayout = document.PageLayout;
            if (pageLayout == null)
                throw new InvalidOperationException("当前 MXD 没有可用的布局视图。");
            IGraphicsContainer container = (IGraphicsContainer)pageLayout;
            IFrameElement frameElement = container.FindFrame(document.FocusMap);
            IMapFrame mapFrame = frameElement as IMapFrame;
            if (mapFrame == null)
                throw new InvalidOperationException("布局中没有当前地图的地图框；请先在 Layout 视图中插入数据框。");

            IActiveView pageView = (IActiveView)pageLayout;
            IElement mapFrameElement = (IElement)mapFrame;
            IEnvelope frame = CloneEnvelope(mapFrameElement.Geometry.Envelope);
            if (frame == null || frame.IsEmpty)
                throw new InvalidOperationException("地图框没有有效范围。");
            double pageWidth;
            double pageHeight;
            pageLayout.Page.QuerySize(out pageWidth, out pageHeight);
            if (pageWidth <= 0 || pageHeight <= 0)
            {
                pageWidth = frame.Width * 1.15;
                pageHeight = frame.Height * 1.15;
            }

            bool switchToLayout = JsonUtil.Bool(args, "switch_to_layout", true);
            if (switchToLayout)
            {
                document.ActiveView = pageView;
                pageView.Refresh();
            }

            List<object> components = new List<object>();
            double margin = Math.Min(pageWidth, pageHeight) * 0.012;

            string title = JsonUtil.String(args, "title", "").Trim();
            if (!String.IsNullOrEmpty(title))
            {
                RemoveNamedElements(container, "ArcMapAI.Title");
                AddTextElement(container, "ArcMapAI.Title", title,
                    pageWidth * 0.5, pageHeight - Math.Max(pageHeight * 0.045, margin * 2),
                    Math.Max(14.0, Math.Min(28.0, pageHeight * 0.035)), "#222222", true);
                components.Add("title");
            }

            string source = JsonUtil.String(args, "source", "").Trim();
            if (!String.IsNullOrEmpty(source))
            {
                RemoveNamedElements(container, "ArcMapAI.Source");
                AddTextElement(container, "ArcMapAI.Source", source,
                    Math.Max(margin, frame.XMin), Math.Max(pageHeight * 0.018, margin),
                    Math.Max(7.0, Math.Min(10.0, pageHeight * 0.012)), "#555555", false);
                components.Add("source");
            }

            double surroundMargin = margin * 1.5;
            int removedReferenceElements = RemovePreviousReplicaElements(container);
            Dictionary<string, IMapSurroundFrame> surroundFrames =
                new Dictionary<string, IMapSurroundFrame>();
            List<LayoutPlacement> placements = new List<LayoutPlacement>();

            if (JsonUtil.Bool(args, "add_legend", true))
            {
                IMapSurroundFrame legendFrame = PrepareMapSurround(container, mapFrame, "esriCarto.Legend", "ArcMapAI.Legend");
                ILegend legend = legendFrame.MapSurround as ILegend;
                if (legend != null)
                    legend.Title = JsonUtil.String(args, "legend_title", "图例");
                double width = Math.Min(Math.Max(pageWidth * 0.16, frame.Width * 0.16), frame.Width * 0.48);
                double height = Math.Min(Math.Max(pageHeight * 0.20, frame.Height * 0.25), frame.Height * 0.58);
                double x = pageWidth - frame.XMax > width + surroundMargin * 2
                    ? frame.XMax + surroundMargin
                    : frame.XMax - width - surroundMargin;
                double y = frame.YMin + surroundMargin;
                surroundFrames["legend"] = legendFrame;
                placements.Add(new LayoutPlacement
                {
                    Key = "legend", X = x, Y = y, Width = width, Height = height
                });
                components.Add("legend");
            }
            else
            {
                RemoveNamedElements(container, "ArcMapAI.Legend");
            }

            if (JsonUtil.Bool(args, "add_scale_bar", true))
            {
                IMapSurroundFrame scaleFrame = PrepareMapSurround(container, mapFrame, "esriCarto.AlternatingScaleBar", "ArcMapAI.ScaleBar");
                IScaleBar scaleBar = scaleFrame.MapSurround as IScaleBar;
                if (scaleBar != null)
                    scaleBar.UseMapSettings();
                double width = Math.Min(frame.Width * 0.34, pageWidth * 0.28);
                double height = Math.Max(pageHeight * 0.035, margin * 3);
                double x = frame.XMin + surroundMargin;
                double y = frame.YMin - height - surroundMargin;
                if (y < pageHeight * 0.04)
                    y = frame.YMin + surroundMargin;
                surroundFrames["scale_bar"] = scaleFrame;
                placements.Add(new LayoutPlacement
                {
                    Key = "scale_bar", X = x, Y = y, Width = width, Height = height
                });
                components.Add("scale_bar");
            }
            else
            {
                RemoveNamedElements(container, "ArcMapAI.ScaleBar");
            }

            if (JsonUtil.Bool(args, "add_north_arrow", true))
            {
                IMapSurroundFrame northFrame = PrepareMapSurround(container, mapFrame, "esriCarto.MarkerNorthArrow", "ArcMapAI.NorthArrow");
                double size = Math.Min(pageWidth, pageHeight) * 0.075;
                surroundFrames["north_arrow"] = northFrame;
                placements.Add(new LayoutPlacement
                {
                    Key = "north_arrow",
                    X = frame.XMax - size - surroundMargin * 2,
                    Y = frame.YMax - size - surroundMargin * 2,
                    Width = size,
                    Height = size
                });
                components.Add("north_arrow");
            }
            else
            {
                RemoveNamedElements(container, "ArcMapAI.NorthArrow");
            }

            LayoutOverlapResolver.ResolvePlacements(placements, pageWidth, pageHeight);
            List<object> placementRows = new List<object>();
            bool collisionResolved = true;
            foreach (LayoutPlacement placement in placements)
            {
                IMapSurroundFrame surroundFrame;
                if (surroundFrames.TryGetValue(placement.Key, out surroundFrame))
                    PlaceMapSurround(container, pageView, surroundFrame,
                        placement.X, placement.Y, placement.Width, placement.Height);
                if (!placement.Resolved)
                    collisionResolved = false;
                placementRows.Add(placement.ToDictionary());
            }

            RefreshDocument(document);
            Dictionary<string, object> layoutStyle = MxdStyleReader.InspectCurrentLayoutStyle(document);
            return new Dictionary<string, object>
            {
                { "active_view", document.ActiveView is IPageLayout ? "layout" : "data" },
                { "components", components },
                { "layout_title", title },
                { "source", source },
                { "removed_reference_elements", removedReferenceElements },
                { "collision_resolved", collisionResolved },
                { "layout_placements", placementRows },
                { "layout_overlaps", layoutStyle["layout_overlaps"] },
                { "note", "布局组件会先做边界避让，插入后重设最终几何；重跑会替换同名 ArcMapAI 元素与上一轮参考复刻元素。collision_resolved=false 表示页面空间不足，需人工调整。" },
                { "source_data_modified", false }
            };
        }

        private static IMapSurroundFrame PrepareMapSurround(IGraphicsContainer container, IMapFrame mapFrame, string uidValue, string name)
        {
            RemoveNamedElements(container, name);
            UID uid = new UIDClass();
            uid.Value = uidValue;
            IMapSurroundFrame surroundFrame = mapFrame.CreateSurroundFrame(uid, null);
            if (surroundFrame == null || surroundFrame.MapSurround == null)
                throw new InvalidOperationException("无法创建布局元素: " + uidValue);
            surroundFrame.MapSurround.Name = name;
            IElementProperties properties = surroundFrame as IElementProperties;
            if (properties != null)
                properties.Name = name;
            return surroundFrame;
        }

        private static void PlaceMapSurround(IGraphicsContainer container, IActiveView pageView,
            IMapSurroundFrame surroundFrame, double x, double y, double width, double height)
        {
            IEnvelope envelope = new EnvelopeClass();
            envelope.PutCoords(x, y, x + width, y + height);
            IElement element = (IElement)surroundFrame;
            IElementProperties2 properties = element as IElementProperties2;
            if (properties != null)
                properties.AutoTransform = false;
            element.Geometry = envelope;
            try { element.Activate(pageView.ScreenDisplay); } catch { }
            container.AddElement(element, 0);
            // Activate/AddElement can auto-fit a legend or scale bar and replace
            // the requested frame. Reapply the resolved bounds after insertion.
            IEnvelope finalBounds = new EnvelopeClass();
            finalBounds.PutCoords(x, y, x + width, y + height);
            element.Geometry = finalBounds;
            container.UpdateElement(element);
        }

        private static void AddTextElement(IGraphicsContainer container, string name, string text,
            double x, double y, double fontSize, string color, bool centered)
        {
            ITextElement textElement = new TextElementClass();
            textElement.Text = text;
            ITextSymbol symbol = new TextSymbolClass();
            symbol.Size = fontSize;
            symbol.Color = ParseColor(color);
            symbol.HorizontalAlignment = centered
                ? esriTextHorizontalAlignment.esriTHACenter
                : esriTextHorizontalAlignment.esriTHALeft;
            textElement.Symbol = symbol;
            IElement element = (IElement)textElement;
            IPoint point = new PointClass();
            point.PutCoords(x, y);
            element.Geometry = point;
            IElementProperties properties = element as IElementProperties;
            if (properties != null)
                properties.Name = name;
            container.AddElement(element, 0);
        }

        private static void RemoveNamedElements(IGraphicsContainer container, string name)
        {
            List<IElement> matches = new List<IElement>();
            container.Reset();
            IElement element;
            while ((element = container.Next()) != null)
            {
                IElementProperties properties = element as IElementProperties;
                if (properties != null && String.Equals(properties.Name, name, StringComparison.Ordinal))
                    matches.Add(element);
            }
            foreach (IElement match in matches)
                container.DeleteElement(match);
        }

        private static ISymbol CreateFeatureSymbol(esriGeometryType shapeType, IColor primary, IColor outline,
            double lineWidth, double markerSize, out string symbolType)
        {
            if (shapeType == esriGeometryType.esriGeometryPoint || shapeType == esriGeometryType.esriGeometryMultipoint)
            {
                ISimpleMarkerSymbol marker = new SimpleMarkerSymbolClass();
                marker.Style = esriSimpleMarkerStyle.esriSMSCircle;
                marker.Size = markerSize;
                marker.Color = primary;
                symbolType = "marker";
                return (ISymbol)marker;
            }
            if (shapeType == esriGeometryType.esriGeometryPolyline)
            {
                ISimpleLineSymbol line = new SimpleLineSymbolClass();
                line.Style = esriSimpleLineStyle.esriSLSSolid;
                line.Width = lineWidth;
                line.Color = primary;
                symbolType = "line";
                return (ISymbol)line;
            }
            if (shapeType == esriGeometryType.esriGeometryPolygon)
            {
                ISimpleFillSymbol fill = new SimpleFillSymbolClass();
                fill.Style = esriSimpleFillStyle.esriSFSSolid;
                fill.Color = primary;
                ISimpleLineSymbol fillOutline = new SimpleLineSymbolClass();
                fillOutline.Style = esriSimpleLineStyle.esriSLSSolid;
                fillOutline.Width = lineWidth;
                fillOutline.Color = outline;
                fill.Outline = fillOutline;
                symbolType = "fill";
                return (ISymbol)fill;
            }
            throw new NotSupportedException("暂不支持该几何类型的专题配色: " + shapeType);
        }

        private static bool IsNumericField(IField field)
        {
            esriFieldType type = field.Type;
            return type == esriFieldType.esriFieldTypeSmallInteger ||
                type == esriFieldType.esriFieldTypeInteger ||
                type == esriFieldType.esriFieldTypeSingle ||
                type == esriFieldType.esriFieldTypeDouble;
        }

        private static string FormatFieldValue(object value)
        {
            if (value == null || value == DBNull.Value)
                return "";
            if (value is double || value is float || value is decimal)
                return Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("0.###", CultureInfo.InvariantCulture);
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static string RangeLabel(double low, double high)
        {
            return low.ToString("0.##", CultureInfo.InvariantCulture) + " - " +
                high.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static object SetLayerLabels(IMxDocument document, IDictionary<string, object> args)
        {
            string layerId = Required(args, "layer");
            ILayer layer = FindLayer(document.FocusMap, layerId).Layer;
            IFeatureLayer featureLayer = layer as IFeatureLayer;
            IGeoFeatureLayer geoLayer = layer as IGeoFeatureLayer;
            if (featureLayer == null || geoLayer == null || featureLayer.FeatureClass == null)
                throw new InvalidOperationException("该图层不是可标注的矢量图层: " + layerId);

            bool enabled = JsonUtil.Bool(args, "enabled", true);
            IAnnotateLayerPropertiesCollection annotations = geoLayer.AnnotationProperties;
            int replacedClasses = annotations.Count;
            annotations.Clear();
            if (!enabled)
            {
                geoLayer.DisplayAnnotation = false;
                RefreshDocument(document);
                return new Dictionary<string, object> { { "layer", layer.Name }, { "labels_visible", false } };
            }

            string fieldName = Required(args, "field");
            int fieldIndex = featureLayer.FeatureClass.Fields.FindField(fieldName);
            if (fieldIndex < 0)
                throw new ArgumentException("图层中不存在字段: " + fieldName);
            IField field = featureLayer.FeatureClass.Fields.get_Field(fieldIndex);
            if (field.Name.IndexOf('[') >= 0 || field.Name.IndexOf(']') >= 0)
                throw new ArgumentException("字段名包含不支持的方括号，无法安全生成标注表达式。");

            double fontSize = Number(args, "font_size", 10.0, 4.0, 72.0, "font_size");
            string color = JsonUtil.String(args, "color", "#333333").Trim();
            ILabelEngineLayerProperties labelEngine = new LabelEngineLayerPropertiesClass();
            labelEngine.Expression = "[" + field.Name + "]";
            ITextSymbol textSymbol = new TextSymbolClass();
            textSymbol.Size = fontSize;
            textSymbol.Color = ParseColor(color);
            labelEngine.Symbol = textSymbol;
            IAnnotateLayerProperties properties = (IAnnotateLayerProperties)labelEngine;
            // Never inherit a stale label-class SQL filter. A truncated clause
            // such as "CLASS" = causes repeated FDO drawing errors.
            properties.WhereClause = "";
            annotations.Add(properties);
            geoLayer.DisplayAnnotation = true;
            RefreshDocument(document);
            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "labels_visible", true },
                { "field", field.Name },
                { "font_size", fontSize },
                { "color", color },
                { "where_clause", "" },
                { "replaced_label_classes", replacedClasses },
                { "source_data_modified", false }
            };
        }

        private static List<string> CustomColors(IDictionary<string, object> args)
        {
            List<string> colors = new List<string>();
            object raw;
            if (args == null || !args.TryGetValue("colors", out raw))
                return colors;
            foreach (object item in JsonUtil.AsList(raw))
            {
                if (item == null)
                    continue;
                string value = Convert.ToString(item, CultureInfo.InvariantCulture).Trim();
                if (!String.IsNullOrEmpty(value))
                    colors.Add(value);
            }
            return colors;
        }

        private static List<string> NamedColorRamp(string name)
        {
            switch ((name ?? "").Trim().ToLowerInvariant())
            {
                case "blue-red":
                    return new List<string> { "#2166AC", "#F7F7F7", "#B2182B" };
                case "spectral":
                    return new List<string> { "#2B83BA", "#ABDDA4", "#FFFFBF", "#FDAE61", "#D7191C" };
                case "terrain":
                    return new List<string> { "#1A9850", "#FFFFBF", "#A6611A" };
                case "viridis":
                    return new List<string> { "#440154", "#31688E", "#35B779", "#FDE725" };
                case "warm":
                    return new List<string> { "#FFF7BC", "#F03B20" };
                case "cool":
                    return new List<string> { "#EDF8B1", "#2C7FB8" };
                case "blues":
                    return new List<string> { "#F7FBFF", "#C6DBEF", "#6BAED6", "#2171B5", "#08306B" };
                case "yl-or-rd":
                    return new List<string> { "#FFFFCC", "#FFEDA0", "#FEB24C", "#F03B20", "#BD0026" };
                case "brbg":
                    return new List<string> { "#A6611A", "#DFC27D", "#F5F5F5", "#80CDC1", "#018571" };
                case "grayscale":
                    return new List<string> { "#000000", "#FFFFFF" };
                default:
                    throw new ArgumentException("未知色带: " + name + "。可用 viridis、blues、yl-or-rd、blue-red、brbg、terrain、warm、cool、grayscale、spectral，或传 colors。");
            }
        }

        private static IColorRamp BuildColorRamp(IList<string> colors, int size)
        {
            if (colors == null || colors.Count < 2)
                throw new ArgumentException("色带至少需要 2 个颜色。");
            if (size < 2)
                size = 255;
            if (colors.Count == 2)
            {
                IAlgorithmicColorRamp ramp = new AlgorithmicColorRampClass();
                ramp.Algorithm = esriColorRampAlgorithm.esriCIELabAlgorithm;
                ramp.FromColor = ParseColor(colors[0]);
                ramp.ToColor = ParseColor(colors[1]);
                ramp.Size = size;
                bool created;
                ramp.CreateRamp(out created);
                if (!created)
                    throw new InvalidOperationException("创建双色色带失败。");
                return ramp;
            }

            IMultiPartColorRamp multi = new MultiPartColorRampClass();
            for (int i = 1; i < colors.Count; i++)
            {
                IAlgorithmicColorRamp segment = new AlgorithmicColorRampClass();
                segment.Algorithm = esriColorRampAlgorithm.esriCIELabAlgorithm;
                segment.FromColor = ParseColor(colors[i - 1]);
                segment.ToColor = ParseColor(colors[i]);
                segment.Size = Math.Max(2, size);
                bool created;
                segment.CreateRamp(out created);
                if (!created)
                    throw new InvalidOperationException("创建分段色带失败。");
                multi.AddRamp(segment);
            }
            IColorRamp result = (IColorRamp)multi;
            result.Size = size;
            bool multiCreated;
            result.CreateRamp(out multiCreated);
            if (!multiCreated)
                throw new InvalidOperationException("创建多段色带失败。");
            return result;
        }

        private static IRgbColor ParseColor(string value)
        {
            int rgb = CartographyMath.ParseHexRgb(value);
            IRgbColor color = new RgbColorClass();
            color.Red = (rgb >> 16) & 255;
            color.Green = (rgb >> 8) & 255;
            color.Blue = rgb & 255;
            return color;
        }

        private static double Number(IDictionary<string, object> args, string key, double fallback, double minimum, double maximum, string label)
        {
            object raw;
            if (args == null || !args.TryGetValue(key, out raw) || raw == null)
                return fallback;
            double value;
            if (!Double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw new ArgumentException(label + " 必须是数字。");
            if (value < minimum || value > maximum)
                throw new ArgumentOutOfRangeException(label, label + " 必须在 " + minimum + "-" + maximum + " 之间。");
            return value;
        }

        private static object SelectFeatures(IMxDocument document, IDictionary<string, object> args)        {
            string layer = Required(args, "layer");
            IFeatureLayer featureLayer = FindLayer(document.FocusMap, layer).Layer as IFeatureLayer;
            if (featureLayer == null)
                throw new InvalidOperationException("该图层不是矢量图层: " + layer);
            string method = JsonUtil.String(args, "selection_method", "new").ToLowerInvariant();
            esriSelectionResultEnum selectionMethod;
            switch (method)
            {
                case "add": selectionMethod = esriSelectionResultEnum.esriSelectionResultAdd; break;
                case "subtract": selectionMethod = esriSelectionResultEnum.esriSelectionResultSubtract; break;
                default: selectionMethod = esriSelectionResultEnum.esriSelectionResultNew; break;
            }
            IQueryFilter filter = new QueryFilterClass();
            filter.WhereClause = JsonUtil.String(args, "where_clause", "");
            IFeatureSelection selection = (IFeatureSelection)featureLayer;
            selection.SelectFeatures(filter, selectionMethod, false);
            RefreshDocument(document, false);
            int count = selection.SelectionSet == null ? 0 : selection.SelectionSet.Count;
            return new Dictionary<string, object>
            {
                { "layer", featureLayer.Name },
                { "selected_features", count },
                { "where_clause", filter.WhereClause },
                { "selection_method", method }
            };
        }

        private static object ClearSelection(IMxDocument document, string layer)
        {
            if (String.IsNullOrWhiteSpace(layer))
            {
                document.FocusMap.ClearSelection();
            }
            else
            {
                IFeatureSelection selection = FindLayer(document.FocusMap, layer).Layer as IFeatureSelection;
                if (selection == null)
                    throw new InvalidOperationException("该图层不支持要素选择: " + layer);
                selection.Clear();
            }
            RefreshDocument(document, false);
            return new Dictionary<string, object> { { "cleared", String.IsNullOrWhiteSpace(layer) ? "all" : layer } };
        }

        private static object AddLayer(IMxDocument document, IDictionary<string, object> args)
        {
            string dataPath = Required(args, "data_path");
            // ArcObjects uses the native Windows path parser; this also accepts /c/... paths.
            if (dataPath.Length > 2 && dataPath[0] == '/' && Char.IsLetter(dataPath[1]) && dataPath[2] == '/')
                dataPath = dataPath.Substring(1, 1).ToUpperInvariant() + ":\\" + dataPath.Substring(3).Replace('/', '\\');
            else
                dataPath = Path.GetFullPath(dataPath);
            string displayName = JsonUtil.String(args, "layer_name", "");
            ILayer layer = null;
            string stage = "识别数据源";
            try
            {
                int gdbIndex = dataPath.IndexOf(".gdb\\", StringComparison.OrdinalIgnoreCase);
                if (gdbIndex >= 0)
                {
                    stage = "打开文件地理数据库";
                    string workspacePath = dataPath.Substring(0, gdbIndex + 4);
                    string className = dataPath.Substring(gdbIndex + 5);
                    if (!Directory.Exists(workspacePath) || String.IsNullOrWhiteSpace(className))
                        throw new FileNotFoundException("文件地理数据库路径无效: " + dataPath);
                    IWorkspaceFactory factory = new FileGDBWorkspaceFactoryClass();
                    IFeatureWorkspace workspace = (IFeatureWorkspace)factory.OpenFromFile(workspacePath, 0);
                    IFeatureClass featureClass = workspace.OpenFeatureClass(className);
                    IFeatureLayer featureLayer = new FeatureLayerClass();
                    featureLayer.FeatureClass = featureClass;
                    layer = featureLayer;
                }
                else if (String.Equals(Path.GetExtension(dataPath), ".shp", StringComparison.OrdinalIgnoreCase))
                {
                    stage = "打开 Shapefile 工作空间";
                    if (!File.Exists(dataPath))
                        throw new FileNotFoundException("Shapefile 不存在: " + dataPath);
                    IWorkspaceFactory factory = new ShapefileWorkspaceFactoryClass();
                    IFeatureWorkspace workspace = (IFeatureWorkspace)factory.OpenFromFile(Path.GetDirectoryName(dataPath), 0);
                    stage = "打开 Shapefile 要素类";
                    IFeatureClass featureClass = workspace.OpenFeatureClass(Path.GetFileNameWithoutExtension(dataPath));
                    stage = "创建要素图层";
                    IFeatureLayer featureLayer = new FeatureLayerClass();
                    featureLayer.FeatureClass = featureClass;
                    layer = featureLayer;
                }
                else if (IsRaster(dataPath))
                {
                    stage = "打开栅格数据";
                    if (!File.Exists(dataPath))
                        throw new FileNotFoundException("栅格数据不存在: " + dataPath);
                    IWorkspaceFactory factory = new RasterWorkspaceFactoryClass();
                    IRasterWorkspace workspace = (IRasterWorkspace)factory.OpenFromFile(Path.GetDirectoryName(dataPath), 0);
                    IRasterDataset dataset = workspace.OpenRasterDataset(Path.GetFileName(dataPath));
                    IRasterLayer rasterLayer = new RasterLayerClass();
                    rasterLayer.CreateFromDataset(dataset);
                    layer = rasterLayer;
                }
                else
                {
                    throw new NotSupportedException("首版支持 .shp、.gdb 内要素类，以及 .tif/.tiff/.img/.jp2/.dem 栅格。其他格式请先转换。");
                }
                stage = "添加图层到地图";
                layer.Name = String.IsNullOrWhiteSpace(displayName) ? DefaultLayerName(dataPath) : displayName;
                document.FocusMap.AddLayer(layer);
                RefreshDocument(document);
                return new Dictionary<string, object> { { "layer", layer.Name }, { "data_path", dataPath }, { "added", true } };
            }
            catch (Exception ex)
            {
                ex.Data["ArcMapAI.Stage"] = stage;
                throw;
            }
        }

        private static object RemoveLayer(IMxDocument document, string layer)
        {
            ILayer target = FindLayer(document.FocusMap, layer).Layer;
            string name = target.Name;
            document.FocusMap.DeleteLayer(target);
            RefreshDocument(document);
            return new Dictionary<string, object> { { "layer", name }, { "removed_from_document", true }, { "disk_data_deleted", false } };
        }

        private static object ExportMap(IMxDocument document, IDictionary<string, object> args)
        {
            string format = JsonUtil.String(args, "format", "png").ToLowerInvariant();
            int dpi = JsonUtil.Int(args, "dpi", 300);
            if (dpi < 72 || dpi > 600)
                throw new ArgumentOutOfRangeException("dpi", "DPI 必须在 72-600 之间。");
            string outputPath = Path.GetFullPath(Required(args, "output_path"));
            string extension = format == "jpeg" ? ".jpg" : "." + format;
            if (!String.Equals(Path.GetExtension(outputPath), extension, StringComparison.OrdinalIgnoreCase) &&
                !(format == "jpeg" && String.Equals(Path.GetExtension(outputPath), ".jpeg", StringComparison.OrdinalIgnoreCase)))
                outputPath = Path.ChangeExtension(outputPath, extension);
            if (File.Exists(outputPath))
                throw new IOException("目标文件已存在；为防止覆盖，请换一个输出路径: " + outputPath);
            string directory = Path.GetDirectoryName(outputPath);
            if (!String.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            IExport export;
            if (format == "pdf")
                export = new ExportPDFClass();
            else if (format == "jpeg")
                export = new ExportJPEGClass();
            else if (format == "png")
                export = new ExportPNGClass();
            else
                throw new NotSupportedException("导出格式仅支持 png、jpeg、pdf。");

            export.ExportFileName = outputPath;
            export.Resolution = dpi;
            IOutputRasterSettings rasterSettings = export as IOutputRasterSettings;
            if (rasterSettings != null)
                rasterSettings.ResampleRatio = 1;
            IActiveView view = document.ActiveView;
            tagRECT frame = view.ExportFrame;
            ExportDimensions dimensions = ExportGeometry.Calculate(
                frame.right - frame.left, frame.bottom - frame.top, dpi);
            // ExportFrame is a screen-sized rectangle. The device rectangle must
            // scale with output DPI; using it unchanged only changes image metadata.
            frame.left = 0;
            frame.top = 0;
            frame.right = dimensions.Width;
            frame.bottom = dimensions.Height;
            IEnvelope pixelBounds = new EnvelopeClass();
            pixelBounds.PutCoords(0, 0, dimensions.Width, dimensions.Height);
            export.PixelBounds = pixelBounds;
            bool exporting = false;
            try
            {
                int hdc = export.StartExporting();
                exporting = true;
                view.Output(hdc, dpi, ref frame, null, null);
                export.FinishExporting();
                exporting = false;
            }
            finally
            {
                if (exporting)
                {
                    try { export.FinishExporting(); } catch { }
                }
                export.Cleanup();
            }
            if (!File.Exists(outputPath))
                throw new IOException("导出完成但未生成文件: " + outputPath);
            Dictionary<string, object> verification = VerifyExport(outputPath, format, dimensions);
            return new Dictionary<string, object>
            {
                { "output_path", outputPath },
                { "format", format },
                { "dpi", dpi },
                { "width", dimensions.Width },
                { "height", dimensions.Height },
                { "screen_dpi", dimensions.ScreenDpi },
                { "active_view", view is IPageLayout ? "layout" : "data" },
                { "bytes", new FileInfo(outputPath).Length },
                { "verification", verification }
            };
        }

        private static Dictionary<string, object> VerifyExport(string path, string format, ExportDimensions expected)
        {
            if (format == "pdf")
            {
                // No PDF parser is bundled. Report the successful ArcObjects export
                // explicitly without inventing page dimensions or visual fidelity.
                return new Dictionary<string, object>
                {
                    { "file_exists", true },
                    { "dimensions_verified", false },
                    { "note", "PDF 已由 ArcObjects 导出；未内置 PDF 页面尺寸/内容解析器，请打开文件复核。" }
                };
            }
            try
            {
                using (Image image = Image.FromFile(path))
                {
                    if (image.Width != expected.Width || image.Height != expected.Height)
                        throw new InvalidOperationException("导出像素尺寸校验失败：期望 " + expected.Width + "×" + expected.Height +
                            "，实际 " + image.Width + "×" + image.Height + "。");
                    return new Dictionary<string, object>
                    {
                        { "file_exists", true },
                        { "dimensions_verified", true },
                        { "actual_width", image.Width },
                        { "actual_height", image.Height },
                        { "horizontal_dpi", Math.Round(image.HorizontalResolution, 3) },
                        { "vertical_dpi", Math.Round(image.VerticalResolution, 3) }
                    };
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("导出文件无法回读校验，请检查文件是否完整: " + path, ex);
            }
        }

        private static List<LayerEntry> GetLayers(IMap map)
        {
            List<LayerEntry> entries = new List<LayerEntry>();
            for (int i = 0; i < map.LayerCount; i++)
                AddLayerEntry(map.Layer[i], i.ToString(CultureInfo.InvariantCulture), entries);
            return entries;
        }

        private static void AddLayerEntry(ILayer layer, string path, List<LayerEntry> entries)
        {
            entries.Add(new LayerEntry { Path = path, Layer = layer });
            ICompositeLayer composite = layer as ICompositeLayer;
            if (composite != null)
            {
                for (int i = 0; i < composite.Count; i++)
                    AddLayerEntry(composite.Layer[i], path + "/" + i.ToString(CultureInfo.InvariantCulture), entries);
            }
        }

        private static LayerEntry FindLayer(IMap map, string id)
        {
            List<LayerEntry> matches = new List<LayerEntry>();
            foreach (LayerEntry entry in GetLayers(map))
            {
                if (String.Equals(entry.Path, id, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(entry.Layer.Name, id, StringComparison.OrdinalIgnoreCase))
                    matches.Add(entry);
            }
            if (matches.Count == 0)
                throw new ArgumentException("找不到图层: " + id + "。请先调用 list_layers。");
            if (matches.Count > 1)
                throw new ArgumentException("图层名称重复，请使用 path 指定: " + id);
            return matches[0];
        }

        private static string LayerType(ILayer layer)
        {
            if (layer is IGroupLayer) return "group";
            if (layer is IFeatureLayer) return "feature";
            if (layer is IRasterLayer) return "raster";
            return "other";
        }

        private static bool IsRaster(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".tif" || ext == ".tiff" || ext == ".img" || ext == ".jp2" || ext == ".dem";
        }

        private static string DefaultLayerName(string path)
        {
            int gdbIndex = path.IndexOf(".gdb\\", StringComparison.OrdinalIgnoreCase);
            return gdbIndex >= 0 ? path.Substring(gdbIndex + 5) : Path.GetFileNameWithoutExtension(path);
        }

        private static IEnvelope CloneEnvelope(IEnvelope source)
        {
            IEnvelope clone = new EnvelopeClass();
            clone.SpatialReference = source.SpatialReference;
            clone.PutCoords(source.XMin, source.YMin, source.XMax, source.YMax);
            return clone;
        }

        private static void PadExtent(IEnvelope extent, IEnvelope current)
        {
            double width = extent.Width;
            double height = extent.Height;
            double padX = width > 0 ? width * 0.05 : Math.Max(current.Width * 0.05, 0.001);
            double padY = height > 0 ? height * 0.05 : Math.Max(current.Height * 0.05, 0.001);
            extent.PutCoords(extent.XMin - padX, extent.YMin - padY, extent.XMax + padX, extent.YMax + padY);
        }

        private static object EnvelopeInfo(IEnvelope envelope)
        {
            if (envelope == null || envelope.IsEmpty)
                return null;
            return new Dictionary<string, object>
            {
                { "xmin", envelope.XMin }, { "ymin", envelope.YMin },
                { "xmax", envelope.XMax }, { "ymax", envelope.YMax }
            };
        }

        private sealed class LayerEntry
        {
            public string Path;
            public ILayer Layer;
        }
    }
}
