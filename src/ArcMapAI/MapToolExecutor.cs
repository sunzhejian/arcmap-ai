using System;
using System.Collections.Generic;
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
    internal sealed class MapToolExecutor
    {
        public object Execute(string tool, IDictionary<string, object> args)
        {
            IMxDocument document = RequireDocument();
            switch (tool)
            {
                case "get_map_info": return GetMapInfo(document);
                case "list_layers": return ListLayers(document);
                case "get_layer_fields": return GetLayerFields(document, Required(args, "layer"));
                case "zoom_to_layer": return ZoomToLayer(document, Required(args, "layer"));
                case "zoom_to_full_extent": return ZoomToFullExtent(document);
                case "zoom_to_selection": return ZoomToSelection(document);
                case "set_layer_visibility": return SetLayerVisibility(document, Required(args, "layer"), JsonUtil.Bool(args, "visible", true));
                case "select_features": return SelectFeatures(document, args);
                case "clear_selection": return ClearSelection(document, JsonUtil.String(args, "layer", ""));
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
                { "active_view", view is IPageLayout ? "layout" : "data" },
                { "map_name", map.Name },
                { "layer_count_including_groups", GetLayers(map).Count },
                { "spatial_reference", map.SpatialReference == null ? "未定义" : map.SpatialReference.Name },
                { "extent", EnvelopeInfo(view.Extent) }
            };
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
            document.ActiveView.Refresh();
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
            document.ActiveView.Refresh();
            return new Dictionary<string, object> { { "selected_features", selectedCount }, { "extent", EnvelopeInfo(selectedExtent) } };
        }

        private static object SetLayerVisibility(IMxDocument document, string layer, bool visible)
        {
            ILayer target = FindLayer(document.FocusMap, layer).Layer;
            target.Visible = visible;
            document.ActiveView.Refresh();
            document.UpdateContents();
            return new Dictionary<string, object> { { "layer", target.Name }, { "visible", visible } };
        }

        private static object SelectFeatures(IMxDocument document, IDictionary<string, object> args)
        {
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
            document.ActiveView.Refresh();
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
            document.ActiveView.Refresh();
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
                document.ActiveView.Refresh();
                document.UpdateContents();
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
            document.ActiveView.Refresh();
            document.UpdateContents();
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
            if (frame.right <= frame.left || frame.bottom <= frame.top)
                throw new InvalidOperationException("当前视图导出区域为空，请先正常显示地图视图。");
            IEnvelope pixelBounds = new EnvelopeClass();
            pixelBounds.PutCoords(frame.left, frame.top, frame.right, frame.bottom);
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
            return new Dictionary<string, object>
            {
                { "output_path", outputPath },
                { "format", format },
                { "dpi", dpi },
                { "bytes", new FileInfo(outputPath).Length }
            };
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
