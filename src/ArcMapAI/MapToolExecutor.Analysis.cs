using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Path = System.IO.Path;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.DataSourcesFile;
using ESRI.ArcGIS.esriSystem;
using ESRI.ArcGIS.Geodatabase;
using ESRI.ArcGIS.Geoprocessing;
using ESRI.ArcGIS.Geometry;

namespace ArcMapAI
{
    internal sealed partial class MapToolExecutor
    {
        private static object BufferFeatures(IMxDocument document, IDictionary<string, object> args)
        {
            IFeatureLayer input = RequireAnalysisLayer(document, Required(args, "layer"));
            int inputCount = RequireNonEmpty(input);
            ValidateBufferGeometry(input.FeatureClass.ShapeType);
            string outputPath = AnalysisToolSupport.ValidateOutputPath(Required(args, "output_path"));
            double distance = RequiredDouble(args, "distance");
            AnalysisSpatialReferenceKind spatialReferenceKind = GetSpatialReferenceKind(input.FeatureClass);
            AnalysisBufferResolution resolution = AnalysisToolSupport.ResolveBuffer(
                distance, JsonUtil.String(args, "unit", "map-units"), spatialReferenceKind);

            string messages = RunAnalysisGeoProcessor("Buffer_analysis", outputPath, new object[]
            {
                input.FeatureClass, outputPath, resolution.DistanceText,
                "FULL", "ROUND", "NONE", "", resolution.Method
            });
            ShapefileInspection inspection = InspectShapefile(outputPath);
            if (inspection.ShapeType != esriGeometryType.esriGeometryPolygon)
                throw new InvalidOperationException("Buffer 输出不是面要素: " + outputPath);
            if (inspection.FeatureCount != inputCount)
                throw new InvalidOperationException("Buffer 使用 NONE 融合时输出要素数必须等于输入；输入 " +
                    inputCount.ToString(CultureInfo.InvariantCulture) + "，输出 " +
                    inspection.FeatureCount.ToString(CultureInfo.InvariantCulture) + "。");
            return CompleteAnalysisResult(document, "buffer_features", input.Name, inputCount,
                outputPath, inspection, messages, SingleWarning(resolution.Warning));
        }

        private static object ClipFeatures(IMxDocument document, IDictionary<string, object> args)
        {
            IFeatureLayer input = RequireAnalysisLayer(document, Required(args, "layer"));
            IFeatureLayer clip = RequireAnalysisLayer(document, Required(args, "clip_layer"));
            int inputCount = RequireNonEmpty(input);
            RequireNonEmpty(clip);
            if (clip.FeatureClass.ShapeType != esriGeometryType.esriGeometryPolygon)
                throw new ArgumentException("clip_layer 必须是面图层。");
            string outputPath = AnalysisToolSupport.ValidateOutputPath(Required(args, "output_path"));
            List<string> warnings = ValidateAnalysisSpatialReferences(input.FeatureClass, clip.FeatureClass);

            string messages = RunAnalysisGeoProcessor("Clip_analysis", outputPath, new object[]
            {
                input.FeatureClass, clip.FeatureClass, outputPath
            });
            ShapefileInspection inspection = InspectShapefile(outputPath);
            if (inspection.ShapeType != input.FeatureClass.ShapeType)
                throw new InvalidOperationException("Clip 输出几何类型与输入不一致: " + outputPath);
            if (inspection.FeatureCount > inputCount)
                throw new InvalidOperationException("Clip 输出要素数不能大于输入要素数: " + outputPath);
            return CompleteAnalysisResult(document, "clip_features", input.Name, inputCount,
                outputPath, inspection, messages, warnings);
        }

