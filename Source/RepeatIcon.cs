using System.Drawing.Drawing2D;

namespace MooVideo;

internal static class RepeatIcon
{
    internal static void Draw(Graphics g, Rectangle bounds, Color color, bool one)
    {
        var state = g.Save(); float size = Math.Min(bounds.Width, bounds.Height) * .64f;
        g.TranslateTransform(bounds.X + (bounds.Width - size) / 2, bounds.Y + (bounds.Height - size) / 2); g.ScaleTransform(size / 24, size / 24);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var top = new GraphicsPath(); top.AddLines([new PointF(3, 10), new PointF(3, 7), new PointF(6, 4), new PointF(20, 4)]); g.DrawPath(pen, top);
        g.DrawLines(pen, [new PointF(16, 1), new PointF(20, 4), new PointF(16, 7)]);
        using var bottom = new GraphicsPath(); bottom.AddLines([new PointF(21, 14), new PointF(21, 17), new PointF(18, 20), new PointF(4, 20)]); g.DrawPath(pen, bottom);
        g.DrawLines(pen, [new PointF(8, 17), new PointF(4, 20), new PointF(8, 23)]);
        if (one) { g.DrawLines(pen, [new PointF(10, 10), new PointF(12, 8), new PointF(12, 16)]); g.DrawLine(pen, 10, 16, 14, 16); }
        g.Restore(state);
    }
}
