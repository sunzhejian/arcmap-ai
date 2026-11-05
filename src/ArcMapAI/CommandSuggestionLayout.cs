using System;
using System.Drawing;

namespace ArcMapAI
{
    // Pure geometry shared by the docked and auto-hide hosts. The latter can
    // transiently report a very small size while ArcMap moves the child HWND.
    internal static class CommandSuggestionLayout
    {
        internal const int PreferredMinimumWidth = 220;

        internal static Rectangle Calculate(Size client, int inputTop, int itemHeight,
            int itemCount, int requestedHeight, int handleHeight)
        {
            int margin = 8;
            int width = Math.Max(1, client.Width - margin * 2);
            if (client.Width < PreferredMinimumWidth + margin * 2 ||
                client.Height < itemHeight + handleHeight + 16 || itemCount < 1)
                return Rectangle.Empty;

            int rowHeight = Math.Max(1, itemHeight);
            int bottom = Math.Max(handleHeight + 12, inputTop - 4);
            int maximumHeight = Math.Max(rowHeight + 2, bottom - margin - handleHeight);
            int maximumByItems = Math.Min(itemCount, 20) * rowHeight + 2;
            int minimumHeight = Math.Max(1, Math.Min(2, itemCount)) * rowHeight + 2;
            int height = Math.Max(minimumHeight, Math.Min(requestedHeight,
                Math.Min(maximumHeight, maximumByItems)));
            return new Rectangle(margin, bottom - height, width, height);
        }
    }
}
