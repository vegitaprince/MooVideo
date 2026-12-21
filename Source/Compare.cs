using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace MooVideo;

internal enum CompareMode
{
    None,
    SideBySide,
    AbSlider
}

internal static class CompareIcons
{
    public static void DrawDual(Graphics g, Rectangle bounds, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cx = bounds.Left + bounds.Width / 2;
        int cy = bounds.Top + bounds.Height / 2;
        var leftRect = new Rectangle(cx - 10, cy - 7, 9, 14);
        var rightRect = new Rectangle(cx + 1, cy - 7, 9, 14);
        using var pen = new Pen(color, 1.5f);
        g.DrawRoundedRectangle(pen, leftRect, new Size(2, 2));
        g.DrawRoundedRectangle(pen, rightRect, new Size(2, 2));
        using var fill = new SolidBrush(Color.FromArgb(70, color));
        g.FillRectangle(fill, leftRect.Left + 2, leftRect.Top + 2, leftRect.Width - 3, leftRect.Height - 3);
        g.FillRectangle(fill, rightRect.Left + 2, rightRect.Top + 2, rightRect.Width - 3, rightRect.Height - 3);
    }

    public static void DrawAb(Graphics g, Rectangle bounds, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cx = bounds.Left + bounds.Width / 2;
        int cy = bounds.Top + bounds.Height / 2;
        var outer = new Rectangle(cx - 10, cy - 7, 20, 14);
        using var pen = new Pen(color, 1.5f);
        g.DrawRoundedRectangle(pen, outer, new Size(3, 3));
        using var leftFill = new SolidBrush(Color.FromArgb(85, color));
        g.FillRectangle(leftFill, outer.Left + 2, outer.Top + 2, 8, outer.Height - 3);

        using var splitPen = new Pen(color, 1.8f);
        g.DrawLine(splitPen, cx, cy - 10, cx, cy + 10);

        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, new[]
        {
            new PointF(cx - 5.5f, cy),
            new PointF(cx - 2.2f, cy - 2.6f),
            new PointF(cx - 2.2f, cy + 2.6f)
        });
        g.FillPolygon(brush, new[]
        {
            new PointF(cx + 5.5f, cy),
            new PointF(cx + 2.2f, cy - 2.6f),
            new PointF(cx + 2.2f, cy + 2.6f)
        });
    }
}

internal sealed class AbSliderHandle : Control
{
    bool dragging;
    bool hover;

    public event Action<int>? DraggedToScreenX;
    public event Action? ResetRequested;

