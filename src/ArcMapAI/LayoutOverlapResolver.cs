using System;
using System.Collections.Generic;

namespace ArcMapAI
{
    internal sealed class LayoutOverlapPair
    {
        public int FirstIndex { get; set; }
        public int SecondIndex { get; set; }
        public string FirstName { get; set; }
        public string SecondName { get; set; }
        public string ElementType { get; set; }
        public string Kind { get; set; }
        public double OverlapRatio { get; set; }

        public static LayoutOverlapPair Create(ReferenceLayoutElementStyle first,
            ReferenceLayoutElementStyle second, int firstIndex, int secondIndex,
            string kind, double ratio)
        {
            return new LayoutOverlapPair
            {
                FirstIndex = firstIndex,
                SecondIndex = secondIndex,
                FirstName = first.Name ?? "",
                SecondName = second.Name ?? "",
                ElementType = first.ElementType ?? "",
                Kind = kind ?? "",
                OverlapRatio = ratio
            };
        }

        public Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                { "first_index", FirstIndex },
                { "second_index", SecondIndex },
                { "first_name", FirstName ?? "" },
                { "second_name", SecondName ?? "" },
                { "element_type", ElementType ?? "" },
                { "kind", Kind ?? "" },
                { "overlap_ratio", Math.Round(OverlapRatio, 4, MidpointRounding.AwayFromZero) }
            };
        }
    }

    internal sealed class LayoutOverlapReport
    {
        public List<int> RedundantIndices { get; set; }
        public List<LayoutOverlapPair> DuplicatePairs { get; set; }
        public List<LayoutOverlapPair> RemainingCollisions { get; set; }

        public LayoutOverlapReport()
        {
            RedundantIndices = new List<int>();
            DuplicatePairs = new List<LayoutOverlapPair>();
            RemainingCollisions = new List<LayoutOverlapPair>();
        }

        public bool Clean
        {
            get { return RedundantIndices.Count == 0 && RemainingCollisions.Count == 0; }
        }

        public Dictionary<string, object> ToDictionary()
        {
            List<object> indices = new List<object>();
            foreach (int index in RedundantIndices)
                indices.Add(index);
            List<object> duplicates = new List<object>();
            foreach (LayoutOverlapPair pair in DuplicatePairs)
                duplicates.Add(pair.ToDictionary());
            List<object> collisions = new List<object>();
            foreach (LayoutOverlapPair pair in RemainingCollisions)
                collisions.Add(pair.ToDictionary());
            return new Dictionary<string, object>
            {
                { "redundant_element_count", RedundantIndices.Count },
                { "redundant_element_indices", indices },
                { "duplicate_pair_count", DuplicatePairs.Count },
                { "duplicate_pairs", duplicates },
                { "remaining_collision_count", RemainingCollisions.Count },
                { "remaining_collisions", collisions },
                { "clean", Clean },
                { "duplicate_overlap_threshold", LayoutOverlapResolver.DuplicateOverlapThreshold },
                { "collision_overlap_threshold", LayoutOverlapResolver.CollisionOverlapThreshold }
            };
        }
    }

    internal sealed class LayoutPlacement
    {
        public string Key { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Resolved { get; set; }

        public LayoutPlacement Clone()
        {
            return new LayoutPlacement
            {
                Key = Key,
                X = X,
                Y = Y,
                Width = Width,
                Height = Height,
                Resolved = Resolved
            };
        }

        public Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                { "key", Key ?? "" },
                { "x", Math.Round(X, 6, MidpointRounding.AwayFromZero) },
                { "y", Math.Round(Y, 6, MidpointRounding.AwayFromZero) },
                { "width", Math.Round(Width, 6, MidpointRounding.AwayFromZero) },
                { "height", Math.Round(Height, 6, MidpointRounding.AwayFromZero) },
                { "resolved", Resolved }
            };
        }
    }

    // Pure geometry logic: no ArcObjects dependency, so overlap rules can be
    // unit-tested and reused by both reference replication and generic layout.
    internal static class LayoutOverlapResolver
    {
        internal const double DuplicateOverlapThreshold = 0.45;
        internal const double CollisionOverlapThreshold = 0.12;
        private const double AreaEpsilon = 0.000001;

        public static LayoutOverlapReport Analyze(
            IList<ReferenceLayoutElementStyle> elements)
        {
            LayoutOverlapReport report = new LayoutOverlapReport();
            if (elements == null || elements.Count < 2)
                return report;

            int count = elements.Count;
            int[] parent = new int[count];
            bool[] duplicate = new bool[count];
            for (int i = 0; i < count; i++)
                parent[i] = i;

            for (int first = 0; first < count; first++)
            {
                for (int second = first + 1; second < count; second++)
                {
                    ReferenceLayoutElementStyle a = elements[first];
                    ReferenceLayoutElementStyle b = elements[second];
                    if (!IsDuplicateCandidate(a, b))
                        continue;
                    double ratio = OverlapRatio(a, b);
                    Union(parent, first, second);
                    duplicate[first] = true;
                    duplicate[second] = true;
                    report.DuplicatePairs.Add(LayoutOverlapPair.Create(
                        a, b, first, second, "duplicate", ratio));
                }
            }

            Dictionary<int, List<int>> groups = new Dictionary<int, List<int>>();
            for (int index = 0; index < count; index++)
            {
                if (!duplicate[index])
                    continue;
                int root = Find(parent, index);
                if (!groups.ContainsKey(root))
                    groups[root] = new List<int>();
                groups[root].Add(index);
            }
            foreach (KeyValuePair<int, List<int>> group in groups)
            {
                // The last reference element is inserted last and is therefore
                // the visible/topmost instance after AddElement(element, 0).
                int keep = -1;
                foreach (int index in group.Value)
                    if (index > keep) keep = index;
                foreach (int index in group.Value)
                    if (index != keep) report.RedundantIndices.Add(index);
            }
            report.RedundantIndices.Sort();

            HashSet<int> redundant = new HashSet<int>(report.RedundantIndices);
            for (int first = 0; first < count; first++)
            {
                if (redundant.Contains(first))
                    continue;
                for (int second = first + 1; second < count; second++)
                {
                    if (redundant.Contains(second))
                        continue;
                    ReferenceLayoutElementStyle a = elements[first];
                    ReferenceLayoutElementStyle b = elements[second];
                    if (!IsCollisionCandidate(a, b))
                        continue;
                    double ratio = OverlapRatio(a, b);
                    report.RemainingCollisions.Add(LayoutOverlapPair.Create(
                        a, b, first, second, "collision", ratio));
                }
            }
            return report;
        }

        private static bool IsDuplicateCandidate(ReferenceLayoutElementStyle a,
            ReferenceLayoutElementStyle b)
        {
            if (!HasRectangle(a) || !HasRectangle(b))
                return false;
            if (!String.Equals(a.ElementType, "MapSurroundFrame", StringComparison.Ordinal) ||
                !String.Equals(b.ElementType, "MapSurroundFrame", StringComparison.Ordinal))
                return false;
            return SameElementIdentity(a, b) &&
                OverlapRatio(a, b) >= DuplicateOverlapThreshold;
        }

        // Native ArcObjects type is the strongest identity. The localized name
        // fallback keeps read-only MXD snapshots and simple test models useful
        // when their surround CLSID was not captured. Do not treat every
        // MapSurroundFrame as a legend: scale bars and north arrows must remain
        // distinct, even when one happens to overlap another.
        public static string MapSurroundKind(string name, string surroundName,
            string surroundClassId, bool isLegendObject, string knownKind = "")
        {
            if (!String.IsNullOrWhiteSpace(knownKind))
                return knownKind;
            if (isLegendObject)
                return "legend";
            if (!String.IsNullOrWhiteSpace(surroundClassId))
                return "clsid:" + surroundClassId.Trim().ToUpperInvariant();
            string value = ((name ?? "") + " " + (surroundName ?? "")).Trim();
            if (value.IndexOf("图例", StringComparison.OrdinalIgnoreCase) >= 0 ||
                value.IndexOf("legend", StringComparison.OrdinalIgnoreCase) >= 0)
                return "legend";
            if (value.Length == 0)
                return "";
            return "named:" + value.ToUpperInvariant();
        }

        public static bool SameElementIdentity(ReferenceLayoutElementStyle a,
            ReferenceLayoutElementStyle b)
        {
            if (a == null || b == null ||
                !String.Equals(a.ElementType, b.ElementType, StringComparison.Ordinal))
                return false;
            if (!String.Equals(a.ElementType, "MapSurroundFrame", StringComparison.Ordinal))
            {
                if (String.Equals(a.ElementType, "TextElement", StringComparison.Ordinal))
                    return String.Equals((a.Text ?? "").Trim(), (b.Text ?? "").Trim(),
                        StringComparison.Ordinal);
                return false;
            }
            string kindA = MapSurroundKind(a.Name, a.MapSurroundName,
                a.NativeSurroundClassId, a.IsLegend, a.MapSurroundKind);
            string kindB = MapSurroundKind(b.Name, b.MapSurroundName,
                b.NativeSurroundClassId, b.IsLegend, b.MapSurroundKind);
            return kindA.Length > 0 && String.Equals(kindA, kindB, StringComparison.Ordinal);
        }

        public static bool ShouldReplaceExistingElement(ReferenceLayoutElementStyle existing,
            IList<ReferenceLayoutElementStyle> referenceElements)
        {
            if (existing == null || referenceElements == null ||
                String.Equals(existing.ElementType, "MapFrame", StringComparison.Ordinal))
                return false;
            if (String.Equals(existing.ElementType, "TextElement", StringComparison.Ordinal))
            {
                if (String.IsNullOrWhiteSpace(existing.Text))
                    return false;
                foreach (ReferenceLayoutElementStyle reference in referenceElements)
                    if (SameElementIdentity(existing, reference)) return true;
                return false;
            }
            if (!String.Equals(existing.ElementType, "MapSurroundFrame", StringComparison.Ordinal))
                return false;
            foreach (ReferenceLayoutElementStyle reference in referenceElements)
            {
                if (!SameElementIdentity(existing, reference))
                    continue;
                // Same-kind existing surrounds are stale replicas once a full
                // reference layout is requested, even if localization renamed
                // Legend to 图例. Different kinds remain strictly untouched.
                return true;
            }
            return false;
        }

        private static bool IsCollisionCandidate(ReferenceLayoutElementStyle a,
            ReferenceLayoutElementStyle b)
        {
            if (!HasRectangle(a) || !HasRectangle(b))
                return false;
            // A MapFrame intentionally contains legends, scale bars and north
            // arrows; comparing it as another decoration would yield false alarms.
            if (String.Equals(a.ElementType, "MapFrame", StringComparison.Ordinal) ||
                String.Equals(b.ElementType, "MapFrame", StringComparison.Ordinal))
                return false;
            return OverlapRatio(a, b) >= CollisionOverlapThreshold;
        }

        private static string EffectiveName(ReferenceLayoutElementStyle element)
        {
            string name = element.Name ?? "";
            if (name.Trim().Length == 0)
                name = element.MapSurroundName ?? "";
            return name.Trim();
        }

        private static bool HasRectangle(ReferenceLayoutElementStyle element)
        {
            return element != null && element.HasBounds &&
                !String.Equals(element.GeometryKind, "point", StringComparison.Ordinal) &&
                element.XMax - element.XMin > AreaEpsilon &&
                element.YMax - element.YMin > AreaEpsilon;
        }

        public static double OverlapRatio(ReferenceLayoutElementStyle a,
            ReferenceLayoutElementStyle b)
        {
            if (!HasRectangle(a) || !HasRectangle(b))
                return 0.0;
            double width = Math.Min(a.XMax, b.XMax) - Math.Max(a.XMin, b.XMin);
            double height = Math.Min(a.YMax, b.YMax) - Math.Max(a.YMin, b.YMin);
            if (width <= 0 || height <= 0)
                return 0.0;
            double areaA = (a.XMax - a.XMin) * (a.YMax - a.YMin);
            double areaB = (b.XMax - b.XMin) * (b.YMax - b.YMin);
            double smaller = Math.Min(areaA, areaB);
            if (smaller <= AreaEpsilon)
                return 0.0;
            return width * height / smaller;
        }

        // Keep requested sizes and page coordinates where possible; if two
        // generic decorations collide, move the later one to the nearest free
        // candidate slot instead of stacking it at a shared fallback corner.
        public static void ResolvePlacements(IList<LayoutPlacement> requests,
            double pageWidth, double pageHeight)
        {
            if (requests == null)
                return;
            double pad = Math.Min(pageWidth, pageHeight) * 0.012;
            if (pad <= 0 || pageWidth <= pad * 2 || pageHeight <= pad * 2)
            {
                foreach (LayoutPlacement request in requests)
                    request.Resolved = false;
                return;
            }

            List<LayoutPlacement> accepted = new List<LayoutPlacement>();
            foreach (LayoutPlacement request in requests)
            {
                if (request == null)
                    continue;
                double width = Math.Min(request.Width, pageWidth - pad * 2);
                double height = Math.Min(request.Height, pageHeight - pad * 2);
                if (width <= 0 || height <= 0)
                {
                    request.Resolved = false;
                    continue;
                }
                LayoutPlacement candidate = FindFreeCandidate(request, accepted,
                    width, height, pad, pageWidth, pageHeight);
                request.X = candidate.X;
                request.Y = candidate.Y;
                request.Width = width;
                request.Height = height;
                request.Resolved = candidate.Resolved;
                accepted.Add(request.Clone());
            }
        }

        private static LayoutPlacement FindFreeCandidate(LayoutPlacement request,
            List<LayoutPlacement> accepted, double width, double height,
            double pad, double pageWidth, double pageHeight)
        {
            List<LayoutPlacement> candidates = new List<LayoutPlacement>();
            AddCandidate(candidates, request.Key, request.X, request.Y,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, request.X + width + pad, request.Y,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, request.X - width - pad, request.Y,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, request.X, request.Y + height + pad,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, request.X, request.Y - height - pad,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, pageWidth - width - pad, pad,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, pageWidth - width - pad,
                pageHeight - height - pad, width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, pad, pad,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, pad, pageHeight - height - pad,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, (pageWidth - width) / 2, pad,
                width, height, pad, pageWidth, pageHeight);
            AddCandidate(candidates, request.Key, (pageWidth - width) / 2,
                pageHeight - height - pad, width, height, pad, pageWidth, pageHeight);

            foreach (LayoutPlacement candidate in candidates)
            {
                bool overlaps = false;
                foreach (LayoutPlacement other in accepted)
                {
                    if (Intersects(candidate, other))
                    {
                        overlaps = true;
                        break;
                    }
                }
                if (!overlaps)
                {
                    candidate.Resolved = true;
                    return candidate;
                }
            }
            double maxX = Math.Max(pad, pageWidth - width - pad);
            double maxY = Math.Max(pad, pageHeight - height - pad);
            return new LayoutPlacement
            {
                Key = request.Key,
                X = Clamp(request.X, pad, maxX),
                Y = Clamp(request.Y, pad, maxY),
                Width = width,
                Height = height,
                Resolved = false
            };
        }

        private static void AddCandidate(List<LayoutPlacement> candidates,
            string key, double x, double y, double width, double height,
            double pad, double pageWidth, double pageHeight)
        {
            double maxX = Math.Max(pad, pageWidth - width - pad);
            double maxY = Math.Max(pad, pageHeight - height - pad);
            candidates.Add(new LayoutPlacement
            {
                Key = key,
                X = Clamp(x, pad, maxX),
                Y = Clamp(y, pad, maxY),
                Width = width,
                Height = height
            });
        }

        private static bool Intersects(LayoutPlacement a, LayoutPlacement b)
        {
            double width = Math.Min(a.X + a.Width, b.X + b.Width) -
                Math.Max(a.X, b.X);
            double height = Math.Min(a.Y + a.Height, b.Y + b.Height) -
                Math.Max(a.Y, b.Y);
            return width > AreaEpsilon && height > AreaEpsilon;
        }

        private static double Clamp(double value, double minimum, double maximum)
        {
            if (value < minimum) return minimum;
            if (value > maximum) return maximum;
            return value;
        }

        private static int Find(int[] parent, int value)
        {
            while (parent[value] != value)
            {
                parent[value] = parent[parent[value]];
                value = parent[value];
            }
            return value;
        }

        private static void Union(int[] parent, int first, int second)
        {
            int rootA = Find(parent, first);
            int rootB = Find(parent, second);
            if (rootA != rootB)
                parent[rootB] = rootA;
        }
    }
}
