using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcMapAI
{
    // Pure, ArcObjects-free model for read-only reference MXD style snapshots.
    // It is deliberately serializable and testable without ArcMap.
    internal sealed class ReferenceStyleSnapshot
    {
        public string Path { get; set; }
        public long SizeBytes { get; set; }
        public string LastWriteTime { get; set; }
        public double PageWidth { get; set; }
        public double PageHeight { get; set; }
        public string PageUnits { get; set; }
        public List<ReferenceDataFrameStyle> DataFrames { get; set; }
        public List<ReferenceLayoutElementStyle> LayoutElements { get; set; }
        public int UnsupportedRendererCount { get; set; }
        public int ExtractedSymbolCount { get; set; }

        public ReferenceStyleSnapshot()
        {
            DataFrames = new List<ReferenceDataFrameStyle>();
            LayoutElements = new List<ReferenceLayoutElementStyle>();
            PageUnits = "";
        }

        public Dictionary<string, object> ToDictionary()
        {
            List<object> frames = new List<object>();
            foreach (ReferenceDataFrameStyle frame in DataFrames)
                frames.Add(frame.ToDictionary());
            List<object> elements = new List<object>();
            foreach (ReferenceLayoutElementStyle element in LayoutElements)
                elements.Add(element.ToDictionary());
            return new Dictionary<string, object>
            {
                { "path", Path ?? "" },
                { "size_bytes", SizeBytes },
                { "last_write_time", LastWriteTime ?? "" },
                { "page_width", Round(PageWidth) },
                { "page_height", Round(PageHeight) },
                { "page_units", PageUnits ?? "" },
                { "data_frame_count", DataFrames.Count },
                { "data_frames", frames },
                { "layout_element_count", LayoutElements.Count },
                { "layout_elements", elements },
                { "layout_overlaps", LayoutOverlapResolver.Analyze(LayoutElements).ToDictionary() },
                { "unsupported_renderer_count", UnsupportedRendererCount },
                { "extracted_symbol_count", ExtractedSymbolCount },
                { "read_only", true },
                { "note", "本结果来自只读打开的参考 MXD；unsupported_renderer_count 大于 0 时不得声称完整高保真复刻。" }
            };
        }

        internal static double Round(double value)
        {
            return Math.Round(value, 6, MidpointRounding.AwayFromZero);
        }
    }

    internal sealed class ReferenceDataFrameStyle
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string SpatialReference { get; set; }
        public int LayerCount { get; set; }
        public List<ReferenceLayerStyle> Layers { get; set; }

        public ReferenceDataFrameStyle()
        {
            Name = "";
            SpatialReference = "";
            Layers = new List<ReferenceLayerStyle>();
        }

        public Dictionary<string, object> ToDictionary()
        {
            List<object> layers = new List<object>();
            foreach (ReferenceLayerStyle layer in Layers)
                layers.Add(layer.ToDictionary());
            return new Dictionary<string, object>
            {
                { "index", Index },
                { "name", Name ?? "" },
                { "spatial_reference", SpatialReference ?? "" },
                { "layer_count", LayerCount },
                { "layers", layers }
            };
        }
    }

    internal sealed class ReferenceLayerStyle
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Type { get; set; }
        public bool Visible { get; set; }
        public int Transparency { get; set; }
        public string GeometryType { get; set; }
        public string DataSource { get; set; }
        public ReferenceRendererStyle Renderer { get; set; }
        public List<ReferenceLabelStyle> Labels { get; set; }
        public bool IsGroup { get; set; }

        public ReferenceLayerStyle()
        {
            Name = "";
            Path = "";
            Type = "";
            GeometryType = "";
            DataSource = "";
            Labels = new List<ReferenceLabelStyle>();
        }

        public Dictionary<string, object> ToDictionary()
        {
            List<object> labels = new List<object>();
            foreach (ReferenceLabelStyle label in Labels)
                labels.Add(label.ToDictionary());
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "name", Name ?? "" },
                { "path", Path ?? "" },
                { "type", Type ?? "" },
                { "visible", Visible },
                { "transparency", Transparency },
                { "geometry_type", GeometryType ?? "" },
                { "data_source", DataSource ?? "" },
                { "is_group", IsGroup },
                { "labels", labels }
            };
            if (Renderer != null)
                result["renderer"] = Renderer.ToDictionary();
            return result;
        }
    }

    internal sealed class ReferenceRendererStyle
    {
        public string RendererType { get; set; }
        public string Field { get; set; }
        public int ClassCount { get; set; }
        public double MinimumBreak { get; set; }
        public bool HasMinimumBreak { get; set; }
        public List<ReferenceSymbolStyle> Symbols { get; set; }
        public string UnsupportedReason { get; set; }

        // Raster renderer fields. Only the stretch-color-ramp renderer is read
        // and written; every other raster renderer keeps an explicit reason so
        // it can never be reported as replicated.
        public string RasterRendererKind { get; set; }
        public int BandIndex { get; set; }
        public int BandCount { get; set; }
        public string StretchType { get; set; }
        public bool HasInvert { get; set; }
        public bool Invert { get; set; }
        public bool HasStandardDeviations { get; set; }
        public double StandardDeviations { get; set; }
        public string ColorRampKind { get; set; }
        public string ColorRampError { get; set; }
        public List<string> ColorRampColors { get; set; }

        // classify-color-ramp renderer fields.
        public bool HasSortClassesAscending { get; set; }
        public bool SortClassesAscending { get; set; }

        public ReferenceRendererStyle()
        {
            RendererType = "";
            Field = "";
            Symbols = new List<ReferenceSymbolStyle>();
            UnsupportedReason = "";
            RasterRendererKind = "";
            StretchType = "";
            ColorRampKind = "";
            ColorRampError = "";
            ColorRampColors = new List<string>();
        }

        public Dictionary<string, object> ToDictionary()
        {
            List<object> symbols = new List<object>();
            foreach (ReferenceSymbolStyle symbol in Symbols)
                symbols.Add(symbol.ToDictionary());
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "renderer_type", RendererType ?? "" },
                { "field", Field ?? "" },
                { "class_count", ClassCount },
                { "symbols", symbols }
            };
            if (HasMinimumBreak)
                result["minimum_break"] = ReferenceStyleSnapshot.Round(MinimumBreak);
            if (String.Equals(RendererType, "raster", StringComparison.Ordinal))
            {
                List<object> colors = new List<object>();
                foreach (string color in ColorRampColors)
                    colors.Add(color);
                result["raster_renderer_kind"] = RasterRendererKind ?? "";
                result["band_index"] = BandIndex;
                result["band_count"] = BandCount;
                result["stretch_type"] = StretchType ?? "";
                result["color_ramp_kind"] = ColorRampKind ?? "";
                result["color_ramp_colors"] = colors;
                if (!String.IsNullOrEmpty(ColorRampError))
                    result["color_ramp_error"] = ColorRampError;
                if (HasInvert)
                    result["invert"] = Invert;
                if (HasStandardDeviations)
                    result["standard_deviations"] = ReferenceStyleSnapshot.Round(StandardDeviations);
                if (HasSortClassesAscending)
                    result["sort_classes_ascending"] = SortClassesAscending;
            }
            if (!String.IsNullOrEmpty(UnsupportedReason))
                result["unsupported_reason"] = UnsupportedReason;
            return result;
        }
    }

    internal sealed class ReferenceSymbolStyle
    {
        public string SymbolType { get; set; }
        public string GeometryType { get; set; }
        public string Color { get; set; }
        public string OutlineColor { get; set; }
        public double OutlineWidth { get; set; }
        public bool HasOutlineWidth { get; set; }
        public double Size { get; set; }
        public bool HasSize { get; set; }
        public string Value { get; set; }
        public string Label { get; set; }
        public double BreakValue { get; set; }
        public bool HasBreakValue { get; set; }
        public string NativeClassId { get; set; }
        public string NativePayload { get; set; }
        public string NativeError { get; set; }

        public ReferenceSymbolStyle()
        {
            SymbolType = "";
            GeometryType = "";
            Color = "";
            OutlineColor = "";
            Value = "";
            Label = "";
        }

        public Dictionary<string, object> ToDictionary()
        {
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "symbol_type", SymbolType ?? "" },
                { "geometry_type", GeometryType ?? "" },
                { "color", Color ?? "" },
                { "value", Value ?? "" },
                { "label", Label ?? "" }
            };
            if (HasSize)
                result["size"] = ReferenceStyleSnapshot.Round(Size);
            if (HasOutlineWidth)
            {
                result["outline_color"] = OutlineColor ?? "";
                result["outline_width"] = ReferenceStyleSnapshot.Round(OutlineWidth);
            }
            if (HasBreakValue)
                result["break_value"] = ReferenceStyleSnapshot.Round(BreakValue);
            if (!String.IsNullOrEmpty(NativeClassId) && !String.IsNullOrEmpty(NativePayload))
            {
                result["native_class_id"] = NativeClassId;
                result["native_payload"] = NativePayload;
            }
            if (!String.IsNullOrEmpty(NativeError))
                result["native_error"] = NativeError;
            return result;
        }
    }

    internal sealed class ReferenceLabelStyle
    {
        public bool Enabled { get; set; }
        public string ClassName { get; set; }
        public string Expression { get; set; }
        public string Field { get; set; }
        public double FontSize { get; set; }
        public string Color { get; set; }
        public string WhereClause { get; set; }
        public string NativeClassId { get; set; }
        public string NativePayload { get; set; }
        public string NativeError { get; set; }

        public ReferenceLabelStyle()
        {
            ClassName = "";
            Expression = "";
            Field = "";
            Color = "";
            WhereClause = "";
        }

        public Dictionary<string, object> ToDictionary()
        {
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "enabled", Enabled },
                { "class_name", ClassName ?? "" },
                { "expression", Expression ?? "" },
                { "field", Field ?? "" },
                { "font_size", ReferenceStyleSnapshot.Round(FontSize) },
                { "color", Color ?? "" },
                { "where_clause", WhereClause ?? "" }
            };
            if (!String.IsNullOrEmpty(NativeClassId) && !String.IsNullOrEmpty(NativePayload))
            {
                result["native_class_id"] = NativeClassId;
                result["native_payload"] = NativePayload;
            }
            if (!String.IsNullOrEmpty(NativeError))
                result["native_error"] = NativeError;
            return result;
        }
    }

    internal sealed class ReferenceLayoutElementStyle
    {
        public string Name { get; set; }
        public string ElementType { get; set; }
        public string GeometryKind { get; set; }
        public double XMin { get; set; }
        public double YMin { get; set; }
        public double XMax { get; set; }
        public double YMax { get; set; }
        public bool HasBounds { get; set; }
        public string Text { get; set; }
        public double FontSize { get; set; }
        public string Color { get; set; }
        public double MapScale { get; set; }
        public bool HasMapScale { get; set; }
        public string MapName { get; set; }
        public string MapSurroundName { get; set; }
        public bool MapFrameAssociated { get; set; }
        public string MapSurroundKind { get; set; }
        public bool IsLegend { get; set; }
        public string NativeClassId { get; set; }
        public string NativePayload { get; set; }
        public string NativeError { get; set; }
        public string NativeSurroundClassId { get; set; }
        public string NativeSurroundPayload { get; set; }
        public string NativeSurroundError { get; set; }

        public ReferenceLayoutElementStyle()
        {
            Name = "";
            ElementType = "";
            GeometryKind = "";
            Text = "";
            Color = "";
            MapName = "";
            MapSurroundName = "";
            MapSurroundKind = "";
        }

        public Dictionary<string, object> ToDictionary()
        {
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "name", Name ?? "" },
                { "element_type", ElementType ?? "" },
                { "geometry_kind", GeometryKind ?? "" },
                { "text", Text ?? "" },
                { "font_size", ReferenceStyleSnapshot.Round(FontSize) },
                { "color", Color ?? "" },
                { "map_name", MapName ?? "" },
                { "map_surround_name", MapSurroundName ?? "" },
                { "map_frame_associated", MapFrameAssociated },
                { "map_surround_kind", MapSurroundKind ?? "" }
            };
            if (HasBounds)
            {
                result["bounds"] = new Dictionary<string, object>
                {
                    { "xmin", ReferenceStyleSnapshot.Round(XMin) },
                    { "ymin", ReferenceStyleSnapshot.Round(YMin) },
                    { "xmax", ReferenceStyleSnapshot.Round(XMax) },
                    { "ymax", ReferenceStyleSnapshot.Round(YMax) }
                };
            }
            if (HasMapScale)
                result["map_scale"] = ReferenceStyleSnapshot.Round(MapScale);
            if (!String.IsNullOrEmpty(NativeClassId) && !String.IsNullOrEmpty(NativePayload))
            {
                result["native_class_id"] = NativeClassId;
                result["native_payload"] = NativePayload;
            }
            if (!String.IsNullOrEmpty(NativeSurroundClassId) &&
                !String.IsNullOrEmpty(NativeSurroundPayload))
            {
                result["native_surround_class_id"] = NativeSurroundClassId;
                result["native_surround_payload"] = NativeSurroundPayload;
            }
            if (!String.IsNullOrEmpty(NativeError))
                result["native_error"] = NativeError;
            if (!String.IsNullOrEmpty(NativeSurroundError))
                result["native_surround_error"] = NativeSurroundError;
            return result;
        }

        // Verification output must expose whether a native style exists without
        // returning megabytes of Base64. Payload bytes themselves are never a
        // human-readable proof of visual equality.
        public Dictionary<string, object> ToVerificationDictionary()
        {
            Dictionary<string, object> result = ToDictionary();
            result.Remove("native_payload");
            result.Remove("native_surround_payload");
            result["native_payload_present"] = !String.IsNullOrEmpty(NativePayload);
            result["native_surround_payload_present"] =
                !String.IsNullOrEmpty(NativeSurroundPayload);
            return result;
        }
    }
}
