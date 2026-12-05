using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcMapAI
{
    internal static class CartographyMath
    {
        public static int ParseHexRgb(string value)
        {
            string hex = (value ?? "").Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal))
                hex = hex.Substring(1);
            if (hex.Length == 3)
                hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
            if (hex.Length != 6)
                throw new ArgumentException("颜色必须是 #RRGGBB 或 #RGB: " + value);
            int rgb;
            if (!Int32.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
                throw new ArgumentException("颜色必须是十六进制: " + value);
            return rgb;
        }

        public static double[] EqualIntervalBreaks(IList<double> sortedValues, int classCount)
        {
            if (sortedValues == null || sortedValues.Count < 2)
                throw new ArgumentException("分级至少需要 2 个数值。");
            if (classCount < 2)
                throw new ArgumentOutOfRangeException("classCount", "分级数至少为 2。");
            double minimum = sortedValues[0];
            double maximum = sortedValues[sortedValues.Count - 1];
            if (minimum == maximum)
                throw new ArgumentException("所有数值相同，无法分级。");
            double range = maximum - minimum;
            double[] breaks = new double[classCount + 1];
            breaks[0] = minimum;
            for (int i = 1; i <= classCount; i++)
                breaks[i] = minimum + range * i / classCount;
            breaks[classCount] = maximum;
            return breaks;
        }

        public static double[] QuantileBreaks(IList<double> sortedValues, int classCount)
        {
            if (sortedValues == null || sortedValues.Count < 2)
                throw new ArgumentException("分级至少需要 2 个数值。");
            if (classCount < 2)
                throw new ArgumentOutOfRangeException("classCount", "分级数至少为 2。");
            double minimum = sortedValues[0];
            double maximum = sortedValues[sortedValues.Count - 1];
            if (minimum == maximum)
                throw new ArgumentException("所有数值相同，无法分级。");
            List<double> breaks = new List<double>();
            breaks.Add(sortedValues[0]);
            for (int i = 1; i < classCount; i++)
            {
                int index = (int)Math.Floor((double)i * sortedValues.Count / classCount);
                if (index >= sortedValues.Count)
                    index = sortedValues.Count - 1;
                double candidate = sortedValues[index];
                if (candidate > breaks[breaks.Count - 1] && candidate < sortedValues[sortedValues.Count - 1])
                    breaks.Add(candidate);
            }
            if (classCount == 2 && breaks.Count == 1)
            {
                int left = (sortedValues.Count - 1) / 2;
                int right = sortedValues.Count / 2;
                double lower = sortedValues[left];
                double upper = sortedValues[right];
                while (left > 0 && lower == upper)
                    lower = sortedValues[--left];
                while (right < sortedValues.Count - 1 && lower == upper)
                    upper = sortedValues[++right];
                if (lower < upper)
                {
                    double midpoint = lower + (upper - lower) / 2.0;
                    if (midpoint > minimum && midpoint < maximum)
                        breaks.Add(midpoint);
                }
            }
            breaks.Add(sortedValues[sortedValues.Count - 1]);
            return breaks.ToArray();
        }
    }
}
