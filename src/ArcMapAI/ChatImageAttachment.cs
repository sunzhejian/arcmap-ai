using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace ArcMapAI
{
    internal sealed class ChatImageAttachment
    {
        private const int MaxEdge = 1600;
        private const long JpegQuality = 86L;

        public byte[] JpegBytes { get; private set; }
        public string DataUrl { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public string SourcePath { get; private set; }

        private ChatImageAttachment(byte[] jpegBytes, int width, int height)
        {
            JpegBytes = jpegBytes;
            Width = width;
            Height = height;
            DataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpegBytes);
        }

        public static ChatImageAttachment FromImage(Image source)
        {
            if (source == null || source.Width <= 0 || source.Height <= 0)
                return null;
            double scale = Math.Min(1.0, (double)MaxEdge / Math.Max(source.Width, source.Height));
            int width = Math.Max(1, (int)Math.Round(source.Width * scale));
            int height = Math.Max(1, (int)Math.Round(source.Height * scale));
            using (Bitmap target = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                using (Graphics graphics = Graphics.FromImage(target))
                {
                    graphics.Clear(Color.White);
                    graphics.CompositingMode = CompositingMode.SourceOver;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.SmoothingMode = SmoothingMode.HighQuality;
                    graphics.DrawImage(source, new Rectangle(0, 0, width, height));
                }
                using (MemoryStream output = new MemoryStream())
                {
                    ImageCodecInfo jpeg = FindJpegCodec();
                    if (jpeg == null)
                    {
                        target.Save(output, ImageFormat.Jpeg);
                    }
                    else
                    {
                        using (EncoderParameters parameters = new EncoderParameters(1))
                        {
                            parameters.Param[0] = new EncoderParameter(Encoder.Quality, JpegQuality);
                            target.Save(output, jpeg, parameters);
                        }
                    }
                    return new ChatImageAttachment(output.ToArray(), width, height);
                }
            }
        }

        public static ChatImageAttachment FromFile(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;
            using (Image image = Image.FromFile(path))
            {
                ChatImageAttachment attachment = FromImage(image);
                if (attachment != null)
                    attachment.SourcePath = Path.GetFullPath(path);
                return attachment;
            }
        }

        private static ImageCodecInfo FindJpegCodec()
        {
            foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
            {
                if (String.Equals(codec.MimeType, "image/jpeg", StringComparison.OrdinalIgnoreCase))
                    return codec;
            }
            return null;
        }
    }
}