        private static object SpatialJoinFeatures(IMxDocument document, IDictionary<string, object> args)
        {
            IFeatureLayer target = RequireAnalysisLayer(document, Required(args, "target_layer"));
            IFeatureLayer join = RequireAnalysisLayer(document, Required(args, "join_layer"));
            int targetCount = RequireNonEmpty(target);
            RequireNonEmpty(join);
            RejectExistingJoinFields(target.FeatureClass, "target_layer");
            RejectExistingJoinFields(join.FeatureClass, "join_layer");
            string outputPath = AnalysisToolSupport.ValidateOutputPath(Required(args, "output_path"));
            List<string> warnings = ValidateAnalysisSpatialReferences(target.FeatureClass, join.FeatureClass);

            string messages = RunAnalysisGeoProcessor("SpatialJoin_analysis", outputPath, new object[]
            {
                target.FeatureClass, join.FeatureClass, outputPath,
                "JOIN_ONE_TO_ONE", "KEEP_ALL", "", "INTERSECT"
            });
            ShapefileInspection inspection = InspectShapefile(outputPath);
            if (inspection.FeatureCount != targetCount)
                throw new InvalidOperationException("Spatial Join 使用 JOIN_ONE_TO_ONE/KEEP_ALL 时输出要素数必须等于目标要素数: " + outputPath);
            if (!inspection.HasNumericField("Join_Count") || !inspection.HasNumericField("TARGET_FID"))
                throw new InvalidOperationException("Spatial Join 输出缺少数值 Join_Count 或 TARGET_FID 字段: " + outputPath);
            return CompleteAnalysisResult(document, "spatial_join_features", target.Name, targetCount,
                outputPath, inspection, messages, warnings);
        }

        private static IFeatureLayer RequireAnalysisLayer(IMxDocument document, string id)
        {
            IFeatureLayer layer = FindLayer(document.FocusMap, id).Layer as IFeatureLayer;
            if (layer == null || layer.FeatureClass == null)
                throw new InvalidOperationException("该图层不是具有要素类的矢量图层: " + id);
            return layer;
        }

        private static int RequireNonEmpty(IFeatureLayer layer)
        {
            int count = layer.FeatureClass.FeatureCount(null);
            if (count <= 0)
                throw new InvalidOperationException("输入要素类为空: " + layer.Name);
            return count;
        }

        private static void ValidateBufferGeometry(esriGeometryType shapeType)
        {
            if (shapeType != esriGeometryType.esriGeometryPoint &&
                shapeType != esriGeometryType.esriGeometryMultipoint &&
                shapeType != esriGeometryType.esriGeometryPolyline &&
                shapeType != esriGeometryType.esriGeometryPolygon)
                throw new ArgumentException("Buffer 只支持点、多点、线和面要素。");
        }

