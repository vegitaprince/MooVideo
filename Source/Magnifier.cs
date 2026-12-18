using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace MooVideo;

internal sealed class MagnifierOverlay : Form
{
    public const double MinZoom = 0.5;
    public const double MaxZoom = 8.0;
    public const double DefaultZoom = 1.0;
    public const int MinDiameter = 120;
    public const int DefaultDiameter = 472;

    const int Pad = 14;
    const int DialWidth = 68;
    const int BridgeGap = 6;
    const int GripWidth = 16;
    const uint WdaExcludeFromCapture = 0x00000011;

    static readonly double[] MajorTicks = { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 2.5, 3.0, 4.0, 5.0, 6.0, 8.0 };

    enum DragMode { None, Move, Dial, Resize }

    readonly Form owner;
    readonly Control surface;
    readonly System.Windows.Forms.Timer renderTimer = new() { Interval = 25 };

    double targetZoom = DefaultZoom;
    double displayZoom = DefaultZoom;
    Point lensCenter;
    int desiredDiameter = DefaultDiameter;
    int lensDiameter = DefaultDiameter;
    bool dialOnLeft;
    bool rimHover;

    DragMode dragMode = DragMode.None;
    bool rightDown;
    Point dragStartScreen;
    Point dragStartCenter;
    Point dragStartCenterScreen;
    double dragStartLogZoom;
    double dragStartRimOffset;

    Bitmap? captureBuffer;
    Bitmap? frameBuffer;

    public event Action<double>? ZoomChanged;
    public event Action<int>? DiameterChanged;
    public event Action? DismissRequested;

    public double Zoom => targetZoom;
    public Point LensCenter => lensCenter;
    public int LensDiameter => lensDiameter;

    public MagnifierOverlay(Form owner, Control surface)
    {
        this.owner = owner;
        this.surface = surface;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TabStop = false;

        renderTimer.Tick += (_, _) => RenderFrame();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000;
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowDisplayAffinity(Handle, WdaExcludeFromCapture);
    }

    int MaxDiameterForSurface() => Math.Max(MinDiameter, Math.Min(surface.Width, surface.Height) - 16);
    int DialHeight => Math.Clamp((int)(lensDiameter * 0.56), 110, 210);
    int OverlayWidth => Pad + lensDiameter + BridgeGap + DialWidth + Pad;
    int OverlayHeight => Pad + lensDiameter + Pad;

    Point LocalLensCenter
    {
        get
        {
            int r = lensDiameter / 2;
            return !dialOnLeft
                ? new Point(Pad + r, Pad + r)
                : new Point(Pad + DialWidth + BridgeGap + r, Pad + r);
        }
    }

    Rectangle LocalDialRect
    {
        get
        {
            int r = lensDiameter / 2;
            int y = Pad + r - DialHeight / 2;
            return !dialOnLeft
                ? new Rectangle(Pad + lensDiameter + BridgeGap, y, DialWidth, DialHeight)
                : new Rectangle(Pad, y, DialWidth, DialHeight);
        }
    }

    public void Open()
    {
        targetZoom = DefaultZoom;
        displayZoom = DefaultZoom;
        desiredDiameter = DefaultDiameter;
        lensCenter = new Point(Math.Max(1, surface.Width / 2), Math.Max(1, surface.Height / 2));
        rimHover = false;
        SyncToSurface(false);
        if (!Visible) Show(owner);
        renderTimer.Start();
        RenderFrame();
    }

    public void CloseOverlay()
    {
        renderTimer.Stop();
        dragMode = DragMode.None;
        rightDown = false;
        rimHover = false;
        Capture = false;
        if (Visible) Hide();
    }

    public void SetLensDiameter(int diameter)
    {
        desiredDiameter = Math.Clamp(diameter, MinDiameter, MaxDiameterForSurface());
        lensDiameter = desiredDiameter;
        ClampCenter();
        UpdateDialSide();
        DiameterChanged?.Invoke(lensDiameter);
        if (Visible) RenderFrame();
    }

