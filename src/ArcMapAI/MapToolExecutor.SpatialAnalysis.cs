using System;
using System.Collections.Generic;
using System.Globalization;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.esriSystem;
using ESRI.ArcGIS.Geodatabase;
using ESRI.ArcGIS.Geometry;

namespace ArcMapAI
{
    // Read-only spatial analysis: spatial selection, field statistics,
    // definition query and extent density. None of these tools writes source
    // data; the definition query only changes layer display state and always
    // reports the previous expression so it can be restored.
    internal sealed partial class MapToolExecutor
    {
        private static object SelectByLocation(IMxDocument document, IDictionary<string, object> args)
        {
            IFeatureLayer target = RequireAnalysisLayer(document, Required(args, "target_layer"));
            IFeatureLayer selecting = RequireAnalysisLayer(document, Required(args, "selecting_layer"));
            string relation = SpatialAnalysisSupport.NormalizeRelation(
                JsonUtil.String(args, "spatial_relation", "intersects"));
            string method = SpatialAnalysisSupport.NormalizeSelectionMethod(
                JsonUtil.String(args, "selection_method", "new"));
            long limit = SpatialAnalysisSupport.ResolveScanLimit(
                args.ContainsKey("max_features") ? args["max_features"] : null);

            if (target.FeatureClass == selecting.FeatureClass)
                throw new ArgumentException("target_layer 与 selecting_layer 必须是不同图层。");
            // Mismatched spatial references throw here with an explicit message;
            // both-unknown returns a warning that the caller must read.
            List<string> referenceWarnings = ValidateAnalysisSpatialReferences(
                target.FeatureClass, selecting.FeatureClass);

            esriSpatialRelEnum spatialRel = ResolveSpatialRelation(relation);
            esriSelectionResultEnum selectionMethod = ResolveSelectionResult(method);

            IFeatureSelection selection = (IFeatureSelection)target;
            if (method == "new")
                selection.Clear();

            IQueryFilter shapeFilter = new QueryFilterClass();
            IFeatureCursor cursor = selecting.FeatureClass.Search(shapeFilter, true);
            long scanned = 0;
            bool truncated = false;
            bool first = true;
            try
            {
                IFeature feature = cursor.NextFeature();
                while (feature != null)
                {
                    if (scanned >= limit)
                    {
                        truncated = true;
                        break;
                    }
                    scanned++;
                    IGeometry geometry = feature.Shape;
                    if (geometry != null && !geometry.IsEmpty)
                    {
                        ISpatialFilter filter = new SpatialFilterClass();
                        filter.Geometry = geometry;
                        filter.SpatialRel = spatialRel;
                        selection.SelectFeatures(filter,
                            first && method == "new"
                                ? esriSelectionResultEnum.esriSelectionResultNew
                                : selectionMethod,
                            false);
                        first = false;
                    }
                    feature = cursor.NextFeature();
                }
            }
            finally
            {
                ReleaseAnalysisComObject(cursor);
            }

            RefreshDocument(document, false);
            int selected = selection.SelectionSet == null ? 0 : selection.SelectionSet.Count;
            return new Dictionary<string, object>
            {
                { "target_layer", target.Name },
                { "selecting_layer", selecting.Name },
                { "spatial_relation", relation },
                { "selection_method", method },
                { "selecting_features_scanned", scanned },
                { "scan_limit", limit },
                { "truncated", truncated },
                { "selected_features", selected },
                { "warnings", referenceWarnings },
                { "source_data_modified", false },
                { "note", truncated
                    ? "selecting_layer 要素数超过 max_features，未扫描全部要素；结果不可视为完整空间选择。"
                    : "空间关系按 ArcObjects ISpatialFilter 判定；未修改源数据。" }
            };
        }

        private static object GetLayerStatistics(IMxDocument document, IDictionary<string, object> args)
        {
            IFeatureLayer layer = RequireAnalysisLayer(document, Required(args, "layer"));
            string fieldName = Required(args, "field");
            long limit = SpatialAnalysisSupport.ResolveScanLimit(
                args.ContainsKey("max_features") ? args["max_features"] : null);

