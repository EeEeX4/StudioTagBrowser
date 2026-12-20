using System;

// All positions are local to the IMGUI window. One snapshot per Layout event
// keeps hit testing, preview requests and rendering on the same page.
internal struct BrowserLayout
{
    internal const int MinWidth = 520, MinHeight = 350;
    internal const int Header = 46, Margin = 10, Row = 30, Caption = 34, Gap = 7;
    internal const int MinSidebar = 168, MaxSidebar = 480;
    internal int Width, Height, Sidebar, BodyTop, BodyBottom, GridX, GridY, GridWidth, GridHeight;
    internal int FooterY, BatchY, ProgressY, ChipY;
    internal int Columns, Rows, ImageSize, CardWidth, CardHeight, CaptionHeight, GridInset;
    internal bool CompactBatch;
    internal int Capacity { get { return Columns * Rows; } }

    internal static int SidebarLimit(int width)
    {
        return Math.Max(MinSidebar, Math.Min(MaxSidebar, width - 344));
    }

    internal static BrowserLayout Measure(int width, int height, int sidebar, int thumbnail,
        bool tools, bool chips, bool batch, bool progress)
    {
        var b = new BrowserLayout();
        b.Width = width;
        b.Height = height;
        b.Sidebar = Math.Max(MinSidebar, Math.Min(sidebar, SidebarLimit(width)));
        b.BodyTop = Header + (tools ? 34 : 0);
        b.FooterY = height - 40;
        b.CompactBatch = width < 810;
        b.BatchY = b.FooterY - (batch ? (b.CompactBatch ? 62 : 34) : 0);
        b.ProgressY = b.BatchY - (progress ? 30 : 0);
        b.BodyBottom = b.ProgressY;
        b.GridX = b.Sidebar + 2 * Margin;
        b.GridWidth = Math.Max(1, width - b.GridX - Margin);
        b.ChipY = b.BodyTop + 37;
        b.GridY = b.ChipY + (chips ? Row : 0);
        b.GridHeight = Math.Max(1, b.BodyBottom - b.GridY - 4);
        // A large size may not fit when all three toolbars are expanded.
        // Reduce only this layout's tile, keeping the user's preferred size.
        b.CaptionHeight = b.GridHeight < Caption + 56 ? 19 : Caption;
        b.ImageSize = Math.Max(1, Math.Min(thumbnail, Math.Min(b.GridWidth, b.GridHeight - b.CaptionHeight)));
        int minWidth = b.ImageSize < thumbnail ? Math.Max(84, b.ImageSize) : b.ImageSize;
        b.Columns = Math.Max(1, (b.GridWidth + Gap) / (minWidth + Gap));
        b.CardWidth = Math.Min(minWidth + 24, (b.GridWidth + Gap) / b.Columns - Gap);
        b.CardHeight = b.ImageSize + b.CaptionHeight;
        b.Rows = Math.Max(1, (b.GridHeight + Gap) / (b.CardHeight + Gap));
        b.GridInset = Math.Max(0, (b.GridWidth - b.Columns * (b.CardWidth + Gap) + Gap) / 2);
        return b;
    }

    internal static int PageFor(int firstIndex, int capacity, int count)
    {
        return Math.Max(0, Math.Min(firstIndex, count - 1)) / Math.Max(1, capacity);
    }
}