    public void SyncToSurface(bool renderNow = true)
    {
        if (surface.Width <= 0 || surface.Height <= 0) return;

        lensDiameter = Math.Clamp(desiredDiameter, MinDiameter, MaxDiameterForSurface());
        ClampCenter();
        UpdateDialSide();

        if (Visible && renderNow) RenderFrame();
    }

    void ClampCenter()
    {
        int r = lensDiameter / 2;
        int minX = Math.Min(surface.Width / 2, Math.Max(16, r / 2));
        int maxX = Math.Max(minX, surface.Width - minX);
        int minY = Math.Min(surface.Height / 2, Math.Max(16, r / 2));
        int maxY = Math.Max(minY, surface.Height - minY);
        lensCenter = new Point(Math.Clamp(lensCenter.X, minX, maxX), Math.Clamp(lensCenter.Y, minY, maxY));
    }

    void UpdateDialSide()
    {
        int r = lensDiameter / 2;
        int need = r + BridgeGap + DialWidth + 4;
        bool fitsRight = lensCenter.X + need <= surface.Width;
        bool fitsLeft = lensCenter.X - need >= 0;
        dialOnLeft = !fitsRight && fitsLeft;
    }

    public bool HitTestScreen(Point screenPoint)
    {
        if (!Visible) return false;
        var local = new Point(screenPoint.X - Left, screenPoint.Y - Top);
        return IsInLens(local, 6) || IsInDial(local, 4);
    }

    bool IsInLens(Point local, int margin = 0)
    {
        var c = LocalLensCenter;
        double dx = local.X - c.X;
        double dy = local.Y - c.Y;
        double r = lensDiameter / 2.0 + margin;
        return dx * dx + dy * dy <= r * r;
    }

    bool IsOnLensRim(Point local)
    {
        var c = LocalLensCenter;
        double dx = local.X - c.X;
        double dy = local.Y - c.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double r = lensDiameter / 2.0;
        return dist >= r - 11.0 && dist <= r + 5.0;
    }

    Cursor GetRimCursor(Point local)
    {
        var c = LocalLensCenter;
        double angle = Math.Atan2(local.Y - c.Y, local.X - c.X) * (180.0 / Math.PI);
        double a = ((angle % 180.0) + 180.0) % 180.0;
        if (a < 22.5 || a >= 157.5) return Cursors.SizeWE;
        if (a < 67.5) return Cursors.SizeNWSE;
        if (a < 112.5) return Cursors.SizeNS;
        return Cursors.SizeNESW;
    }

    bool IsInDial(Point local, int margin = 0)
    {
        var rect = LocalDialRect;
        rect.Inflate(margin, margin);
        return rect.Contains(local);
    }

    public void AdjustZoomByWheel(int wheelDelta)
    {
        if (wheelDelta == 0) return;
        double steps = wheelDelta / 120.0;
        double next = Math.Clamp(targetZoom * Math.Pow(1.15, steps), MinZoom, MaxZoom);
        bool crossedOne = (targetZoom < DefaultZoom && next > DefaultZoom) || (targetZoom > DefaultZoom && next < DefaultZoom);
        if ((crossedOne && Math.Abs(steps) <= 1.5) || Math.Abs(next - DefaultZoom) < 0.035) next = DefaultZoom;
        SetZoom(next, immediate: false);
    }

