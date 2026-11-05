using System;

namespace ArcMapAI
{
    // ArcObjects ExportFrame describes the on-screen rectangle. PixelBounds and
    // IActiveView.Output must instead describe the scaled output device rectangle.
    internal sealed class ExportDimensions
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int ScreenDpi { get; set; }
        public int OutputDpi { get; set; }
    }

    internal static class ExportGeometry
    {
        // Esri's high-resolution ActiveView sample uses the Windows screen DPI of
        // 96, not the requested export DPI, as the scale denominator.
        internal const int WindowsScreenDpi = 96;

        public static ExportDimensions Calculate(int frameWidth, int frameHeight, int outputDpi)
        {
            return Calculate(frameWidth, frameHeight, outputDpi, WindowsScreenDpi);
        }

        public static ExportDimensions Calculate(int frameWidth, int frameHeight, int outputDpi, int screenDpi)
        {
            if (frameWidth <= 0 || frameHeight <= 0)
                throw new ArgumentException("当前视图导出区域为空，请先正常显示地图视图。");
            if (outputDpi < 72 || outputDpi > 600)
                throw new ArgumentOutOfRangeException("outputDpi", "DPI 必须在 72-600 之间。");
            if (screenDpi <= 0)
                throw new ArgumentOutOfRangeException("screenDpi", "屏幕 DPI 必须大于 0。");
            int width = Scale(frameWidth, outputDpi, screenDpi);
            int height = Scale(frameHeight, outputDpi, screenDpi);
            return new ExportDimensions
            {
                Width = width,
                Height = height,
                ScreenDpi = screenDpi,
                OutputDpi = outputDpi
            };
        }

        private static int Scale(int pixels, int outputDpi, int screenDpi)
        {
            double scaled = Math.Round(pixels * (outputDpi / (double)screenDpi),
                MidpointRounding.AwayFromZero);
            if (scaled > Int32.MaxValue)
                throw new ArgumentOutOfRangeException("outputDpi", "导出像素尺寸超出 ArcMap 支持范围。");
            return Math.Max(1, (int)scaled);
        }
    }
}
