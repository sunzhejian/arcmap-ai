using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using Path = System.IO.Path;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.DataSourcesFile;
using ESRI.ArcGIS.DataSourcesRaster;
using ESRI.ArcGIS.Display;
using ESRI.ArcGIS.Geodatabase;
using ESRI.ArcGIS.Geometry;

namespace ArcMapAI
{
    internal sealed partial class MapToolExecutor
    {
        private static string PrepareTerrainSource(string source, string root)
        {
            string folder = Path.Combine(root, "source");
            string ext = Path.GetExtension(source).ToLowerInvariant();
            if (ext == ".zip")
            {
                string chosen = null;
                ZipToolSupport.Extract(source, folder, ZipToolSupport.DefaultMaxEntries, ZipToolSupport.DefaultMaxTotalBytes,
                    files => {
                        chosen = TerrainRecipe.ResolveDem(files);
                        return file => TerrainRecipe.IsComponent(chosen, file);
                    });
                return chosen;
            }
            if (ext == ".tif" || ext == ".tiff")
            {
                Directory.CreateDirectory(folder);
                string target = Path.Combine(folder, Path.GetFileName(source));
                foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(source)))
                    if (TerrainRecipe.IsComponent(source, file))
                        File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
                return target;
            }
            if (String.Equals(Path.GetFileName(source), "hdr.adf", StringComparison.OrdinalIgnoreCase))
                source = Path.GetDirectoryName(source);
            if (!Directory.Exists(source) || !File.Exists(Path.Combine(source, "hdr.adf")))
                throw new ArgumentException("请选择 DEM 压缩包、GeoTIFF 或 ESRI Grid 的 hdr.adf。");
            string grid = Path.Combine(folder, "dem");
            Directory.CreateDirectory(grid);
            foreach (string file in Directory.GetFiles(source, "*.adf"))
                File.Copy(file, Path.Combine(grid, Path.GetFileName(file)));
            foreach (string suffix in new[] { ".aux", ".aux.xml" })
                if (File.Exists(source + suffix)) File.Copy(source + suffix, grid + suffix);
            return grid;
        }

        private static IRasterLayer TerrainRaster(string path, string name)
        {
            IWorkspaceFactory factory = new RasterWorkspaceFactoryClass();
            IRasterWorkspace workspace = (IRasterWorkspace)factory.OpenFromFile(Path.GetDirectoryName(path), 0);
            IRasterLayer layer = new RasterLayerClass();
            layer.CreateFromDataset(workspace.OpenRasterDataset(Path.GetFileName(path)));
            layer.Name = name;
            return layer;
        }

        private static ILayer TerrainContour(string source, string root, string name, double interval,
            string color, double width, string labelField, double size, List<object> results)
        {
            string path = AnalysisToolSupport.ValidateOutputPath(Path.Combine(root, name + ".shp"));
            string messages;
            string gp = RunFirstAvailableGeoProcessor(new[] { "Contour_sa", "Contour_3d" }, path,
                new object[] { source, path, interval, 0.0, 1.0 }, out messages);
            IWorkspaceFactory factory = new ShapefileWorkspaceFactoryClass();
            IFeatureWorkspace workspace = (IFeatureWorkspace)factory.OpenFromFile(root, 0);
            IFeatureClass features = workspace.OpenFeatureClass(name);
            if (features.ShapeType != esriGeometryType.esriGeometryPolyline)
                throw new InvalidDataException("等高线输出几何类型错误。");
            int count = features.FeatureCount(null);
            if (count == 0) throw new InvalidDataException("等高线为空，请检查高程范围与等高距。");
            IFeatureLayer layer = new FeatureLayerClass();
            layer.FeatureClass = features;
            layer.Name = name;
            IGeoFeatureLayer geo = (IGeoFeatureLayer)layer;
            ISimpleLineSymbol line = new SimpleLineSymbolClass();
            line.Style = esriSimpleLineStyle.esriSLSSolid;
            line.Color = ParseColor(color);
            line.Width = width;
            ISimpleRenderer renderer = new SimpleRendererClass();
            renderer.Symbol = (ISymbol)line;
            geo.Renderer = (IFeatureRenderer)renderer;
            geo.AnnotationProperties.Clear();
            if (labelField.Length > 0)
            {
                int field = features.FindField(labelField);
                if (field < 0) throw new InvalidDataException("等高线缺少标注字段 " + labelField);
                ILabelEngineLayerProperties labels = new LabelEngineLayerPropertiesClass();
                labels.Expression = "[" + features.Fields.get_Field(field).Name + "]";
                ITextSymbol symbol = new TextSymbolClass();
                symbol.Color = ParseColor("#161616");
                symbol.Size = size;
                labels.Symbol = symbol;
                IBasicOverposterLayerProperties props = labels.BasicOverposterLayerProperties;
                props.FeatureType = esriBasicOverposterFeatureType.esriOverposterPolyline;
                props.NumLabelsOption = esriBasicNumLabelsOption.esriOneLabelPerShape;
                ILineLabelPosition position = props.LineLabelPosition;
                position.Above = position.Below = position.Horizontal = position.Perpendicular = false;
                position.Parallel = position.OnTop = true;
                props.LineLabelPosition = position;
                labels.BasicOverposterLayerProperties = props;
                geo.AnnotationProperties.Add((IAnnotateLayerProperties)labels);
            }
            geo.DisplayAnnotation = labelField.Length > 0;
            results.Add(new Dictionary<string, object> {
                { "layer", name }, { "gp_tool", gp }, { "interval", interval }, { "feature_count", count },
                { "color", color }, { "line_width", width }, { "label_field", labelField }
            });
            return (ILayer)layer;
        }

        private static void CheckTerrainContour(ILayer layer, string field)
        {
            IGeoFeatureLayer geo = (IGeoFeatureLayer)layer;
            if (geo.DisplayAnnotation != (field.Length > 0))
                throw new InvalidDataException(layer.Name + " 的标注开关未保存。");
            if (field.Length == 0) return;
            IAnnotateLayerProperties properties;
            IElementCollection placed, unplaced;
            geo.AnnotationProperties.QueryItem(0, out properties, out placed, out unplaced);
            ILabelEngineLayerProperties labels = (ILabelEngineLayerProperties)properties;
            if (!String.Equals(labels.Expression, "[" + field + "]", StringComparison.OrdinalIgnoreCase) ||
                !labels.BasicOverposterLayerProperties.LineLabelPosition.Parallel)
                throw new InvalidDataException(layer.Name + " 的标注字段或沿线放置未保存。");
        }

        internal Action<string> TerrainProgress { get; set; }

        private Dictionary<string, object> ReplicateTerrain(IDictionary<string, object> args)
        {
            string source = Path.GetFullPath(Required(args, "source_path"));
            if (!File.Exists(source) && !Directory.Exists(source)) throw new FileNotFoundException("找不到 DEM 数据源。");
            string root = ZipToolSupport.ValidateDestination(Required(args, "destination_directory"));
            string reference = JsonUtil.String(args, "reference_path", "").Trim();
            if (reference.Length > 0 && !File.Exists(reference)) throw new FileNotFoundException("找不到参考截图。");
            string profile = JsonUtil.String(args, "profile", "auto");
            string mode = JsonUtil.String(args, "label_mode", "id");
            string stage = "准备 DEM 副本";
            string mxd = Path.Combine(root, "terrain.mxd");
            string png = Path.Combine(root, "terrain.png");
            string marker = Path.Combine(root, "INCOMPLETE.txt");
            IMapDocument project = null;
            try
            {
                Directory.CreateDirectory(root);
                using (StreamWriter writer = new StreamWriter(new FileStream(marker, FileMode.CreateNew, FileAccess.Write)))
                    writer.WriteLine("地形复刻未完成，请勿将此目录当作完成的地图。");
                string demPath = PrepareTerrainSource(source, root);
                stage = "读取 DEM 和图例";
                IRasterLayer dem = TerrainRaster(demPath, "dem");
                if (dem.BandCount != 1) throw new ArgumentException("需要单波段高程栅格。");
                double min, max, mean, std;
                string reason;
                if (!TryReadBandStatistics(BandAt(dem, 0), out min, out max, out mean, out std, out reason))
                    throw new InvalidOperationException(reason);
                TerrainRecipe plan = TerrainRecipe.Create(profile, mode, dem.ColumnCount, dem.RowCount, min, max);
                if (reference.Length > 0)
                    using (Bitmap image = new Bitmap(reference)) plan.SampleLegend(image);
                bool province = plan.Province;
                if (province) dem.Name = "tif1.tif";
                IGeoDataset data = (IGeoDataset)dem.Raster;
                IEnvelope extent = CloneEnvelope(data.Extent);
                if (extent.Width <= 0 || extent.Height <= 0 || !(data.SpatialReference is IProjectedCoordinateSystem))
                    throw new ArgumentException("需要范围有效、使用投影坐标的 DEM。");
                stage = "20 级高程配色";
                Dictionary<string, object> classes = ApplyRasterClasses(dem, new Dictionary<string, object> {
                    { "method", "manual" }, { "breaks", plan.Breaks }, { "colors", plan.Colors },
                    { "labels", plan.Labels }
                }, null);
                ILayerEffects effects = (ILayerEffects)dem;
                effects.Transparency = (short)plan.Transparency;
                effects.Contrast = (short)plan.Contrast;
                effects.Brightness = (short)plan.Brightness;
                stage = "山体阴影";
                if (TerrainProgress != null) TerrainProgress(stage);
                string hillName = province ? "HillSha_tif1" : "HillSha_dem1";
                string hillPath = RasterToolSupport.ValidateRasterOutputPath(Path.Combine(root, hillName + ".tif"));
                string messages;
                string hillGp = RunFirstAvailableGeoProcessor(new[] { "HillShade_sa", "HillShade_3d" }, hillPath,
                    new object[] { demPath, hillPath, 315.0, 45.0, "NO_SHADOWS", 1.0 }, out messages);
                IRasterLayer hill = TerrainRaster(hillPath, hillName);
                if (!province) hill.Raster.ResampleMethod = rstResamplingTypes.RSP_BilinearInterpolation;
                List<object> contours = new List<object>();
                stage = "青色等高线";
                if (TerrainProgress != null) TerrainProgress(stage);
                ILayer cyan = TerrainContour(demPath, root, province ? "Contour_tif5" : "Contour_dem3",
                    plan.CyanInterval, province ? "#BEFFE8" : "#79FFDB", province ? 0.75 : 1.5,
                    plan.LabelField, province ? 8 : 10, contours);
                stage = "辅助等高线";
                if (TerrainProgress != null) TerrainProgress(stage);
                ILayer secondary = TerrainContour(demPath, root, province ? "Contour_tif4" : "Contour_dem1",
                    plan.SecondaryInterval, province ? "#B27FD1" : "#ABBD35", province ? 1.5 : 0.45,
                    province ? "" : plan.LabelField, 10, contours);
                stage = "组合独立地图";
                if (TerrainProgress != null) TerrainProgress(stage);
                project = new MapDocumentClass();
                project.New(mxd);
                IMap map = project.get_Map(0);
                map.SpatialReference = data.SpatialReference;
                map.Name = "Layers";
                ILayer[] order = new[] { province ? cyan : (ILayer)dem, province ? (ILayer)dem : cyan,
                    secondary, (ILayer)hill };
                for (int i = order.Length - 1; i >= 0; i--) map.AddLayer(order[i]);
                for (int i = 0; i < order.Length; i++) map.MoveLayer(order[i], i);
                IActiveView view = (IActiveView)map;
                project.SetActiveView(view);
                int width = province ? 1055 : 1148;
                int height = (int)Math.Round(width * extent.Height / extent.Width);
                ExportDimensions dimensions = ExportGeometry.Calculate(width, height, 192);
                using (System.Windows.Forms.Control canvas = new System.Windows.Forms.Control())
                {
                    canvas.Size = new Size(width, height);
                    view.Activate(canvas.Handle.ToInt32());
                    try
                    {
                        view.Extent = extent;
                        stage = "写入相对路径 MXD";
                        project.Save(true, false);
                        stage = "导出地图范围 PNG";
                        if (TerrainProgress != null) TerrainProgress(stage);
                        ExportView(view, extent, dimensions, png, "png");
                    }
                    finally { view.Deactivate(); }
                }
                stage = "回读独立地图";
                project.Close();
                project.Open(mxd, "");
                IMap saved = project.get_Map(0);
                if (saved.LayerCount != 4 || !project.UsesRelativePaths)
                    throw new InvalidDataException("地图图层数量或相对路径未通过核验。");
                List<string> names = new List<string>();
                for (int i = 0; i < saved.LayerCount; i++)
                {
                    ILayer layer = saved.get_Layer(i);
                    if (!layer.Valid || layer.Name != order[i].Name)
                        throw new InvalidDataException("地图图层失效或顺序错误，位置 " + i);
                    names.Add(layer.Name);
                }
                IRasterLayer reloaded = (IRasterLayer)saved.get_Layer(province ? 1 : 0);
                IRasterClassifyColorRampRenderer ramp = (IRasterClassifyColorRampRenderer)reloaded.Renderer;
                ILayerEffects display = (ILayerEffects)reloaded;
                if (ramp.ClassCount != 20 || display.Transparency != plan.Transparency ||
                    display.Brightness != plan.Brightness || display.Contrast != plan.Contrast)
                    throw new InvalidDataException("地图的分级数或显示效果未通过核验。");
                CheckTerrainContour(saved.get_Layer(province ? 0 : 1), plan.LabelField);
                CheckTerrainContour(saved.get_Layer(2), province ? "" : plan.LabelField);
                bool labelsMatch = (bool)classes["labels_match"];
                for (int i = 0; i < 20; i++)
                {
                    string diagnostic;
                    if (ramp.get_Label(i) != plan.Labels[i]) labelsMatch = false;
                    if (Math.Abs(ramp.get_Break(i) - plan.Breaks[i]) > 1e-6 ||
                        RasterSymbolColor.Read(ramp.get_Symbol(i), out diagnostic) != plan.Colors[i])
                        throw new InvalidDataException("地图的高程分级或色带未通过核验，位置 " + i);
                }
                Dictionary<string, object> report = new Dictionary<string, object> {
                    { "profile", plan.Profile }, { "reference_range", plan.ReferenceRange },
                    { "palette_source", plan.PaletteSource }, { "layers", names }, { "contours", contours },
                    { "label_mode", mode }, { "label_note", mode == "id" ? "沿线数字为线编号，不代表海拔。" :
                        mode == "elevation" ? "沿线数字为 Contour 高程。" : "未启用标注。" },
                    { "min", min }, { "max", max }, { "class_count", ramp.ClassCount },
                    { "breaks", plan.Breaks }, { "colors", plan.Colors }, { "transparency", plan.Transparency },
                    { "brightness", display.Brightness }, { "contrast", display.Contrast },
                    { "legend_labels_match", labelsMatch }, { "hillshade_gp", hillGp },
                    { "mxd_path", Path.GetFileName(mxd) }, { "png_path", Path.GetFileName(png) }, { "width", dimensions.Width },
                    { "height", dimensions.Height }, { "dpi", dimensions.OutputDpi },
                    { "current_document_saved", false }, { "relative_paths", true }, { "verified", true }
                };
                File.WriteAllText(Path.Combine(root, "terrain.json"), JsonUtil.Serialize(report), new UTF8Encoding(false));
                report["mxd_path"] = mxd;
                report["png_path"] = png;
                File.Delete(marker);
                return report;
            }
            catch (Exception ex)
            {
                ex.Data["ArcMapAI.Stage"] = stage;
                throw new InvalidOperationException("地形复刻失败（" + stage + "），" + ex.Message +
                    " 请检查输出目录，重试时使用新目录。");
            }
            finally
            {
                if (project != null)
                {
                    try { project.Close(); } catch { }
                    ReleaseAnalysisComObject(project);
                }
            }
        }
    }
}