    public void SetZoom(double zoom, bool immediate = false)
    {
        double clamped = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(clamped - DefaultZoom) < 0.025) clamped = DefaultZoom;
        targetZoom = clamped;
        if (immediate) displayZoom = targetZoom;
        ZoomChanged?.Invoke(targetZoom);
        if (Visible) RenderFrame();
    }

    public void MoveLensCenter(Point newCenter)
    {
        lensCenter = newCenter;
        ClampCenter();
        UpdateDialSide();
        if (Visible) RenderFrame();
    }

    public Bitmap RenderSnapshotBitmap()
    {
        RenderFrame();
        if (frameBuffer == null) return new Bitmap(OverlayWidth, OverlayHeight, PixelFormat.Format32bppPArgb);
        return (Bitmap)frameBuffer.Clone();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right)
        {
            rightDown = true;
            Capture = true;
            return;
        }

        if (e.Button != MouseButtons.Left) return;

        if (IsInDial(e.Location, 3))
        {
            dragMode = DragMode.Dial;
            dragStartScreen = Cursor.Position;
            dragStartLogZoom = Math.Log2(targetZoom);
            Capture = true;
        }
        else if (IsOnLensRim(e.Location))
        {
            dragMode = DragMode.Resize;
            dragStartCenterScreen = surface.PointToScreen(lensCenter);
            var cur = Cursor.Position;
            double dist = Math.Sqrt(Math.Pow(cur.X - dragStartCenterScreen.X, 2) + Math.Pow(cur.Y - dragStartCenterScreen.Y, 2));
            dragStartRimOffset = dist - (lensDiameter / 2.0);
            Capture = true;
            if (Visible) RenderFrame();
        }
        else if (IsInLens(e.Location, 0))
        {
            dragMode = DragMode.Move;
            dragStartScreen = Cursor.Position;
            dragStartCenter = lensCenter;
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragMode == DragMode.Move)
        {
            var cur = Cursor.Position;
            MoveLensCenter(new Point(dragStartCenter.X + (cur.X - dragStartScreen.X), dragStartCenter.Y + (cur.Y - dragStartScreen.Y)));
            return;
        }

        if (dragMode == DragMode.Dial)
        {
            var cur = Cursor.Position;
            double dy = dragStartScreen.Y - cur.Y;
            double next = Math.Clamp(Math.Pow(2.0, dragStartLogZoom + dy / 72.0), MinZoom, MaxZoom);
            if (Math.Abs(next - DefaultZoom) < 0.03) next = DefaultZoom;
            SetZoom(next, immediate: true);
            return;
        }

        if (dragMode == DragMode.Resize)
        {
            var cur = Cursor.Position;
            double dist = Math.Sqrt(Math.Pow(cur.X - dragStartCenterScreen.X, 2) + Math.Pow(cur.Y - dragStartCenterScreen.Y, 2));
            int nextDiameter = (int)Math.Round((dist - dragStartRimOffset) * 2.0);
            SetLensDiameter(nextDiameter);
            return;
        }

        bool onDial = IsInDial(e.Location, 3);
        bool nextRimHover = !onDial && IsOnLensRim(e.Location);
        if (nextRimHover != rimHover)
        {
            rimHover = nextRimHover;
            if (Visible) RenderFrame();
        }

        Cursor = onDial ? Cursors.SizeNS
            : nextRimHover ? GetRimCursor(e.Location)
            : IsInLens(e.Location, 0) ? Cursors.SizeAll
            : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (rimHover)
        {
            rimHover = false;
            if (Visible) RenderFrame();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right && rightDown)
        {
            rightDown = false;
            Capture = false;
            DismissRequested?.Invoke();
            return;
        }

        if (e.Button == MouseButtons.Left && dragMode != DragMode.None)
        {
            bool wasResize = dragMode == DragMode.Resize;
            dragMode = DragMode.None;
            Capture = false;
            if (wasResize && Visible) RenderFrame();
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && IsInDial(e.Location, 3)) SetZoom(DefaultZoom);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        AdjustZoomByWheel(e.Delta);
    }

    void RenderFrame()
    {
        if (!IsHandleCreated || !Visible || owner.WindowState == FormWindowState.Minimized || surface.Width <= 0 || surface.Height <= 0)
            return;

        if (dragMode != DragMode.Dial)
        {
            double diff = targetZoom - displayZoom;
            displayZoom = Math.Abs(diff) < 0.002 ? targetZoom : displayZoom + diff * 0.34;
        }

        int ow = OverlayWidth;
        int oh = OverlayHeight;
        if (frameBuffer == null || frameBuffer.Width != ow || frameBuffer.Height != oh)
        {
            frameBuffer?.Dispose();
            frameBuffer = new Bitmap(ow, oh, PixelFormat.Format32bppPArgb);
        }

        double zoom = Math.Clamp(displayZoom, MinZoom, MaxZoom);
        double srcSize = lensDiameter / zoom;
        int capHalf = Math.Max(4, (int)Math.Ceiling(srcSize / 2.0) + 2);
        int capW = capHalf * 2;
        int capH = capHalf * 2;

        if (captureBuffer == null || captureBuffer.Width != capW || captureBuffer.Height != capH)
        {
            captureBuffer?.Dispose();
            captureBuffer = new Bitmap(capW, capH, PixelFormat.Format24bppRgb);
        }

        var screenCenter = surface.PointToScreen(lensCenter);
        var capRect = new Rectangle(screenCenter.X - capHalf, screenCenter.Y - capHalf, capW, capH);
        var surfaceScreen = new Rectangle(surface.PointToScreen(Point.Empty), surface.ClientSize);

        using (var gCap = Graphics.FromImage(captureBuffer))
        {
            gCap.Clear(Theme.Bg);
            var inter = Rectangle.Intersect(capRect, surfaceScreen);
            if (!inter.IsEmpty)
            {
                gCap.CopyFromScreen(inter.Left, inter.Top, inter.Left - capRect.Left, inter.Top - capRect.Top, inter.Size, CopyPixelOperation.SourceCopy);
            }
        }

        var localCenter = LocalLensCenter;
        var dialRect = LocalDialRect;
        int r = lensDiameter / 2;
        var lensRect = new Rectangle(localCenter.X - r, localCenter.Y - r, lensDiameter, lensDiameter);

        using (var g = Graphics.FromImage(frameBuffer))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            DrawDropShadows(g, lensRect, dialRect);
            DrawMechanicalBridge(g, localCenter, r, dialRect);
            DrawLens(g, lensRect, localCenter, capHalf, srcSize);
            DrawRotaryDial(g, dialRect, zoom);
        }

        var ptDst = new Point(screenCenter.X - localCenter.X, screenCenter.Y - localCenter.Y);
        var size = new Size(ow, oh);
        var ptSrc = Point.Empty;
        var blend = new Blend { Operation = 0, Flags = 0, Alpha = 255, Format = 1 };

        var dc = CreateCompatibleDC(IntPtr.Zero);
        var hbmp = frameBuffer.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(dc, hbmp);
        try
        {
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref ptDst, ref size, dc, ref ptSrc, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(hbmp);
            DeleteDC(dc);
        }
    }

    void DrawDropShadows(Graphics g, Rectangle lensRect, Rectangle dialRect)
    {
        for (int i = 4; i >= 1; i--)
        {
            int alpha = (5 - i) * 9;
            using var sb = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0));
            var lr = lensRect;
            lr.Offset(0, i);
            lr.Inflate(i * 2, i * 2);
            g.FillEllipse(sb, lr);

            var dr = dialRect;
            dr.Offset(0, i);
            dr.Inflate(i * 2, i * 2);
            using var path = RoundedRect(dr, 9 + i);
            g.FillPath(sb, path);
        }
    }

    void DrawMechanicalBridge(Graphics g, Point c, int r, Rectangle dialRect)
    {
        int bx = dialOnLeft ? dialRect.Right - 4 : c.X + r - 6;
        int bw = BridgeGap + 12;
        var bridge = new Rectangle(bx, c.Y - 11, bw, 22);
        using var bBrush = new LinearGradientBrush(bridge, Color.FromArgb(240, 44, 52, 60), Color.FromArgb(245, 18, 22, 27), LinearGradientMode.Vertical);
        g.FillRectangle(bBrush, bridge);
        using var topLine = new Pen(Color.FromArgb(140, 140, 154, 166), 1f);
        g.DrawLine(topLine, bridge.Left, bridge.Top, bridge.Right, bridge.Top);
        using var botLine = new Pen(Color.FromArgb(200, 6, 8, 10), 1f);
        g.DrawLine(botLine, bridge.Left, bridge.Bottom, bridge.Right, bridge.Bottom);
    }

    void DrawLens(Graphics g, Rectangle lensRect, Point c, int capHalf, double srcSize)
    {
        var innerRect = lensRect;
        innerRect.Inflate(-4, -4);

        var state = g.Save();
        using (var clipPath = new GraphicsPath())
        {
            clipPath.AddEllipse(innerRect);
            g.SetClip(clipPath);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            float halfSrc = (float)(srcSize / 2.0);
            var srcRect = new RectangleF(capHalf - halfSrc, capHalf - halfSrc, (float)srcSize, (float)srcSize);
            g.DrawImage(captureBuffer!, innerRect, srcRect, GraphicsUnit.Pixel);

            using var glassHighlight = new Pen(Color.FromArgb(36, 255, 255, 255), 2.5f);
            var glossRect = innerRect;
            glossRect.Inflate(-3, -3);
            g.DrawArc(glassHighlight, glossRect, 208f, 68f);

            using var innerShadow = new Pen(Color.FromArgb(64, 0, 0, 0), 2f);
            g.DrawEllipse(innerShadow, innerRect);

            using var tickPen = new Pen(Color.FromArgb(95, 220, 232, 240), 1.2f);
            int ir = innerRect.Width / 2;
            g.DrawLine(tickPen, c.X, c.Y - ir + 2, c.X, c.Y - ir + 7);
            g.DrawLine(tickPen, c.X, c.Y + ir - 7, c.X, c.Y + ir - 2);
            g.DrawLine(tickPen, c.X - ir + 2, c.Y, c.X - ir + 7, c.Y);
            g.DrawLine(tickPen, c.X + ir - 7, c.Y, c.X + ir - 2, c.Y);
        }
        g.Restore(state);

        using var outerHousing = new Pen(Color.FromArgb(245, 16, 20, 25), 4.5f);
        var outerRing = lensRect;
        outerRing.Inflate(-2, -2);
        g.DrawEllipse(outerHousing, outerRing);

        var bevelRect = lensRect;
        bevelRect.Inflate(-1, -1);
        using var bevelBrush = new LinearGradientBrush(bevelRect, Color.FromArgb(230, 148, 162, 174), Color.FromArgb(230, 46, 54, 62), 45f);
        using var bevelPen = new Pen(bevelBrush, 1.6f);
        g.DrawEllipse(bevelPen, bevelRect);

        if (rimHover || dragMode == DragMode.Resize)
        {
            using var rimGlow = new Pen(Color.FromArgb(215, 255, 166, 86), 2.2f);
            g.DrawEllipse(rimGlow, bevelRect);
        }

        using var innerLip = new Pen(Color.FromArgb(220, 8, 11, 14), 1f);
        g.DrawEllipse(innerLip, innerRect);
    }

    void DrawRotaryDial(Graphics g, Rectangle dialRect, double zoom)
    {
        using var housingPath = RoundedRect(dialRect, 9);
        using (var cylBrush = new LinearGradientBrush(dialRect, Color.Black, Color.Black, LinearGradientMode.Vertical))
        {
            var cb = new ColorBlend
            {
                Positions = new[] { 0.0f, 0.14f, 0.5f, 0.86f, 1.0f },
                Colors = new[]
                {
                    Color.FromArgb(245, 11, 14, 18),
                    Color.FromArgb(245, 25, 30, 36),
                    Color.FromArgb(245, 44, 52, 60),
                    Color.FromArgb(245, 24, 29, 35),
                    Color.FromArgb(245, 10, 13, 17)
                }
            };
            cylBrush.InterpolationColors = cb;
            g.FillPath(cylBrush, housingPath);
        }

        var gripRect = dialOnLeft
            ? new Rectangle(dialRect.Left + 2, dialRect.Top + 3, GripWidth, dialRect.Height - 6)
            : new Rectangle(dialRect.Right - GripWidth - 2, dialRect.Top + 3, GripWidth, dialRect.Height - 6);
        var scaleRect = dialOnLeft
            ? new Rectangle(gripRect.Right + 1, dialRect.Top + 3, dialRect.Right - gripRect.Right - 4, dialRect.Height - 6)
            : new Rectangle(dialRect.Left + 3, dialRect.Top + 3, gripRect.Left - dialRect.Left - 4, dialRect.Height - 6);

        double uCur = Math.Log2(zoom);
        double midY = dialRect.Top + dialRect.Height / 2.0;

        var state = g.Save();
        g.SetClip(housingPath);

        DrawKnurledGrip(g, gripRect, uCur);
        var scaleClip = new Rectangle(scaleRect.Left, scaleRect.Top, scaleRect.Width, Math.Max(20, scaleRect.Height - 20));
        var scaleState = g.Save();
        g.SetClip(scaleClip);
        DrawDrumScale(g, scaleRect, uCur, midY);
        g.Restore(scaleState);

        using var sepPen = new Pen(Color.FromArgb(190, 8, 10, 13), 1f);
        int sepX = dialOnLeft ? gripRect.Right : gripRect.Left;
        g.DrawLine(sepPen, sepX, dialRect.Top + 2, sepX, dialRect.Bottom - 2);

        DrawCenterIndexWindow(g, dialRect, scaleRect, midY, zoom);

        g.Restore(state);

        using var framePen = new Pen(Color.FromArgb(230, 96, 108, 120), 1.3f);
        g.DrawPath(framePen, housingPath);
        var innerDial = dialRect;
        innerDial.Inflate(-1, -1);
        using var innerPath = RoundedRect(innerDial, 8);
        using var darkInner = new Pen(Color.FromArgb(210, 8, 10, 12), 1f);
        g.DrawPath(darkInner, innerPath);
    }

    static void DrawKnurledGrip(Graphics g, Rectangle gripRect, double uCur)
    {
        using var gripBg = new LinearGradientBrush(gripRect, Color.FromArgb(255, 16, 20, 25), Color.FromArgb(255, 50, 58, 67), LinearGradientMode.Horizontal);
        g.FillRectangle(gripBg, gripRect);

        double midY = gripRect.Top + gripRect.Height / 2.0;
        double halfH = gripRect.Height / 2.0 - 2.0;
        const double step = 0.125;
        double phase = uCur * 2.5;
        double offset = ((phase % step) + step) % step;

        for (double a = -Math.PI / 2 + 0.08 + offset; a < Math.PI / 2 - 0.08; a += step)
        {
            double depth = Math.Cos(a);
            if (depth <= 0.12) continue;
            float y = (float)(midY - halfH * Math.Sin(a));
            int hiAlpha = Math.Clamp((int)(depth * 145), 18, 145);
            int loAlpha = Math.Clamp((int)(depth * 210), 25, 210);
            using var hi = new Pen(Color.FromArgb(hiAlpha, 152, 166, 180), 1f);
            using var lo = new Pen(Color.FromArgb(loAlpha, 6, 8, 10), 1.2f);
            g.DrawLine(hi, gripRect.Left + 2, y, gripRect.Right - 2, y);
            g.DrawLine(lo, gripRect.Left + 2, y + 1.3f, gripRect.Right - 2, y + 1.3f);
        }
    }

    void DrawDrumScale(Graphics g, Rectangle scaleRect, double uCur, double midY)
    {
        using var drumBg = new LinearGradientBrush(scaleRect, Color.Black, Color.Black, LinearGradientMode.Vertical);
        drumBg.InterpolationColors = new ColorBlend
        {
            Positions = new[] { 0.0f, 0.22f, 0.5f, 0.78f, 1.0f },
            Colors = new[]
            {
                Color.FromArgb(255, 9, 11, 14),
                Color.FromArgb(255, 20, 25, 30),
                Color.FromArgb(255, 31, 37, 44),
                Color.FromArgb(255, 20, 25, 30),
                Color.FromArgb(255, 9, 11, 14)
            }
        };
        g.FillRectangle(drumBg, scaleRect);

        double radiusY = scaleRect.Height * 0.46;
        const double radiansPerLog2 = Math.PI / 2.05;

        for (int i = 0; i < MajorTicks.Length - 1; i++)
        {
            double u0 = Math.Log2(MajorTicks[i]);
            double u1 = Math.Log2(MajorTicks[i + 1]);
            for (int sub = 1; sub <= 3; sub++)
            {
                double uSub = u0 + (u1 - u0) * (sub / 4.0);
                double theta = (uSub - uCur) * radiansPerLog2;
                if (Math.Abs(theta) >= Math.PI / 2 - 0.12) continue;

                double depth = Math.Cos(theta);
                float y = (float)(midY - radiusY * Math.Sin(theta));
                int alpha = Math.Clamp((int)(depth * 115), 16, 115);
                using var subPen = new Pen(Color.FromArgb(alpha, 168, 179, 187), 1f);
                float x1 = dialOnLeft ? scaleRect.Left + 2 : scaleRect.Right - 7;
                float x2 = dialOnLeft ? scaleRect.Left + 7 : scaleRect.Right - 2;
                g.DrawLine(subPen, x1, y, x2, y);
            }
        }

        float lastLabelY = float.MinValue;
        using var tickFont = new Font("Segoe UI", 7.6f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        foreach (double tick in MajorTicks)
        {
            double uTick = Math.Log2(tick);
            double theta = (uTick - uCur) * radiansPerLog2;
            if (Math.Abs(theta) >= Math.PI / 2 - 0.1) continue;

            double depth = Math.Cos(theta);
            float y = (float)(midY - radiusY * Math.Sin(theta));
            bool isUnity = Math.Abs(tick - 1.0) < 0.001;
            int alpha = Math.Clamp((int)(Math.Pow(depth, 0.85) * 245), 24, 245);
            var tickColor = isUnity ? Color.FromArgb(alpha, 140, 212, 255) : Color.FromArgb(alpha, 232, 238, 244);

            using var majorPen = new Pen(tickColor, isUnity ? 1.7f : 1.3f);
            float tx1 = dialOnLeft ? scaleRect.Left + 1 : scaleRect.Right - 11;
            float tx2 = dialOnLeft ? scaleRect.Left + 11 : scaleRect.Right - 1;
            g.DrawLine(majorPen, tx1, y, tx2, y);

            bool showLabel = ShouldShowMajorLabel(tick) && Math.Abs(y - lastLabelY) >= 12.5f;
            if (!showLabel) continue;

            lastLabelY = y;
            string text = FormatTick(tick);
            float labelX = dialOnLeft ? scaleRect.Left + 24f : scaleRect.Left + (scaleRect.Width - 11) / 2f;
            float scaleY = Math.Clamp((float)depth, 0.42f, 1.0f);

            var st = g.Save();
            g.TranslateTransform(labelX, y);
            g.ScaleTransform(1f, scaleY);
            using var txtBrush = new SolidBrush(tickColor);
            g.DrawString(text, tickFont, txtBrush, 0f, 0f, sf);
            g.Restore(st);
        }
    }

    static bool ShouldShowMajorLabel(double tick) =>
        tick is 0.5 or 0.75 or 1.0 or 1.5 or 2.0 or 3.0 or 4.0 or 6.0 or 8.0;

    static string FormatTick(double tick) =>
        tick < 1.0 ? tick.ToString("0.##") : $"{tick:0.##}×";

    void DrawCenterIndexWindow(Graphics g, Rectangle dialRect, Rectangle scaleRect, double midY, double zoom)
    {
        float bandTop = (float)(midY - 9);
        var band = new RectangleF(scaleRect.Left + 1, bandTop, scaleRect.Width - 2, 18);
        using var bandBrush = new SolidBrush(Color.FromArgb(46, 255, 255, 255));
        g.FillRectangle(bandBrush, band);
        using var bandBorder = new Pen(Color.FromArgb(110, 210, 224, 236), 1f);
        g.DrawLine(bandBorder, band.Left, band.Top, band.Right, band.Top);
        g.DrawLine(bandBorder, band.Left, band.Bottom, band.Right, band.Bottom);

        float ptrTipX = dialOnLeft ? scaleRect.Left + 12 : scaleRect.Right - 12;
        float ptrBaseX = dialOnLeft ? scaleRect.Left + 2 : scaleRect.Right - 2;
        var tri = new[]
        {
            new PointF(ptrTipX, (float)midY),
            new PointF(ptrBaseX, (float)(midY - 4.2)),
            new PointF(ptrBaseX, (float)(midY + 4.2))
        };
        using var amber = new SolidBrush(Color.FromArgb(255, 255, 146, 66));
        g.FillPolygon(amber, tri);

        using var hairLine = new Pen(Color.FromArgb(135, 255, 146, 66), 1f);
        float lineStart = dialOnLeft ? ptrTipX : scaleRect.Left + 2;
        float lineEnd = dialOnLeft ? scaleRect.Right - 2 : ptrTipX;
        g.DrawLine(hairLine, lineStart, (float)midY, lineEnd, (float)midY);

        var pill = new Rectangle(scaleRect.Left + 2, dialRect.Bottom - 20, scaleRect.Width - 4, 15);
        using var pillPath = RoundedRect(pill, 4);
        using var pillBg = new SolidBrush(Color.FromArgb(235, 12, 15, 19));
        g.FillPath(pillBg, pillPath);
        using var pillBorder = new Pen(Color.FromArgb(160, 74, 86, 98), 1f);
        g.DrawPath(pillBorder, pillPath);
        using var readFont = new Font("Segoe UI", 6.8f, FontStyle.Bold);
        using var sf = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var readBrush = new SolidBrush(Color.FromArgb(255, 240, 244, 248));
        g.DrawString($"{zoom:0.##}×", readFont, readBrush, pill, sf);
    }

    static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Max(2, radius * 2);
        d = Math.Min(d, Math.Min(rect.Width, rect.Height));
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            renderTimer.Stop();
            renderTimer.Dispose();
            captureBuffer?.Dispose();
            captureBuffer = null;
            frameBuffer?.Dispose();
            frameBuffer = null;
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend { public byte Operation, Flags, Alpha, Format; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref Point ptDst, ref Size size, IntPtr src, ref Point ptSrc, uint key, ref Blend blend, uint flags);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr dc);
}