    public AbSliderHandle()
    {
        Width = 54;
        BackColor = OverlayPanel.KeyColor;
        Cursor = Cursors.SizeWE;
        TabStop = false;
        Visible = false;
        AccessibleName = "A | B 비교 슬라이더";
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

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            dragging = true;
            Capture = true;
            DraggedToScreenX?.Invoke(Cursor.Position.X);
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging)
        {
            DraggedToScreenX?.Invoke(Cursor.Position.X);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && dragging)
        {
            DraggedToScreenX?.Invoke(Cursor.Position.X);
            dragging = false;
            Capture = false;
            Invalidate();
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left)
        {
            dragging = false;
            Capture = false;
            ResetRequested?.Invoke();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(OverlayPanel.KeyColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        int cx = Width / 2;
        int cy = Height / 2;

        using (var shadowLine = new Pen(Color.FromArgb(180, 8, 10, 13), 4f))
            g.DrawLine(shadowLine, cx, 0, cx, Height);

        var lineColor = dragging || hover ? Color.FromArgb(255, 255, 176, 98) : Color.FromArgb(245, 240, 244, 248);
        using (var mainLine = new Pen(lineColor, 2f))
            g.DrawLine(mainLine, cx, 0, cx, Height);

        int r = 17;
        var knob = new Rectangle(cx - r, cy - r, r * 2, r * 2);
        using (var knobBg = new SolidBrush(Theme.Panel))
            g.FillEllipse(knobBg, knob);
        using (var knobPen = new Pen(lineColor, 2f))
            g.DrawEllipse(knobPen, knob);

        using var arrowBrush = new SolidBrush(Theme.Text);
        g.FillPolygon(arrowBrush, new[]
        {
            new PointF(cx - 9f, cy),
            new PointF(cx - 3.5f, cy - 4.5f),
            new PointF(cx - 3.5f, cy + 4.5f)
        });
        g.FillPolygon(arrowBrush, new[]
        {
            new PointF(cx + 9f, cy),
            new PointF(cx + 3.5f, cy - 4.5f),
            new PointF(cx + 3.5f, cy + 4.5f)
        });

        int badgeY = Math.Clamp(cy - 54, 52, Math.Max(52, Height - 110));
        using var badgeFont = Theme.Font(8.5f, FontStyle.Bold);
        DrawSideBadge(g, new Rectangle(1, badgeY, 19, 20), "A", badgeFont);
        DrawSideBadge(g, new Rectangle(Width - 20, badgeY, 19, 20), "B", badgeFont);
    }

    static void DrawSideBadge(Graphics g, Rectangle rect, string text, Font font)
    {
        using var bg = new SolidBrush(Color.FromArgb(235, 17, 20, 24));
        g.FillRoundedRectangle(bg, rect, new Size(5, 5));
        using var border = new Pen(Color.FromArgb(200, 78, 90, 102), 1f);
        g.DrawRoundedRectangle(border, rect, new Size(5, 5));
        Theme.DrawText(g, text, font, Theme.Text, rect, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}

internal sealed class CompareIntroCallout : Control
{
    int pointerX = 182;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int PointerX
    {
        get => pointerX;
        set { pointerX = value; Invalidate(); }
    }

    public event Action? Dismissed;

    public CompareIntroCallout()
    {
        Size = new Size(364, 92);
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

        var badgeRect = new Rectangle(12, 22, 38, 38);
        using var badgeBg = new SolidBrush(Color.FromArgb(52, 255, 146, 66));
        g.FillRoundedRectangle(badgeBg, badgeRect, new Size(8, 8));
        CompareIcons.DrawAb(g, badgeRect, Color.FromArgb(255, 255, 178, 102));

        using var titleFont = Theme.Font(9.4f, FontStyle.Bold);
        using var subFont = Theme.Font(8.2f);
        Theme.DrawText(g, "동시 재생 · A | B 슬라이드 비교 기능 추가", titleFont, Theme.Text, new Rectangle(58, 9, Width - 68, 22));
        Theme.DrawText(g, "버튼(V · B)을 누른 뒤 양쪽 화면에 영상을 드래그하세요", subFont, Theme.AccentInk, new Rectangle(58, 32, Width - 68, 20));
        Theme.DrawText(g, "비교 중에는 한 곡 반복이 자동 적용되며 끄면 복원됩니다", subFont, Theme.Muted, new Rectangle(58, 53, Width - 68, 20));
    }
}

public sealed partial class PlayerForm
{
    readonly Panel videoStage = new() { BackColor = Theme.Line };
    readonly Panel videoHost = new() { BackColor = Theme.Bg };
    readonly Panel compareHost = new() { BackColor = Theme.Bg, Visible = false };
    readonly VideoSurface compareSurface = new() { Empty = true, CompareSide = "B" };
    readonly AbSliderHandle abSliderHandle = new();
    readonly OverlayPanel compareBar = new() { Visible = false };
    readonly CompareIntroCallout compareIntro = new() { Visible = false };

    Label? compareNamesLabel;
    ToolButton? comparePickButton;
    ToolButton? compareSwapButton;
    ToolButton? compareAudioButton;
    ToolButton? compareSyncButton;
    ToolButton? compareCloseButton;

    Mpv? comparePlayer;
    string? compareFile;
    MediaInfo? compareInfo;
    CancellationTokenSource? compareProbeToken;
    CompareMode compareMode = CompareMode.None;
    double abSplit = 0.5;
    string compareAudio = "A";
    string? savedRepeatBeforeCompare;
    Point? compareDown;
    DateTime lastCompareDriftSync = DateTime.MinValue;
    DateTime compareIntroUntil = DateTime.MinValue;
    bool compareEofHandled;

    internal bool CompareActive => compareMode != CompareMode.None;

    void InitializeCompare()
    {
        videoHost.Controls.Add(video);
        compareHost.Controls.Add(compareSurface);
        videoStage.Controls.Add(videoHost);
        videoStage.Controls.Add(compareHost);
        compareIntro.Dismissed += DismissCompareIntro;

        compareSurface.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
            {
                if (magnifierActive) SetMagnifier(false);
                else ShowContext();
            }
        };
        compareSurface.DoubleClick += (_, _) => TogglePlay();
        compareSurface.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) compareDown = compareSurface.PointToScreen(e.Location); };
        compareSurface.MouseMove += (_, e) =>
        {
            if (compareDown is Point p && e.Button == MouseButtons.Left && !full)
            {
                var cur = compareSurface.PointToScreen(e.Location);
                if (Math.Abs(p.X - cur.X) + Math.Abs(p.Y - cur.Y) > 7)
                {
                    compareDown = null;
                    Native.ReleaseCapture();
                    Native.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
                }
            }
        };
        compareSurface.MouseUp += (_, _) => compareDown = null;
        compareSurface.AllowDrop = true;
        compareSurface.DragEnter += DragEnterFiles;
        compareSurface.DragOver += DragOverFiles;
        compareSurface.DragLeave += (_, _) => ClearCompareDropHover();
        compareSurface.DragDrop += DropFiles;
        video.DragLeave += (_, _) => ClearCompareDropHover();
        DragLeave += (_, _) => ClearCompareDropHover();

        abSliderHandle.DraggedToScreenX += screenX =>
        {
            if (videoStage.Width <= 4) return;
            var localX = videoStage.PointToClient(new Point(screenX, 0)).X;
            SetAbSplit((double)localX / videoStage.Width);
        };
        abSliderHandle.ResetRequested += () =>
        {
            SetAbSplit(0.5);
            status.Text = "A | B 슬라이더 50 : 50 중앙 정렬";
        };

        compareNamesLabel = Theme.Label("A | B 비교", 8.8f, Theme.Text);
        compareNamesLabel.AutoEllipsis = true;
        comparePickButton = Button("", "비교 영상(B) 선택 / 변경", ChooseCompareFile);
        comparePickButton.Text = "B 열기";
        compareSwapButton = Button("", "A 영상과 B 영상 위치 바꾸기", SwapCompareVideos);
        compareSwapButton.Text = "A↔B";
        compareAudioButton = Button("", "비교 오디오 출력 전환 (A / B / A+B)", CycleCompareAudio);
        compareAudioButton.Text = "소리 A";
        compareSyncButton = Button("", "B 영상 재생 위치를 A 영상에 즉시 동기화", SyncCompareNow);
        compareSyncButton.Text = "싱크";
        compareCloseButton = Button("\uE8BB", "비교 모드 닫기", () => SetCompareMode(CompareMode.None));

        foreach (var btn in new[] { comparePickButton, compareSwapButton, compareAudioButton, compareSyncButton, compareCloseButton })
            btn.BackColor = Theme.Field;

        compareBar.Controls.AddRange(new Control[]
        {
            compareNamesLabel, comparePickButton, compareSwapButton, compareAudioButton, compareSyncButton, compareCloseButton
        });
        compareBar.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new SolidBrush(Theme.Panel);
            g.FillRoundedRectangle(bg, new Rectangle(0, 0, compareBar.Width - 1, compareBar.Height - 1), new Size(10, 10));
            using var border = new Pen(Theme.Line, 1f);
            g.DrawRoundedRectangle(border, new Rectangle(0, 0, compareBar.Width - 1, compareBar.Height - 1), new Size(10, 10));
        };
    }

    internal void ClearCompareDropHover()
    {
        if (!video.DropHover && !compareSurface.DropHover) return;
        video.DropHover = false;
        compareSurface.DropHover = false;
        video.Invalidate();
        compareSurface.Invalidate();
    }

    void ShowCompareIntroIfNeeded(bool forceCheck = false)
    {
        if (!forceCheck && initialArgs.Contains("--ui-smoke")) return;
        if (prefs.CompareIntroShown) return;
        prefs.CompareIntroShown = true;
        prefs.MagnifierIntroShown = true;
        prefs.Save();
        DismissMagnifierIntro();

        dualPlayButton.Highlight = true;
        dualPlayButton.HighlightPulse = 1f;
        abCompareButton.Highlight = true;
        abCompareButton.HighlightPulse = 1f;
        dualPlayButton.Invalidate();
        abCompareButton.Invalidate();

        compareIntroUntil = DateTime.UtcNow.AddSeconds(14);
        compareIntro.Visible = true;
        LayoutPlayer();
    }

    void DismissCompareIntro()
    {
        if (!compareIntro.Visible && !dualPlayButton.Highlight && !abCompareButton.Highlight) return;
        compareIntro.Visible = false;
        compareIntroUntil = DateTime.MinValue;
        dualPlayButton.Highlight = false;
        abCompareButton.Highlight = false;
        dualPlayButton.Invalidate();
        abCompareButton.Invalidate();
    }

    void EnsureComparePlayer()
    {
        if (comparePlayer != null) return;
        if (!compareSurface.IsHandleCreated) compareSurface.CreateControl();
        comparePlayer = new Mpv(compareSurface.Handle);
        comparePlayer.Loaded += OnCompareLoaded;
        comparePlayer.Failed += msg =>
        {
            compareSurface.Empty = true;
            compareSurface.Invalidate();
            status.Text = "비교 영상(B) 재생 실패";
            Error(new Exception("비교 영상(B)을 재생할 수 없습니다.\n" + msg));
        };
        SyncCompareVolume();
    }

    void OnCompareLoaded()
    {
        if (comparePlayer == null || player == null) return;
        compareSurface.Empty = false;
        compareSurface.Invalidate();
        compareEofHandled = false;

        if (current != null)
        {
            double durB = comparePlayer.Number("duration");
            double targetPos = player.Number("time-pos");
            if (durB > 0) targetPos = Math.Clamp(targetPos, 0, Math.Max(0, durB - 0.02));
            if (targetPos > 0.02) comparePlayer.Seek(targetPos, false);
            comparePlayer.Set("speed", player.Number("speed", 1));
            comparePlayer.Set("pause", !player.Flag("pause") ? "no" : "yes");
            comparePlayer.Set("panscan", player.Number("panscan", 0));
            comparePlayer.Set("video-zoom", player.Number("video-zoom", 0));
            comparePlayer.Set("video-unscaled", player.Get("video-unscaled") == "yes" ? "yes" : "no");
        }
        else
        {
            comparePlayer.Set("speed", 1);
            comparePlayer.Set("pause", "no");
        }

        SyncCompareVolume();
        UpdateCompareBarText();
    }

    void ToggleDualPlay()
    {
        if (compareMode == CompareMode.SideBySide)
            SetCompareMode(CompareMode.None);
        else
            ActivateOrSwitchCompare(CompareMode.SideBySide);
    }

    void ToggleAbCompare()
    {
        if (compareMode == CompareMode.AbSlider)
            SetCompareMode(CompareMode.None);
        else
            ActivateOrSwitchCompare(CompareMode.AbSlider);
    }

    void ActivateOrSwitchCompare(CompareMode targetMode)
    {
        if (exportBusy)
        {
            status.Text = "편집 작업을 완료하거나 취소한 뒤 비교 기능을 사용해 주세요.";
            return;
        }
        SetCompareMode(targetMode);
    }

    internal void StartCompare(CompareMode mode, string secondFile)
    {
        if (!File.Exists(secondFile))
        {
            Error(new FileNotFoundException("비교할 파일을 찾을 수 없습니다.", secondFile));
            return;
        }
        ClearAnnotations();
        EnsureComparePlayer();
        LoadCompareFile(secondFile);
        SetCompareMode(mode);
    }

    internal async void LoadCompareFile(string file)
    {
        if (!File.Exists(file))
        {
            Error(new FileNotFoundException("비교할 파일을 찾을 수 없습니다.", file));
            return;
        }
        EnsureComparePlayer();
        compareFile = Path.GetFullPath(file);
        compareInfo = null;
        compareSurface.Empty = false;
        compareEofHandled = false;
        compareSurface.Invalidate();
        comparePlayer!.Command("loadfile", compareFile, "replace");
        UpdateCompareBarText();

        compareProbeToken?.Cancel();
        compareProbeToken = new CancellationTokenSource();
        var ct = compareProbeToken.Token;
        try
        {
            var infoB = await MediaTools.Probe(compareFile, ct);
            if (ct.IsCancellationRequested || compareFile != Path.GetFullPath(file)) return;
            compareInfo = infoB;
            UpdateCompareBarText();
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    void ChooseCompareFile()
    {
        using var d = new OpenFileDialog
        {
            Title = "비교할 두 번째 영상(B) 선택",
            Multiselect = false,
            Filter = "미디어 파일|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.mxf;*.m4v;*.ts;*.mpg;*.wmv;*.mp3;*.wav;*.flac|모든 파일|*.*"
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (!CompareActive)
            StartCompare(CompareMode.SideBySide, d.FileName);
        else
        {
            LoadCompareFile(d.FileName);
            status.Text = "비교 영상(B) 변경: " + Path.GetFileName(d.FileName);
        }
    }

    void SwapCompareVideos()
    {
        if (current == null || compareFile == null || player == null || comparePlayer == null) return;
        double savedPos = position;
        bool wasPaused = player.Flag("pause");
        string fileA = current;
        string fileB = compareFile;

        PlayFile(fileB, false);
        LoadCompareFile(fileA);
        BeginInvoke(async () =>
        {
            await Task.Delay(180);
            if (closing || player == null) return;
            if (savedPos > 0.05) SyncAllSeek(savedPos);
            player.Set("pause", wasPaused ? "yes" : "no");
            comparePlayer?.Set("pause", wasPaused ? "yes" : "no");
            status.Text = "A ↔ B 영상을 서로 바꿨습니다.";
        });
    }

    void CycleCompareAudio()
    {
        compareAudio = compareAudio == "A" ? "B" : compareAudio == "B" ? "AB" : "A";
        if (compareAudioButton != null)
        {
            compareAudioButton.Text = compareAudio == "AB" ? "소리 A+B" : $"소리 {compareAudio}";
            compareAudioButton.Invalidate();
        }
        SyncCompareVolume();
        status.Text = compareAudio == "A" ? "오디오 출력: A 영상만 재생"
            : compareAudio == "B" ? "오디오 출력: B 영상만 재생"
            : "오디오 출력: A + B 동시 재생";
    }

    internal void SyncCompareNow()
    {
        if (!CompareActive || player == null || comparePlayer == null || compareFile == null || current == null) return;
        double posA = player.Number("time-pos");
        double durB = comparePlayer.Number("duration");
        double target = durB > 0 ? Math.Clamp(posA, 0, Math.Max(0, durB - 0.02)) : Math.Max(0, posA);
        comparePlayer.Seek(target, false);
        comparePlayer.Set("speed", player.Number("speed", 1));
        comparePlayer.Set("pause", player.Flag("pause") ? "yes" : "no");
        status.Text = $"A · B 위치 동기화 완료 ({Clock(posA)})";
    }

    void ApplyRepeat(string mode, bool announce = false)
    {
        repeat = mode;
        loop.Selected = repeat != "off";
        loop.Invalidate();
        string label = "반복: " + (repeat == "off" ? "끔" : repeat == "one" ? "한 곡" : "목록");
        loop.AccessibleName = label;
        tips.SetToolTip(loop, label);
        if (announce) status.Text = label;
    }

    internal void SetCompareMode(CompareMode mode)
    {
        bool wasActive = CompareActive;
        if (mode != CompareMode.None)
        {
            DismissCompareIntro();
            ClearAnnotations();
            if (compareFile != null) EnsureComparePlayer();
            if (!wasActive)
            {
                savedRepeatBeforeCompare = repeat;
                ApplyRepeat("one");
            }
        }

        compareMode = mode;
        dualPlayButton.Selected = mode == CompareMode.SideBySide;
        abCompareButton.Selected = mode == CompareMode.AbSlider;
        dualPlayButton.Invalidate();
        abCompareButton.Invalidate();

        video.CompareSide = mode == CompareMode.None ? "" : "A";
        compareSurface.CompareSide = "B";
        compareSurface.Empty = compareFile == null;
        ClearCompareDropHover();

        if (mode == CompareMode.None)
        {
            comparePlayer?.Set("pause", "yes");
            if (compareAudio == "B" && player != null) player.Set("mute", "no");
            if (wasActive && savedRepeatBeforeCompare != null)
            {
                ApplyRepeat(savedRepeatBeforeCompare);
                savedRepeatBeforeCompare = null;
            }
            video.VisibleZone = null;
            compareSurface.VisibleZone = null;
            compareHost.Visible = false;
            abSliderHandle.Visible = false;
            compareBar.Visible = false;
            video.Invalidate();
            UpdateCompareBarText();
            LayoutPlayer();
            status.Text = "단일 영상 모드로 돌아왔습니다.";
            return;
        }

        SyncCompareVolume();
        if (compareFile != null && current != null) SyncCompareNow();
        video.Invalidate();
        compareSurface.Invalidate();
        UpdateCompareBarText();
        LayoutPlayer();

        if (current == null || compareFile == null)
        {
            status.Text = mode == CompareMode.SideBySide
                ? "동시 재생 켜짐 (한 곡 반복) · 비어 있는 영역에 영상 파일을 드래그해 놓으세요"
                : "A | B 비교 켜짐 (한 곡 반복) · 왼쪽(A) 또는 오른쪽(B)에 영상 파일을 드래그해 놓으세요";
        }
        else
        {
            status.Text = mode == CompareMode.SideBySide
                ? "2개 영상 동시 재생 모드 (한 곡 반복 자동 적용)"
                : "A | B 슬라이드 비교 모드 (한 곡 반복 자동 적용) · 가운데 구분선을 드래그하세요";
        }
    }

    internal void SetAbSplit(double ratio)
    {
        abSplit = Math.Clamp(ratio, 0.02, 0.98);
        LayoutCompare();
    }

    internal int CurrentCompareSplitX()
    {
        int w = Math.Max(2, videoStage.Width);
        return compareMode == CompareMode.AbSlider
            ? Math.Clamp((int)Math.Round(w * abSplit), 2, Math.Max(2, w - 2))
            : w / 2;
    }

    void UpdateCompareBarText()
    {
        if (compareNamesLabel == null) return;
        string nameA = current != null ? Path.GetFileName(current) : "드래그 대기";
        string nameB = compareFile != null ? Path.GetFileName(compareFile) : "드래그 대기";
        compareNamesLabel.Text = $"A: {nameA}   |   B: {nameB}";
        if (CompareActive)
        {
            title.Text = $"[A] {nameA}   |   [B] {nameB}   ·   MooVideo";
            Text = title.Text;
        }
        else if (current != null)
        {
            title.Text = $"{Path.GetFileName(current)}   ·   MooVideo";
            Text = title.Text;
        }
        else
        {
            title.Text = "MooVideo";
            Text = title.Text;
        }
    }

    void LayoutCompare()
    {
        int w = Math.Max(1, videoStage.Width);
        int h = Math.Max(1, videoStage.Height);

        if (compareMode == CompareMode.None)
        {
            compareHost.Visible = false;
            abSliderHandle.Visible = false;
            video.VisibleZone = null;
            compareSurface.VisibleZone = null;
            videoHost.SetBounds(0, 0, w, h);
            video.SetBounds(0, 0, w, h);
        }
        else if (compareMode == CompareMode.SideBySide)
        {
            abSliderHandle.Visible = false;
            int leftW = Math.Max(1, (w - 2) / 2);
            int rightW = Math.Max(1, w - 2 - leftW);
            video.VisibleZone = null;
            compareSurface.VisibleZone = null;
            videoHost.SetBounds(0, 0, leftW, h);
            video.SetBounds(0, 0, leftW, h);
            compareHost.SetBounds(leftW + 2, 0, rightW, h);
            compareSurface.SetBounds(0, 0, rightW, h);
            compareHost.Visible = true;
            if (video.Empty) video.Invalidate();
            if (compareSurface.Empty) compareSurface.Invalidate();
        }
        else
        {
            int splitX = Math.Clamp((int)Math.Round(w * abSplit), 2, Math.Max(2, w - 2));
            video.VisibleZone = new Rectangle(0, 0, splitX, h);
            compareSurface.VisibleZone = new Rectangle(splitX, 0, Math.Max(1, w - splitX), h);
            videoHost.SetBounds(0, 0, splitX, h);
            video.SetBounds(0, 0, w, h);
            compareHost.SetBounds(splitX, 0, Math.Max(1, w - splitX), h);
            compareSurface.SetBounds(-splitX, 0, w, h);
            compareHost.Visible = true;
            if (video.Empty) video.Invalidate();
            if (compareSurface.Empty) compareSurface.Invalidate();

            abSliderHandle.SetBounds(videoStage.Left + splitX - abSliderHandle.Width / 2, videoStage.Top, abSliderHandle.Width, h);
            abSliderHandle.Visible = true;
            abSliderHandle.Invalidate();
        }

        if (CompareActive && compareNamesLabel != null && comparePickButton != null && compareSwapButton != null &&
            compareAudioButton != null && compareSyncButton != null && compareCloseButton != null)
        {
            int barW = Math.Clamp(w - 24, 280, 620);
            int barX = videoStage.Left + (w - barW) / 2;
            int barY = full ? 12 : 48;
            compareBar.SetBounds(barX, barY, barW, 38);

            int rx = barW - 6;
            rx -= 32; compareCloseButton.SetBounds(rx, 3, 32, 32); rx -= 4;
            rx -= 46; compareSyncButton.SetBounds(rx, 3, 46, 32); rx -= 4;
            rx -= 62; compareAudioButton.SetBounds(rx, 3, 62, 32); rx -= 4;
            rx -= 48; compareSwapButton.SetBounds(rx, 3, 48, 32); rx -= 4;
            rx -= 52; comparePickButton.SetBounds(rx, 3, 52, 32); rx -= 8;

            bool showLabels = rx >= 70;
            compareNamesLabel.Visible = showLabels;
            if (showLabels) compareNamesLabel.SetBounds(12, 4, Math.Max(40, rx - 12), 30);
            compareBar.Invalidate();
        }
    }

    void UpdateCompareVisibility(bool chromeVisible)
    {
        compareBar.Visible = CompareActive && chromeVisible;
        if (!CompareActive && abSliderHandle.Visible) abSliderHandle.Visible = false;
    }

    void TickCompare()
    {
        if (compareIntro.Visible)
        {
            if (DateTime.UtcNow >= compareIntroUntil)
            {
                DismissCompareIntro();
            }
            else
            {
                float pulse = (float)(0.5 + 0.5 * Math.Sin(Environment.TickCount64 / 190.0));
                dualPlayButton.HighlightPulse = pulse;
                abCompareButton.HighlightPulse = pulse;
                dualPlayButton.Invalidate();
                abCompareButton.Invalidate();
            }
        }

        if (comparePlayer == null) return;
        comparePlayer.Poll();
        if (compareSurface.IsHandleCreated)
        {
            Native.EnumChildWindows(compareSurface.Handle, (h, _) => { Native.EnableWindow(h, false); return true; }, IntPtr.Zero);
        }

        if (!CompareActive || compareFile == null) return;

        if (current == null)
        {
            if (!shuttle && comparePlayer.Flag("eof-reached") && !compareEofHandled)
            {
                compareEofHandled = true;
                if (repeat == "one" || repeat == "all")
                {
                    comparePlayer.Seek(0);
                    comparePlayer.Set("pause", "no");
                    compareEofHandled = false;
                }
            }
            return;
        }

        if (player == null) return;

        bool pausedA = player.Flag("pause");
        double posA = player.Number("time-pos");
        double posB = comparePlayer.Number("time-pos");
        double durB = comparePlayer.Number("duration");
        bool bAtEnd = durB > 0 && posA >= durB - 0.05;

        if (!bAtEnd && comparePlayer.Flag("pause") != pausedA)
        {
            if (!pausedA && comparePlayer.Flag("eof-reached") && durB > 0 && posA < durB - 0.1)
                comparePlayer.Seek(posA, false);
            comparePlayer.Set("pause", pausedA ? "yes" : "no");
        }

        double speedA = player.Number("speed", 1);
        if (Math.Abs(comparePlayer.Number("speed", 1) - speedA) > 0.01)
            comparePlayer.Set("speed", speedA);

        var now = DateTime.UtcNow;
        if (!pausedA && !shuttle && durB > 0 && posA < durB - 0.15 && Math.Abs(posA - posB) > 0.25 && (now - lastCompareDriftSync).TotalMilliseconds > 650)
        {
            lastCompareDriftSync = now;
            comparePlayer.Seek(posA, false);
        }
    }

    internal void SyncAllSeek(double seconds)
    {
        bool playingA = player != null && !player.Flag("pause") && !player.Flag("eof-reached");
        player?.Seek(seconds);
        eofHandled = false;
        if (CompareActive && comparePlayer != null && compareFile != null)
        {
            double durB = comparePlayer.Number("duration");
            double target = durB > 0 ? Math.Clamp(seconds, 0, Math.Max(0, durB - 0.02)) : Math.Max(0, seconds);
            comparePlayer.Seek(target, false);
            compareEofHandled = false;
            if ((playingA || current == null) && (durB <= 0 || target < durB - 0.05))
                comparePlayer.Set("pause", "no");
        }
    }

    void SyncCompareVolume()
    {
        if (player == null) return;
        double vol = player.Number("volume", 65);
        bool globalMute = player.Flag("mute");

        if (comparePlayer != null)
        {
            comparePlayer.Set("volume", vol);
            if (!CompareActive)
            {
                comparePlayer.Set("mute", "yes");
            }
            else if (current == null)
            {
                comparePlayer.Set("mute", globalMute ? "yes" : "no");
            }
            else if (compareAudio == "A")
            {
                comparePlayer.Set("mute", "yes");
            }
            else if (compareAudio == "B")
            {
                player.Set("mute", "yes");
                comparePlayer.Set("mute", "no");
            }
            else
            {
                comparePlayer.Set("mute", globalMute ? "yes" : "no");
            }
        }
    }

    Bitmap CaptureCompareFrame()
    {
        var tempA = Path.Combine(Preferences.DataDirectory, "frameA-" + Guid.NewGuid().ToString("N") + ".png");
        var tempB = Path.Combine(Preferences.DataDirectory, "frameB-" + Guid.NewGuid().ToString("N") + ".png");
        Directory.CreateDirectory(Preferences.DataDirectory);
        try
        {
            player!.Command("screenshot-to-file", tempA, "video");
            comparePlayer!.Command("screenshot-to-file", tempB, "video");
            using var bmpA = new Bitmap(tempA);
            using var bmpB = new Bitmap(tempB);

            if (compareMode == CompareMode.SideBySide)
            {
                int outH = Math.Max(bmpA.Height, bmpB.Height);
                int wA = (int)Math.Round(bmpA.Width * (outH / (double)Math.Max(1, bmpA.Height)));
                int wB = (int)Math.Round(bmpB.Width * (outH / (double)Math.Max(1, bmpB.Height)));
                var combined = new Bitmap(wA + 2 + wB, outH);
                using var g = Graphics.FromImage(combined);
                g.Clear(Theme.Line);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmpA, new Rectangle(0, 0, wA, outH));
                g.DrawImage(bmpB, new Rectangle(wA + 2, 0, wB, outH));
                return combined;
            }
            else
            {
                int outW = Math.Max(bmpA.Width, bmpB.Width);
                int outH = Math.Max(bmpA.Height, bmpB.Height);
                int splitPx = Math.Clamp((int)Math.Round(outW * abSplit), 1, Math.Max(1, outW - 1));
                var combined = new Bitmap(outW, outH);
                using var g = Graphics.FromImage(combined);
                g.Clear(Theme.Bg);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                var stateA = g.Save();
                g.SetClip(new Rectangle(0, 0, splitPx, outH));
                g.DrawImage(bmpA, new Rectangle(0, 0, outW, outH));
                g.Restore(stateA);

                var stateB = g.Save();
                g.SetClip(new Rectangle(splitPx, 0, outW - splitPx, outH));
                g.DrawImage(bmpB, new Rectangle(0, 0, outW, outH));
                g.Restore(stateB);

                using var linePen = new Pen(Color.FromArgb(240, 244, 248), 2f);
                g.DrawLine(linePen, splitPx, 0, splitPx, outH);
                return combined;
            }
        }
        finally
        {
            if (File.Exists(tempA)) File.Delete(tempA);
            if (File.Exists(tempB)) File.Delete(tempB);
        }
    }

    void DisposeCompare()
    {
        compareProbeToken?.Cancel();
        compareProbeToken?.Dispose();
        compareProbeToken = null;
        comparePlayer?.Dispose();
        comparePlayer = null;
    }
}