            IFeatureClass featureClass = layer.FeatureClass;
            int fieldIndex = featureClass.Fields.FindField(fieldName);
            if (fieldIndex < 0)
                throw new ArgumentException("图层 " + layer.Name + " 不存在字段 " + fieldName +
                    "；请先调用 get_layer_fields 核对。");
            IField field = featureClass.Fields.get_Field(fieldIndex);
            if (!SpatialAnalysisSupport.IsNumericFieldType(field.Type.ToString()))
                throw new ArgumentException("字段 " + field.Name + " 类型为 " + field.Type +
                    "，不是数值字段，无法计算统计值。");

            IQueryFilter filter = new QueryFilterClass();
            filter.WhereClause = JsonUtil.String(args, "where_clause", "");
            filter.AddField(field.Name);

            FieldStatisticsAccumulator accumulator = new FieldStatisticsAccumulator(limit);
            IFeatureCursor cursor = featureClass.Search(filter, true);
            try
            {
                IFeature feature = cursor.NextFeature();
                while (feature != null)
                {
                    object raw = feature.get_Value(fieldIndex);
                    bool accepted;
                    if (raw == null || raw == DBNull.Value)
                        accepted = accumulator.AddNull();
                    else
                        accepted = accumulator.Add(Convert.ToDouble(raw, CultureInfo.InvariantCulture));
                    if (!accepted)
                        break;
                    feature = cursor.NextFeature();
                }
            }
            finally
            {
                ReleaseAnalysisComObject(cursor);
            }