internal sealed class MagnifierIntroCallout : Control
{
    int pointerX = 148;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int PointerX
    {
        get => pointerX;
        set { pointerX = value; Invalidate(); }
    }

    public event Action? Dismissed;

    public MagnifierIntroCallout()
    {
        Size = new Size(296, 74);
        BackColor = OverlayPanel.KeyColor;
        Cursor = Cursors.Hand;
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x00080000;
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.SetLayeredWindowAttributes(Handle, 0x010001, 255, 1);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Dismissed?.Invoke();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(OverlayPanel.KeyColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        int bodyH = Height - 10;
        var card = new Rectangle(1, 1, Width - 3, bodyH - 2);
        int tipX = Math.Clamp(pointerX, 18, Width - 18);

        using var bg = new SolidBrush(Theme.Panel);
        g.FillRoundedRectangle(bg, card, new Size(10, 10));

        var arrow = new[]
        {
            new Point(tipX - 8, card.Bottom - 1),
            new Point(tipX, Height - 2),
            new Point(tipX + 8, card.Bottom - 1)
        };
        g.FillPolygon(bg, arrow);

        using var border = new Pen(Color.FromArgb(235, 255, 166, 86), 1.5f);
        g.DrawRoundedRectangle(border, card, new Size(10, 10));
        g.DrawLine(border, tipX - 8, card.Bottom, tipX, Height - 2);
        g.DrawLine(border, tipX, Height - 2, tipX + 8, card.Bottom);
        using var patch = new Pen(Theme.Panel, 2f);
        g.DrawLine(patch, tipX - 6, card.Bottom, tipX + 6, card.Bottom);

        var badgeRect = new Rectangle(12, 14, 34, 34);
        using var badgeBg = new SolidBrush(Color.FromArgb(52, 255, 146, 66));
        g.FillRoundedRectangle(badgeBg, badgeRect, new Size(8, 8));
        using var iconFont = new Font(Theme.IconFontName, 14);
        Theme.DrawText(g, "\uE721", iconFont, Color.FromArgb(255, 255, 178, 102), badgeRect, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

        using var titleFont = Theme.Font(9.5f, FontStyle.Bold);
        using var subFont = Theme.Font(8.2f);
        Theme.DrawText(g, "돋보기 기능이 추가되었습니다.", titleFont, Theme.Text, new Rectangle(54, 10, Width - 66, 22));
        Theme.DrawText(g, "클릭·Z 켜기 · 휠 배율 · 테두리 크기 조절", subFont, Theme.Muted, new Rectangle(54, 33, Width - 66, 20));
    }
}