        private static double RequiredDouble(IDictionary<string, object> args, string key)
        {
            string text = Required(args, key);
            double value;
            if (!Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                throw new ArgumentException(key + " 必须是数值: " + text);
            return value;
        }

        private static void RejectExistingJoinFields(IFeatureClass featureClass, string role)
        {
            if (featureClass.Fields.FindField("Join_Count") >= 0 ||
                featureClass.Fields.FindField("TARGET_FID") >= 0)
                throw new InvalidOperationException(role + " 已包含 Join_Count 或 TARGET_FID 字段；为避免误用旧统计结果，请先使用不含这些字段的输入。");
        }

        private static List<string> ValidateAnalysisSpatialReferences(IFeatureClass first, IFeatureClass second)
        {
            ISpatialReference firstReference = SpatialReferenceOf(first);
            ISpatialReference secondReference = SpatialReferenceOf(second);
            AnalysisSpatialReferenceKind firstKind = SpatialReferenceKind(firstReference);
            AnalysisSpatialReferenceKind secondKind = SpatialReferenceKind(secondReference);
            if (firstKind == AnalysisSpatialReferenceKind.Unknown && secondKind == AnalysisSpatialReferenceKind.Unknown)
                return SingleWarning("双方输入坐标系均未定义，假定其坐标位于同一空间。");
            if (!SpatialReferencesEqual(firstReference, secondReference, firstKind, secondKind))
                throw new InvalidOperationException("两个输入图层的空间参考不一致，已在 Geoprocessor 执行前拒绝；请先定义或投影到一致坐标系。");
            return new List<string>();
        }

        private static bool SpatialReferencesEqual(
            ISpatialReference first,
            ISpatialReference second,
            AnalysisSpatialReferenceKind firstKind,
            AnalysisSpatialReferenceKind secondKind)
        {
            if (firstKind != secondKind)
                return false;
            if (first == null || second == null)
                return first == second;
            IClone firstClone = first as IClone;
            IClone secondClone = second as IClone;
            if (firstClone != null && secondClone != null)
                return firstClone.IsEqual(secondClone);
            return String.Equals(first.Name, second.Name, StringComparison.OrdinalIgnoreCase);
        }

        private static AnalysisSpatialReferenceKind GetSpatialReferenceKind(IFeatureClass featureClass)
        {
            return SpatialReferenceKind(SpatialReferenceOf(featureClass));
        }

        private static ISpatialReference SpatialReferenceOf(IFeatureClass featureClass)
        {
            IGeoDataset dataset = featureClass as IGeoDataset;
            return dataset == null ? null : dataset.SpatialReference;
        }

        private static AnalysisSpatialReferenceKind SpatialReferenceKind(ISpatialReference spatialReference)
        {
            if (spatialReference is IGeographicCoordinateSystem)
                return AnalysisSpatialReferenceKind.Geographic;
            if (spatialReference is IProjectedCoordinateSystem)
                return AnalysisSpatialReferenceKind.Projected;
            return AnalysisSpatialReferenceKind.Unknown;
        }

        private static string RunAnalysisGeoProcessor(string toolName, string outputPath, object[] values)
        {
            IGeoProcessor2 processor = null;
            IGeoProcessorResult result = null;
            IVariantArray parameters = null;
            string messages = "";
            try
            {
                processor = new GeoProcessorClass();
                processor.OverwriteOutput = false;
                processor.AddOutputsToMap = false;
                parameters = new VarArrayClass();
                foreach (object value in values)
                    parameters.Add(value ?? "");
                result = processor.Execute(toolName, parameters, null);
                messages = SafeGeoProcessorMessages(processor);
                if (result == null || result.Status != esriJobStatus.esriJobSucceeded)
                    throw new InvalidOperationException(toolName + " 未成功完成。GP 消息: " + messages + "；输出路径: " + outputPath);
                return messages;
            }
            catch (Exception ex)
            {
                if (String.IsNullOrWhiteSpace(messages))
                    messages = SafeGeoProcessorMessages(processor);
                bool partialOutput = Directory.Exists(Path.GetDirectoryName(outputPath)) &&
                    Directory.GetFiles(Path.GetDirectoryName(outputPath), Path.GetFileNameWithoutExtension(outputPath) + ".*").Length > 0;
                throw new InvalidOperationException(toolName + " 执行失败: " + ex.Message + "。GP 消息: " + messages +
                    (partialOutput ? "。已留下部分或完整输出，未静默删除或覆盖: " : "。输出路径: ") + outputPath, ex);
            }
            finally
            {
                ReleaseAnalysisComObject(result);
                ReleaseAnalysisComObject(parameters);
                ReleaseAnalysisComObject(processor);
            }
        }

        private static string SafeGeoProcessorMessages(IGeoProcessor2 processor)
        {
            if (processor == null)
                return "";
            try { return processor.GetMessages(0) ?? ""; }
            catch { return ""; }
        }

        private static ShapefileInspection InspectShapefile(string outputPath)
        {
            IWorkspaceFactory factory = null;
            IWorkspace workspace = null;
            IFeatureClass featureClass = null;
            try
            {
                factory = new ShapefileWorkspaceFactoryClass();
                workspace = factory.OpenFromFile(Path.GetDirectoryName(outputPath), 0);
                featureClass = ((IFeatureWorkspace)workspace).OpenFeatureClass(Path.GetFileNameWithoutExtension(outputPath));
                ShapefileInspection inspection = new ShapefileInspection
                {
                    FeatureCount = featureClass.FeatureCount(null),
                    ShapeType = featureClass.ShapeType,
                    SpatialReferenceKind = GetSpatialReferenceKind(featureClass)
                };
                ISpatialReference spatialReference = SpatialReferenceOf(featureClass);
                inspection.SpatialReference = spatialReference == null ? "未定义" : spatialReference.Name;
                IFields fields = featureClass.Fields;
                try
                {
                    for (int i = 0; i < fields.FieldCount; i++)
                    {
                        IField field = fields.Field[i];
                        try
                        {
                            inspection.Fields.Add(new AnalysisFieldInfo { Name = field.Name, Type = field.Type });
                        }
                        finally
                        {
                            ReleaseAnalysisComObject(field);
                        }
                    }
                }
                finally
                {
                    ReleaseAnalysisComObject(fields);
                }
                return inspection;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("无法独立回读分析输出 Shapefile: " + outputPath + "。" + ex.Message, ex);
            }
            finally
            {
                ReleaseAnalysisComObject(featureClass);
                ReleaseAnalysisComObject(workspace);
                ReleaseAnalysisComObject(factory);
            }
        }

        private static object CompleteAnalysisResult(
            IMxDocument document,
            string tool,
            string inputLayer,
            int inputCount,
            string outputPath,
            ShapefileInspection inspection,
            string messages,
            List<string> warnings)
        {
            List<Dictionary<string, object>> fields = new List<Dictionary<string, object>>();
            foreach (AnalysisFieldInfo field in inspection.Fields)
                fields.Add(new Dictionary<string, object> { { "name", field.Name }, { "type", field.Type.ToString() } });
            object addLayer = AddLayer(document, new Dictionary<string, object> { { "data_path", outputPath } });
            return new Dictionary<string, object>
            {
                { "tool", tool },
                { "input_layer", inputLayer },
                { "input_feature_count", inputCount },
                { "output_path", outputPath },
                { "feature_count", inspection.FeatureCount },
                { "geometry_type", inspection.ShapeType.ToString() },
                { "fields", fields },
                { "spatial_reference", inspection.SpatialReference },
                { "spatial_reference_kind", inspection.SpatialReferenceKind.ToString() },
                { "gp_messages", messages },
                { "warnings", warnings.ToArray() },
                { "auto_loaded", true },
                { "add_layer", addLayer },
                { "mxd_saved", false }
            };
        }

        private static List<string> SingleWarning(string warning)
        {
            List<string> warnings = new List<string>();
            if (!String.IsNullOrWhiteSpace(warning))
                warnings.Add(warning);
            return warnings;
        }

        private static void ReleaseAnalysisComObject(object value)
        {
            if (value != null && Marshal.IsComObject(value))
            {
                try { Marshal.ReleaseComObject(value); } catch { }
            }
        }

        private sealed class ShapefileInspection
        {
            public int FeatureCount;
            public esriGeometryType ShapeType;
            public string SpatialReference;
            public AnalysisSpatialReferenceKind SpatialReferenceKind;
            public readonly List<AnalysisFieldInfo> Fields = new List<AnalysisFieldInfo>();

            public bool HasNumericField(string name)
            {
                foreach (AnalysisFieldInfo field in Fields)
                {
                    if (!String.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    return field.Type == esriFieldType.esriFieldTypeSmallInteger ||
                        field.Type == esriFieldType.esriFieldTypeInteger ||
                        field.Type == esriFieldType.esriFieldTypeSingle ||
                        field.Type == esriFieldType.esriFieldTypeDouble;
                }
                return false;
            }
        }

        private sealed class AnalysisFieldInfo
        {
            public string Name;
            public esriFieldType Type;
        }
    }
}