            Dictionary<string, object> statistics = accumulator.ToDictionary();
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "field", field.Name },
                { "field_type", field.Type.ToString() },
                { "where_clause", filter.WhereClause },
                { "statistics", statistics },
                { "source_data_modified", false },
                { "note", accumulator.Truncated
                    ? "扫描达到 max_features 上限，统计值仅覆盖已扫描要素；不得视为全量统计。"
                    : "统计覆盖 where_clause 过滤后的全部要素；未修改源数据。" }
            };
            return result;
        }

        private static object SetDefinitionQuery(IMxDocument document, IDictionary<string, object> args)
        {
            IFeatureLayer layer = RequireAnalysisLayer(document, Required(args, "layer"));
            IFeatureLayerDefinition definition = layer as IFeatureLayerDefinition;
            if (definition == null)
                throw new InvalidOperationException("该图层不支持定义查询: " + layer.Name);

            string mode = (JsonUtil.String(args, "mode", "set") ?? "set").Trim().ToLowerInvariant();
            if (mode != "set" && mode != "clear")
                throw new ArgumentException("mode 仅支持 set 或 clear；收到: " + mode);

            string previous = definition.DefinitionExpression ?? "";
            string expression = mode == "clear" ? "" : (JsonUtil.String(args, "where_clause", "") ?? "").Trim();

            int visibleCount;
            if (expression.Length > 0)
            {
                // Validate before mutating the layer so a broken SQL never leaves
                // the layer in a state the user cannot recover from.
                IQueryFilter filter = new QueryFilterClass();
                filter.WhereClause = expression;
                try
                {
                    visibleCount = layer.FeatureClass.FeatureCount(filter);
                }
                catch (Exception ex)
                {
                    throw new ArgumentException("定义查询无效，未修改图层: " +
                        ex.GetBaseException().Message);
                }
            }
            else
            {
                visibleCount = layer.FeatureClass.FeatureCount(null);
            }

            definition.DefinitionExpression = expression;
            RefreshDocument(document);

            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "mode", mode },
                { "previous_definition_query", previous },
                { "definition_query", expression },
                { "visible_features", visibleCount },
                { "total_features", layer.FeatureClass.FeatureCount(null) },
                { "source_data_modified", false },
                { "current_document_saved", false },
                { "note", "定义查询只改变图层显示过滤，不修改源数据；previous_definition_query 可用于恢复原查询。" }
            };
        }

        private static object GetLayerExtentFeatures(IMxDocument document, IDictionary<string, object> args)
        {
            IFeatureLayer layer = RequireAnalysisLayer(document, Required(args, "layer"));
            IEnvelope extent = null;
            bool fromLayer = true;

            Dictionary<string, object> rawExtent = JsonUtil.Child(args, "extent");
            if (rawExtent != null)
            {
                double xmin = RequiredExtentCoordinate(rawExtent, "xmin");
                double ymin = RequiredExtentCoordinate(rawExtent, "ymin");
                double xmax = RequiredExtentCoordinate(rawExtent, "xmax");
                double ymax = RequiredExtentCoordinate(rawExtent, "ymax");
                // Validate before PutCoords: ArcObjects normalizes a reversed
                // envelope, which would silently accept a degenerate request.
                if (xmax <= xmin || ymax <= ymin)
                    throw new ArgumentException("extent 必须满足 xmax > xmin 且 ymax > ymin；" +
                        "收到 xmin=" + xmin.ToString(CultureInfo.InvariantCulture) +
                        " ymin=" + ymin.ToString(CultureInfo.InvariantCulture) +
                        " xmax=" + xmax.ToString(CultureInfo.InvariantCulture) +
                        " ymax=" + ymax.ToString(CultureInfo.InvariantCulture) + "。");
                extent = new EnvelopeClass();
                extent.PutCoords(xmin, ymin, xmax, ymax);
                fromLayer = false;
            }
            else if (layer.FeatureClass != null)
            {
                IGeoDataset geoDataset = (IGeoDataset)layer.FeatureClass;
                extent = geoDataset.Extent;
            }

            if (extent == null || extent.IsEmpty)
                throw new InvalidOperationException("无法确定统计范围：图层范围为空，请显式提供 extent。");

            double area = SpatialAnalysisSupport.EnvelopeArea(
                extent.XMin, extent.YMin, extent.XMax, extent.YMax);

            ISpatialFilter filter = new SpatialFilterClass();
            filter.Geometry = extent;
            filter.SpatialRel = esriSpatialRelEnum.esriSpatialRelIntersects;
            string whereClause = JsonUtil.String(args, "where_clause", "");
            filter.WhereClause = whereClause;
            int count = layer.FeatureClass.FeatureCount(filter);

            AnalysisSpatialReferenceKind kind = GetSpatialReferenceKind(layer.FeatureClass);
            string areaUnit = kind == AnalysisSpatialReferenceKind.Geographic
                ? "square_degree"
                : (kind == AnalysisSpatialReferenceKind.Projected ? "square_map_unit" : "unknown");

            return new Dictionary<string, object>
            {
                { "layer", layer.Name },
                { "extent_source", fromLayer ? "layer_extent" : "provided_extent" },
                { "extent", new Dictionary<string, object>
                    {
                        { "xmin", extent.XMin },
                        { "ymin", extent.YMin },
                        { "xmax", extent.XMax },
                        { "ymax", extent.YMax }
                    }
                },
                { "where_clause", whereClause },
                { "feature_count", count },
                { "area", area },
                { "area_unit", areaUnit },
                { "density", SpatialAnalysisSupport.Density(count, area) },
                { "spatial_reference_kind", kind.ToString() },
                { "source_data_modified", false },
                { "note", kind == AnalysisSpatialReferenceKind.Geographic
                    ? "地理坐标系下面积为平方度，密度仅可用于相对比较，不能解释为单位面积要素数。"
                    : (kind == AnalysisSpatialReferenceKind.Unknown
                        ? "图层坐标系未定义，面积与密度单位未知，只能用于相对比较。"
                        : "密度为范围内要素数除以范围面积；未修改源数据。") }
            };
        }

        private static double RequiredExtentCoordinate(IDictionary<string, object> extent, string key)
        {
            object raw;
            if (extent == null || !extent.TryGetValue(key, out raw) || raw == null)
                throw new ArgumentException("extent 必须同时提供 xmin、ymin、xmax、ymax 四个有限数值；缺少 " + key + "。");
            double value;
            try { value = Convert.ToDouble(raw, CultureInfo.InvariantCulture); }
            catch { throw new ArgumentException("extent." + key + " 不是有效数值。"); }
            if (Double.IsNaN(value) || Double.IsInfinity(value))
                throw new ArgumentException("extent." + key + " 必须是有限数值。");
            return value;
        }

        private static esriSpatialRelEnum ResolveSpatialRelation(string relation)        {
            switch (relation)
            {
                case "within": return esriSpatialRelEnum.esriSpatialRelWithin;
                case "contains": return esriSpatialRelEnum.esriSpatialRelContains;
                case "touches": return esriSpatialRelEnum.esriSpatialRelTouches;
                default: return esriSpatialRelEnum.esriSpatialRelIntersects;
            }
        }

        private static esriSelectionResultEnum ResolveSelectionResult(string method)
        {
            switch (method)
            {
                case "add": return esriSelectionResultEnum.esriSelectionResultAdd;
                case "subtract": return esriSelectionResultEnum.esriSelectionResultSubtract;
                default: return esriSelectionResultEnum.esriSelectionResultNew;
            }
        }
    }
}
