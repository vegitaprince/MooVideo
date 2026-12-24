using System.Globalization;
using System.Text.Json;
using System.Diagnostics;
namespace MooVideo;
public sealed partial class PlayerForm:Form,IMessageFilter
{
    readonly Preferences prefs=Preferences.Load();
    readonly VideoSurface video=new();
    readonly OverlayPanel bottom=new(),header=new();readonly Panel side=new(){BackColor=Theme.Panel,Visible=false},volumePopup=new(){BackColor=Theme.Panel,Visible=false};
    readonly Label title=Theme.Label("MooVideo",10),time=Theme.Label("00:00 / 00:00",9,Theme.Text),status=Theme.Label("READY",9,Theme.Muted),volumeState=Theme.Label("65%",9,Theme.Text);
    readonly VolumeSlider volumeSlider=new();
    readonly SeekBar seek=new(); readonly ToolTip tips=new(){BackColor=Theme.Field,ForeColor=Theme.Text,InitialDelay=450};
    readonly SeekHitTarget seekHit;
    readonly System.Windows.Forms.Timer timer=new(){Interval=50},wheelTimer=new(){Interval=240};
    readonly List<ToolButton> leftButtons=new(),rightButtons=new();
    readonly ToolButton play,volume,speed,windowSize,loop,magnifierButton,dualPlayButton,abCompareButton,playlistButton,folderButton,editButton,screenshotSaveButton,screenshotCopyButton,headerClose;
    readonly GradientShade topShade=new(true),bottomShade=new(false);
    readonly List<ResizeEdge> edges=new();
    MagnifierOverlay? magnifier;
    readonly MagnifierIntroCallout magnifierIntro=new(){Visible=false};
    DateTime magnifierIntroUntil=DateTime.MinValue;
    bool magnifierActive=>magnifier is {Visible:true};
    bool firstVideoSized;
    bool playbackStarted;
    readonly ToolButton startupDefaults;
    DateTime volumeFeedbackUntil=DateTime.MinValue;
    readonly List<string> playlist=new(); Mpv? player; string? current; MediaInfo? info;
    double position,duration,markIn=-1,markOut=-1; int index=-1; bool eofHandled,shuttle,full,shuttleResume,sideOpen; string repeat="off"; Point? videoDown,lastPointer;
    DateTime lastWheel=DateTime.MinValue,lastSave=DateTime.UtcNow,lastPointerMove=DateTime.MinValue,lastVolumeHover=DateTime.MinValue; int wheelBurst,lastDirection;
    Rectangle restoreBounds; FormWindowState restoreState; CancellationTokenSource? probeToken; string sideMode="";
    readonly string[] initialArgs;
    readonly string[] startupFiles;
    readonly SingleInstance? singleInstance;
    bool checkAfterStartupFile;
    bool closing;
    public PlayerForm(string[] args, SingleInstance? instance = null)
    {
        initialArgs=args; singleInstance=instance; Text="MooVideo";Name="MooVideo";BackColor=Theme.Bg;ForeColor=Theme.Text;Font=Theme.Font();
        startupFiles = args.Where(File.Exists).ToArray();
        video.Empty = startupFiles.Length == 0;
        checkAfterStartupFile = startupFiles.Length > 0 && !args.Contains("--ui-smoke");
        AutoScaleMode=AutoScaleMode.Dpi; FormBorderStyle=FormBorderStyle.None;MinimumSize=new(320,180);Size=new(1360,840);StartPosition=FormStartPosition.CenterScreen;KeyPreview=true;AllowDrop=true;
        var ico=Path.Combine(AppContext.BaseDirectory,"MooVideo.ico");if(File.Exists(ico))Icon=new Icon(ico);
        InitializeCompare();
        Controls.Add(videoStage);Controls.Add(abSliderHandle);Controls.Add(topShade);Controls.Add(bottomShade);Controls.Add(compareBar); Controls.Add(side); Controls.Add(bottom); Controls.Add(header);Controls.Add(volumePopup);Controls.Add(magnifierIntro);Controls.Add(compareIntro);
        magnifierIntro.Dismissed+=DismissMagnifierIntro;
        startupDefaults=Button("","기본 앱 설정",WindowsIntegration.OpenDefaultApps,true);
        Controls.Add(startupDefaults);
        foreach(var hit in new[]{10,11,12,15,13,14,16,17}){var edge=new ResizeEdge(this,hit);edges.Add(edge);Controls.Add(edge);}
        title.AutoEllipsis=true; header.Controls.Add(title);
        var min=Button("\uE921","최소화",()=>WindowState=FormWindowState.Minimized);var max=Button("\uE922","최대화 / 복원",Maximize);var close=Button("\uE8BB","닫기",Close);headerClose=close;
        header.Controls.AddRange(new Control[]{min,max,close});
        header.Paint+=(_,e)=>{if(sideOpen&&!full&&header.Width>340){using var b=new SolidBrush(Theme.Panel);e.Graphics.FillRectangle(b,header.Width-340,0,340,header.Height);}};
        header.Resize+=(_,_)=>{title.SetBounds(18,4,Math.Max(20,header.Width-166),36);min.SetBounds(header.Width-132,4,36,36);max.SetBounds(header.Width-88,4,36,36);close.SetBounds(header.Width-44,4,36,36);};
        header.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left){Native.ReleaseCapture();Native.SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}};
        title.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left){Native.ReleaseCapture();Native.SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}};
        title.DoubleClick+=(_,_)=>Maximize();
        leftButtons.Add(Button("\uE8E5","파일 열기 · Ctrl+O",OpenFiles));
        leftButtons.Add(Button("\uE892","이전 영상 · Ctrl+←",()=>Next(-1)));
        play=Button("\uE768","재생 / 일시정지 · Space",TogglePlay,true);leftButtons.Add(play);
        leftButtons.Add(Button("\uE893","다음 영상 · Ctrl+→",()=>Next(1)));
        leftButtons.Add(Button("\uE892","이전 프레임 · ,",()=>Frame(-1)));
        leftButtons.Add(Button("\uE893","다음 프레임 · .",()=>Frame(1)));
        volume=Button("\uE767","볼륨 · 누르면 음소거",()=>{player?.Command("cycle","mute");SyncCompareVolume();UpdateControls();});leftButtons.Add(volume);
        volume.MouseEnter+=(_,_)=>ShowVolumeFlyout();volumePopup.MouseEnter+=(_,_)=>lastVolumeHover=DateTime.UtcNow;
        volumePopup.Controls.Add(volumeState);volumePopup.Controls.Add(volumeSlider);
        volumeState.TextAlign=ContentAlignment.MiddleCenter;volumeState.SetBounds(2,4,52,26);volumeSlider.SetBounds(7,32,42,132);
        volumeSlider.ValueChanged+=v=>{if(player==null)return;player.Set("volume",v);player.Set("mute","no");SyncCompareVolume();UpdateControls();};
        speed=Button("","재생 속도",ShowSpeed);speed.Text="1×";leftButtons.Add(speed);
        windowSize=Button("\uE9A6","창 크기 · 원본 / 배율",ShowWindowSizes);leftButtons.Add(windowSize);
        loop=Button("\uE8EE","반복: 끔 / 한 곡 / 목록",CycleRepeat);leftButtons.Add(loop);
        screenshotSaveButton=Button("\uE8B9","스크린샷 파일로 저장 · S",Screenshot);rightButtons.Add(screenshotSaveButton);
        screenshotCopyButton=Button("\uE8C8","스크린샷 클립보드 복사 · Ctrl+C",CopyScreenshot);rightButtons.Add(screenshotCopyButton);
        inkButton=Button("\uED63","일시정지 그림 도구 · D",ToggleInk);rightButtons.Add(inkButton);
        magnifierButton=Button("\uE721","돋보기 · Z",ToggleMagnifier);rightButtons.Add(magnifierButton);
        dualPlayButton=Button("","2개 영상 동시 재생 (좌·우 나란히) · V",ToggleDualPlay);
        dualPlayButton.DrawContent=(g,r)=>CompareIcons.DrawDual(g,r,dualPlayButton.Enabled?Theme.Text:Theme.Muted);
        rightButtons.Add(dualPlayButton);
        abCompareButton=Button("","A | B 슬라이드 비교 · B",ToggleAbCompare);
        abCompareButton.DrawContent=(g,r)=>CompareIcons.DrawAb(g,r,abCompareButton.Enabled?Theme.Text:Theme.Muted);
        rightButtons.Add(abCompareButton);
        rightButtons.Add(Button("\uE8F2","자막 / 오디오 트랙",ShowTracks));
        editButton=Button("\uE8C6","영상 편집 · E",()=>ToggleSide("edit"));rightButtons.Add(editButton);
        folderButton=Button("\uE8B7","파일 탐색 · Ctrl+Shift+O",()=>ToggleSide("files"));rightButtons.Add(folderButton);
        playlistButton=Button("\uE8FD","재생목록 · P",()=>ToggleSide("playlist"));rightButtons.Add(playlistButton);
        rightButtons.Add(Button("\uE946","파일 정보 / 도움말 · I",()=>ToggleSide("info")));
        rightButtons.Add(Button("\uE740","전체화면 · F11",Fullscreen));
        bottom.Controls.AddRange(leftButtons.Concat(rightButtons).Cast<Control>().ToArray());bottom.Controls.AddRange(new Control[]{seek,time,status});
        seekHit=new SeekHitTarget(seek,screen=>leftButtons.Concat(rightButtons).Any(b=>b.Visible&&b.Bounds.Contains(bottom.PointToClient(screen))));Controls.Add(seekHit);
        foreach(var b in leftButtons.Concat(rightButtons).Concat(header.Controls.OfType<ToolButton>()))b.BackColor=OverlayPanel.KeyColor;
        InitializeInk(); InitializePlaylistPolicy();
        loop.DrawContent=(g,r)=>RepeatIcon.Draw(g,r,repeat=="off"?Theme.Muted:Theme.Text,repeat=="one");
        seek.BackColor=OverlayPanel.KeyColor;
        seek.Seek+=v=>{ClearAnnotations();SyncAllSeek(v);};
        seek.MarkInChanged+=v=>{markIn=v;if(inBox!=null&&sideMode=="edit")inBox.Value=(decimal)v;};
        seek.MarkOutChanged+=v=>{markOut=v;if(outBox!=null&&sideMode=="edit")outBox.Value=(decimal)v;};
        video.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Right){if(magnifierActive)SetMagnifier(false);else ShowContext();}};
        video.DoubleClick+=(_,_)=>TogglePlay();video.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left)videoDown=e.Location;};
        video.MouseMove+=(_,e)=>{if(videoDown is Point p&&e.Button==MouseButtons.Left&&Math.Abs(p.X-e.X)+Math.Abs(p.Y-e.Y)>7&&!full){videoDown=null;Native.ReleaseCapture();Native.SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}};
        video.MouseUp+=(_,_)=>videoDown=null;video.DragEnter+=DragEnterFiles;video.DragOver+=DragOverFiles;video.DragDrop+=DropFiles;
        DragEnter+=DragEnterFiles;DragOver+=DragOverFiles;DragDrop+=DropFiles;
        KeyDown+=OnKey;Resize+=(_,_)=>LayoutPlayer();LocationChanged+=(_,_)=>magnifier?.SyncToSurface();
        wheelTimer.Tick+=(_,_)=>{wheelTimer.Stop();if(shuttle){shuttle=false;wheelBurst=0;player?.Set("speed",1);player?.Set("pause",shuttleResume?"no":"yes");if(CompareActive){comparePlayer?.Set("speed",1);comparePlayer?.Set("pause",shuttleResume?"no":"yes");}status.Text=shuttleResume?"1× · 정상 재생":"일시정지";}};
        timer.Tick+=(_,_)=>Tick(); Shown+=OnShown;FormClosing+=OnClosing;Application.AddMessageFilter(this);
        LayoutPlayer();
    }
    ToolButton Button(string glyph,string label,Action action,bool primary=false){var b=new ToolButton(glyph,label,()=>Safe(action),primary){BackColor=Theme.Panel};tips.SetToolTip(b,label);return b;}
    void Safe(Action a){try{a();}catch(Exception ex){Error(ex);}}
    void Error(Exception ex){status.Text="작업 실패";MessageBox.Show(this,ex.Message,"MooVideo",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    async void OnShown(object? sender,EventArgs e)
    {
        try{
            player = new Mpv(video.Handle);
            player.Set("volume", Math.Clamp(prefs.Volume, 0, 100));
            player.Loaded += OnLoaded;
            player.Failed += message =>
            {
                video.Empty = startupFiles.Length == 0;
                video.Invalidate();
                Error(new Exception("파일을 재생할 수 없습니다.\n" + message));
                CheckUpdatesAfterStartupFile();
            };
            timer.Start();
            bool smokeTest = initialArgs.Contains("--ui-smoke");
            if (!smokeTest) singleInstance?.StartListening(incoming => { if (!closing && IsHandleCreated) BeginInvoke(() => HandleExternalOpen(incoming)); });
            if (!smokeTest) { ShowCompareIntroIfNeeded(); if (!compareIntro.Visible) ShowMagnifierIntroIfNeeded(); }
            if (smokeTest && initialArgs.Contains("--current-changes"))
                await RunCurrentChangesSmoke();
            else if (smokeTest && startupFiles.Length > 0)
                await RunFileStartupSmoke();
            else if (startupFiles.Length > 0)
                AddFiles(startupFiles, true);
            else if (smokeTest)
                await RunUiSmoke();
            else
                await CheckForUpdates(false);
        }catch(Exception ex){Error(new Exception("재생 엔진을 시작하지 못했습니다. 앱 폴더의 libmpv-2.dll을 확인하세요.\n"+ex.Message));}
    }
    void LayoutPlayer()
    {
        bool compact=ClientSize.Width<1140;int bh=compact?112:88,th=44;int sw=sideOpen&&!full?340:0;videoStage.SetBounds(0,0,ClientSize.Width-sw,ClientSize.Height);
        LayoutCompare();
        int sideTop=full?0:th;
        side.SetBounds(full?ClientSize.Width-340:ClientSize.Width-sw,sideTop,full?340:sw,Math.Max(0,ClientSize.Height-bh-sideTop));
        bottom.SetBounds(0,ClientSize.Height-bh,ClientSize.Width,bh);header.SetBounds(0,0,ClientSize.Width,th);header.Invalidate();
        topShade.SetBounds(0,0,videoStage.Width,82);bottomShade.SetBounds(0,ClientSize.Height-bh-40,ClientSize.Width,bh+40);
        startupDefaults.SetBounds((videoStage.Width-160)/2,video.WelcomeButtonTop,160,38);
        startupDefaults.Visible=!CompareActive&&video.Empty&&!playbackStarted&&!video.Updating;
        startupDefaults.BringToFront();
        LayoutInk();inkCanvas.BringToFront();inkTools.BringToFront();
        abSliderHandle.BringToFront();
        topShade.BringToFront();bottomShade.BringToFront();compareBar.BringToFront();bottom.BringToFront();seekHit.BringToFront();side.BringToFront();header.BringToFront();volumePopup.BringToFront();
        seek.SetBounds(14,4,bottom.Width-28,22);int x=14;
        seekHit.SetBounds(bottom.Left+seek.Left,bottom.Top+seek.Top-10,seek.Width,seek.Height+20);
        foreach(var b in leftButtons){bool show=ClientSize.Width>=600||b==leftButtons[0]||b==play||b==volume||b==speed||b==windowSize;b.Visible=show;if(!show)continue;b.SetBounds(x,32,b==play?44:36,36);x+=b.Width+5;}
        int rGap=bottom.Width<370?2:5,rMargin=bottom.Width<370?6:14;
        var visibleRight=rightButtons.Where(b=>ClientSize.Width>=600||b==dualPlayButton||b==abCompareButton||b==magnifierButton||b==inkButton||b==screenshotSaveButton||b==screenshotCopyButton||b==editButton||b==folderButton||b==playlistButton||b==rightButtons.Last()).ToList();
        int rBtnW=Math.Min(36,Math.Max(28,(bottom.Width-rMargin*2-rGap*Math.Max(0,visibleRight.Count-1))/Math.Max(1,visibleRight.Count)));
        int right=bottom.Width-rMargin;foreach(var b in rightButtons.AsEnumerable().Reverse()){bool show=visibleRight.Contains(b);b.Visible=show;if(!show)continue;right-=rBtnW;b.SetBounds(right,compact?72:32,rBtnW,36);right-=rGap;}
        time.SetBounds(x+12,28,Math.Max(100,right-x-22),24);status.SetBounds(x+12,52,Math.Max(100,right-x-22),22);
        time.Visible=true;status.Visible=!compact;
        if(compact)time.SetBounds(x+8,36,Math.Max(45,bottom.Width-x-22),24);
        int popupHeight=Math.Min(176,Math.Max(80,bottom.Top+24));
        volumePopup.SetBounds(volume.Left-10,Math.Max(8,bottom.Top+32-popupHeight),56,popupHeight);
        volumeSlider.Height=popupHeight-40;
        int edgeWidth=6;var rects=new[]{new Rectangle(0,edgeWidth,edgeWidth,Height-2*edgeWidth),new Rectangle(Width-edgeWidth,edgeWidth,edgeWidth,Height-2*edgeWidth),new Rectangle(edgeWidth,0,Width-2*edgeWidth,edgeWidth),new Rectangle(edgeWidth,Height-edgeWidth,Width-2*edgeWidth,edgeWidth),new Rectangle(0,0,edgeWidth,edgeWidth),new Rectangle(Width-edgeWidth,0,edgeWidth,edgeWidth),new Rectangle(0,Height-edgeWidth,edgeWidth,edgeWidth),new Rectangle(Width-edgeWidth,Height-edgeWidth,edgeWidth,edgeWidth)};
        for(int i=0;i<edges.Count;i++){edges[i].Bounds=rects[i];edges[i].Visible=!full&&WindowState==FormWindowState.Normal;edges[i].BringToFront();}
        ResizeSide();UpdateChromeVisibility();
        if(magnifierIntro.Visible){
            int btnCenterX=bottom.Left+magnifierButton.Left+magnifierButton.Width/2;
            int introX=Math.Clamp(btnCenterX-magnifierIntro.Width/2,8,Math.Max(8,ClientSize.Width-magnifierIntro.Width-8));
            int introY=Math.Max(8,bottom.Top+magnifierButton.Top-magnifierIntro.Height-6);
            magnifierIntro.PointerX=btnCenterX-introX;
            magnifierIntro.SetBounds(introX,introY,magnifierIntro.Width,magnifierIntro.Height);
            magnifierIntro.BringToFront();
        }
        if(compareIntro.Visible){
            int midX=bottom.Left+(dualPlayButton.Left+abCompareButton.Right)/2;
            int introX=Math.Clamp(midX-compareIntro.Width/2,8,Math.Max(8,ClientSize.Width-compareIntro.Width-8));
            int introY=Math.Max(8,bottom.Top+dualPlayButton.Top-compareIntro.Height-6);
            compareIntro.PointerX=midX-introX;
            compareIntro.SetBounds(introX,introY,compareIntro.Width,compareIntro.Height);
            compareIntro.BringToFront();
        }
        magnifier?.SyncToSurface();
    }
    void UpdateChromeVisibility(Point? pointer=null)
    {
        var p=pointer??PointToClient(Cursor.Position);bool inside=ClientRectangle.Contains(p);var now=DateTime.UtcNow;
        if(lastPointer!=p){lastPointer=p;lastPointerMove=now;}
        bool onVolume=volumePopup.Visible&&volumePopup.Bounds.Contains(p),onButton=bottom.Visible&&volume.Bounds.Contains(bottom.PointToClient(PointToScreen(p)));
        if(onVolume||onButton)lastVolumeHover=now;
        if(volumePopup.Visible&&!volumeSlider.Dragging&&!onVolume&&!onButton&&now>volumeFeedbackUntil&&(now-lastVolumeHover).TotalMilliseconds>350)volumePopup.Visible=false;
        bool onCompareBar=compareBar.Visible&&compareBar.Bounds.Contains(p);
        bool onHeader=header.Visible&&header.Bounds.Contains(p);
        bool introActive=magnifierIntro.Visible||compareIntro.Visible;
        bool hold=seek.Dragging||introActive||onCompareBar||onHeader||bottom.Visible&&bottom.Bounds.Contains(p)||sideOpen&&side.Visible&&side.Bounds.Contains(p)||volumePopup.Visible&&onVolume;
        bool visible=introActive||(inside&&(!full||(now-lastPointerMove).TotalSeconds<2.2||hold));
        bottom.Visible=visible;header.Visible=visible&&!full;side.Visible=sideOpen&&(!full||visible);
        seekHit.Visible=visible;
        bottomShade.Visible=visible;topShade.Visible=visible&&!full;
        UpdateCompareVisibility(visible);
        if(!visible)volumePopup.Visible=false;
    }
    void ShowVolumeFlyout(){if(!bottom.Visible)return;lastVolumeHover=DateTime.UtcNow;volumePopup.Visible=true;volumePopup.BringToFront();}
    void Tick()
    {
        UpdateChromeVisibility();if(player==null)return;player.Poll();TickCompare();CheckAnnotations();
        // mpv creates a child HWND on its render thread. Disabling only its input routes mouse/drop to our parent, while video rendering remains active.
        Native.EnumChildWindows(video.Handle,(h,_)=>{Native.EnableWindow(h,false);return true;},IntPtr.Zero);
        position=player.Number("time-pos");duration=player.Number("duration");
        if(!seek.Dragging){seek.Value=position;seek.Duration=duration;SyncEditMarkers();}
        time.Text=ClientSize.Width<600?Clock(position):$"{Clock(position)} / {Clock(duration)}";UpdateControls();
        if(current!=null&&!shuttle&&player.Flag("eof-reached")&&!eofHandled){eofHandled=true;if(repeat=="one"){player.Seek(0);player.Set("pause","no");if(CompareActive){comparePlayer?.Seek(0);comparePlayer?.Set("pause","no");}eofHandled=false;}else if(index+1<playlist.Count||repeat=="all")Next(1);}
        if((DateTime.UtcNow-lastSave).TotalSeconds>15){Remember();prefs.Save();lastSave=DateTime.UtcNow;}
        if(magnifierIntro.Visible){
            if(DateTime.UtcNow>=magnifierIntroUntil)DismissMagnifierIntro();
            else{magnifierButton.HighlightPulse=(float)(0.5+0.5*Math.Sin(Environment.TickCount64/190.0));magnifierButton.Invalidate();}
        }
        OfferPreparedUpdate();
    }
    void UpdateControls(){if(player==null)return;play.Glyph=player.Flag("pause")||current==null?"\uE768":"\uE769";play.Invalidate();volume.Glyph=player.Flag("mute")?"\uE74F":"\uE767";volume.Invalidate();volumeState.Text=player.Flag("mute")?"MUTE":$"{player.Number("volume"):0}%";if(!volumeSlider.Dragging)volumeSlider.Level=(int)Math.Round(player.Number("volume"));speed.Text=$"{player.Number("speed",1):0.##}×";speed.Invalidate();}
    public static string Clock(double t)=>t>=3600?TimeSpan.FromSeconds(Math.Max(0,t)).ToString(@"hh\:mm\:ss"):TimeSpan.FromSeconds(Math.Max(0,t)).ToString(@"mm\:ss");
    void OnLoaded()
    {
        playbackStarted=true;startupDefaults.Visible=false;
        eofHandled=false;video.Empty=false;video.Invalidate();player?.Set("pause","no");player?.Set("speed",1);
        if(current!=null&&prefs.Positions.TryGetValue(current,out var p)&&p>3&&p<player!.Number("duration")-3)player.Seek(p);
        SyncCompareVolume();
        if(CompareActive)SyncCompareNow();
        status.Text="재생 중";
        TrySizeFirstVideo();
        CheckUpdatesAfterStartupFile();
    }
    void CheckUpdatesAfterStartupFile()
    {
        if (!checkAfterStartupFile || closing) return;
        checkAfterStartupFile = false;
        BeginInvoke(() => _ = CheckForUpdates(false));
    }
    void SyncEditMarkers(){bool editing=sideOpen&&sideMode=="edit";seek.MarkIn=editing?markIn:-1;seek.MarkOut=editing?markOut:-1;seek.Invalidate();}
    void TrySizeFirstVideo(){if(firstVideoSized||info==null)return;firstVideoSized=true;if(!full)SetVideoWindowScale(1);}
    void ShowWindowSizes(){var m=Menu();foreach(var factor in new[]{0.5,0.75,1.0,1.5,2.0}){var scale=factor;var item=m.Items.Add(scale==1?"원본 크기 · 1×":$"{scale:0.##}× 크기",null,(_,_)=>SetVideoWindowScale(scale));item.Enabled=info!=null;}m.Show(windowSize,new Point(0,-m.PreferredSize.Height));}
    void SetVideoWindowScale(double scale)
    {
        if(info==null||info.Width<=0||info.Height<=0)return;if(full)Fullscreen();
        WindowState=FormWindowState.Normal;var area=Screen.FromControl(this).WorkingArea;
        double width=info.Width*scale,height=info.Height*scale;int extra=sideOpen?340:0;
        double fit=Math.Min(1,Math.Min((area.Width-extra)/width,area.Height/height));
        ClientSize=new((int)Math.Round(width*fit)+extra,(int)Math.Round(height*fit));
        Location=new(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        player?.Set("video-unscaled","no");player?.Set("panscan",0);player?.Set("video-zoom",0);
        comparePlayer?.Set("video-unscaled","no");comparePlayer?.Set("panscan",0);comparePlayer?.Set("video-zoom",0);
        status.Text=$"창 크기 {scale:0.##}× · {videoStage.Width} × {videoStage.Height}";
    }
    void Remember(){if(player==null)return;prefs.Volume=player.Number("volume",65);prefs.Playlist=playlist.Take(1000).ToList();if(current!=null&&position>0)prefs.Positions[current]=position;if(prefs.Positions.Count>500)prefs.Positions=prefs.Positions.TakeLast(500).ToDictionary();}
    async void PlayFile(string file,bool refreshPlaylist=true)
    {
        if(player==null)return;if(exportBusy){status.Text="편집 작업을 완료하거나 취소한 뒤 다른 영상을 열어 주세요.";return;}if(!File.Exists(file)){Error(new FileNotFoundException("파일을 찾을 수 없습니다.",file));return;}
        Remember();StopShuttle();ClearAnnotations();current=file; if(refreshPlaylist){CancelPlaylistRefresh();playlist.Clear();playlist.Add(file);filter="";libraryPage=0;}index=playlist.FindIndex(p=>p.Equals(file,StringComparison.OrdinalIgnoreCase));markIn=markOut=-1;info=null;eofHandled=false;position=duration=0;
        title.Text=Path.GetFileName(file)+"   ·   MooVideo";Text=title.Text;status.Text="불러오는 중…";
        UpdateCompareBarText();
        player.Command("loadfile",file,"replace");if(CompareActive)comparePlayer?.Seek(0);probeToken?.Cancel();probeToken=new();var ct=probeToken.Token;
        if(refreshPlaylist)_=RefreshAutomaticPlaylist(file);
        try{var result=await MediaTools.Probe(file,ct);if(ct.IsCancellationRequested||current!=file)return;info=result;TrySizeFirstVideo();status.Text=$"{result.Width} × {result.Height}  ·  {result.Fps:0.###} fps  ·  {result.Codec.ToUpperInvariant()}";if(sideMode=="info")BuildInfo();if(sideMode=="edit")BuildEditor();if(sideMode=="playlist")BuildLibrary();}
        catch(OperationCanceledException){}catch(Exception ex){if(!closing)status.Text="정보 읽기 실패: "+ex.Message.Split('\n')[0];}
    }
    void OpenFiles(){using var d=new OpenFileDialog{Title="영상 열기",Multiselect=true,Filter="미디어 파일|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.mxf;*.m4v;*.ts;*.mpg;*.wmv;*.mp3;*.wav;*.flac|모든 파일|*.*"};if(d.ShowDialog(this)==DialogResult.OK)AddFiles(d.FileNames,true);}
    public void AddFiles(IEnumerable<string> paths,bool playNow)
    {
        var accepted=new List<string>();foreach(var p in paths){if(Directory.Exists(p)){try{accepted.AddRange(Directory.EnumerateFiles(p).Where(f=>MediaTools.Extensions.Contains(Path.GetExtension(f))).Order(StringComparer.OrdinalIgnoreCase));}catch(Exception ex){Error(ex);}}else if(File.Exists(p))accepted.Add(Path.GetFullPath(p));}
        if(!playNow)CancelPlaylistRefresh();
        accepted=accepted.Distinct(StringComparer.OrdinalIgnoreCase).ToList();foreach(var p in accepted)if(!playlist.Contains(p,StringComparer.OrdinalIgnoreCase))playlist.Add(p);
        if(playNow&&accepted.Count>0)PlayFile(accepted[0]);else status.Text=$"{accepted.Count}개를 재생목록에 추가했습니다";
        if(sideMode=="playlist")BuildLibrary();
    }
    void TogglePlay(){if(player==null)return;if(current==null){if(CompareActive){if(compareFile!=null&&comparePlayer!=null){if(comparePlayer.Flag("eof-reached")){comparePlayer.Seek(0);comparePlayer.Set("pause","no");compareEofHandled=false;}else{bool p=!comparePlayer.Flag("pause");comparePlayer.Set("pause",p?"yes":"no");}}else status.Text="비어 있는 A · B 영역에 영상 파일을 드래그해 놓으세요.";return;}if(playlist.Count>0)PlayFile(playlist[0],false);else OpenFiles();return;}StopShuttle();if(player.Flag("pause"))ClearAnnotations();if(player.Flag("eof-reached")){player.Seek(0);player.Set("pause","no");if(CompareActive){comparePlayer?.Seek(0);comparePlayer?.Set("pause","no");}eofHandled=false;}else{bool nextPause=!player.Flag("pause");player.Set("pause",nextPause?"yes":"no");if(CompareActive)comparePlayer?.Set("pause",nextPause?"yes":"no");}}
    void Next(int delta){if(playlist.Count==0||playlistBuilding)return;var next=index+delta;if(next<0)next=playlist.Count-1;if(next>=playlist.Count)next=0;PlayFile(playlist[next],false);}
    void Frame(int direction){if(current==null)return;StopShuttle();ClearAnnotations();player?.Set("pause","yes");player?.Command(direction>0?"frame-step":"frame-back-step");if(CompareActive){comparePlayer?.Set("pause","yes");comparePlayer?.Command(direction>0?"frame-step":"frame-back-step");}}
    void StopShuttle(){wheelTimer.Stop();shuttle=false;wheelBurst=0;player?.Set("speed",1);if(CompareActive)comparePlayer?.Set("speed",1);}
    void CycleRepeat()=>ApplyRepeat(repeat=="off"?"one":repeat=="one"?"all":"off",true);
    void ShowSpeed(){var m=Menu();foreach(var rate in new[]{0.25,0.5,0.75,1,1.25,1.5,2,3,4}){var r=rate;m.Items.Add($"{r}×",null,(_,_)=>{StopShuttle();player?.Set("speed",r);if(CompareActive)comparePlayer?.Set("speed",r);});}m.Show(speed,new Point(0,-m.PreferredSize.Height));}
    new ContextMenuStrip Menu(){var m=new ContextMenuStrip{BackColor=Theme.Panel,ForeColor=Theme.Text,ShowImageMargin=false,Renderer=new DarkMenuRenderer(),Font=Theme.Font()};m.Closed+=(_,_)=>BeginInvoke(m.Dispose);return m;}
    void Maximize(){WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;}
    void Fullscreen(){if(!full){restoreBounds=Bounds;restoreState=WindowState;WindowState=FormWindowState.Normal;full=true;Bounds=Screen.FromControl(this).Bounds;}else{full=false;Bounds=restoreBounds;WindowState=restoreState;}lastPointerMove=DateTime.MinValue;volumePopup.Visible=false;LayoutPlayer();}
    void OriginalWindowSize()=>SetVideoWindowScale(1);
    void ToggleMagnifier()=>SetMagnifier(!magnifierActive);
    void ShowMagnifierIntroIfNeeded(bool forceCheck=false)
    {
        if(!forceCheck&&initialArgs.Contains("--ui-smoke"))return;
        if(prefs.MagnifierIntroShown)return;
        prefs.MagnifierIntroShown=true;prefs.Save();
        magnifierButton.Highlight=true;magnifierButton.HighlightPulse=1f;magnifierButton.Invalidate();
        magnifierIntroUntil=DateTime.UtcNow.AddSeconds(12);
        magnifierIntro.Visible=true;
        LayoutPlayer();
    }
    void DismissMagnifierIntro()
    {
        if(!magnifierIntro.Visible&&!magnifierButton.Highlight)return;
        magnifierIntro.Visible=false;magnifierIntroUntil=DateTime.MinValue;
        magnifierButton.Highlight=false;magnifierButton.Invalidate();
    }
    void SetMagnifier(bool on)
    {
        if(on){
            DismissMagnifierIntro();
            magnifier??=CreateMagnifier();
            magnifier.Open();
            magnifierButton.Selected=true;magnifierButton.Invalidate();
            status.Text="돋보기 1× · 드래그 이동 · 테두리 크기 조절 · 휠 배율 · 우클릭 닫기";
        }else{
            magnifier?.CloseOverlay();
            magnifierButton.Selected=false;magnifierButton.Invalidate();
            status.Text="돋보기 꺼짐";
        }
    }
    MagnifierOverlay CreateMagnifier()
    {
        var m=new MagnifierOverlay(this,videoStage);
        m.ZoomChanged+=z=>status.Text=$"돋보기 {z:0.##}×";
        m.DiameterChanged+=d=>status.Text=$"돋보기 크기 {d}px · {m.Zoom:0.##}×";
        m.DismissRequested+=()=>SetMagnifier(false);
        return m;
    }
    void Screenshot(){if(current==null)return;using var d=new SaveFileDialog{Title="현재 프레임과 그림 저장",Filter="PNG 이미지|*.png",FileName=Path.GetFileNameWithoutExtension(current)+"_"+position.ToString("0.000",CultureInfo.InvariantCulture)+".png"};if(d.ShowDialog(this)==DialogResult.OK){SaveFrame(d.FileName);status.Text="프레임 저장 완료";}}
    void CopyScreenshot(){if(current==null||player==null)return;using var image=CaptureFrame();var data=new DataObject();data.SetImage(image);Clipboard.SetDataObject(data,true,5,100);status.Text="스크린샷을 클립보드에 복사했습니다.";}
    void ShowTracks()
    {
        if(player==null)return;var m=Menu();m.Items.Add("외부 자막 열기…",null,(_,_)=>{using var d=new OpenFileDialog{Filter="자막|*.srt;*.ass;*.ssa;*.vtt;*.sub|모든 파일|*.*"};if(d.ShowDialog(this)==DialogResult.OK)Safe(()=>player.Command("sub-add",d.FileName,"select"));});
        m.Items.Add("자막 끄기",null,(_,_)=>player.Set("sid","no"));m.Items.Add(new ToolStripSeparator());
        var json=player.Get("track-list");if(json.Length>0){using var doc=JsonDocument.Parse(json);foreach(var t in doc.RootElement.EnumerateArray()){var type=t.GetProperty("type").GetString();if(type is not ("audio" or "sub"))continue;var id=t.GetProperty("id").GetInt32();string Read(string k)=>t.TryGetProperty(k,out var p)?p.ToString():"";m.Items.Add($"{(type=="audio"?"오디오":"자막")} {id}   {Read("lang")} {Read("title")}",null,(_,_)=>player.Set(type=="audio"?"aid":"sid",id));}}
        m.Items.Add(new ToolStripSeparator());m.Items.Add("자막 0.1초 늦게",null,(_,_)=>player.Command("add","sub-delay","0.1"));m.Items.Add("자막 0.1초 빠르게",null,(_,_)=>player.Command("add","sub-delay","-0.1"));
        m.Show(Cursor.Position);
    }
    void ShowContext(){var m=Menu();m.Items.Add("파일 열기",null,(_,_)=>OpenFiles());m.Items.Add("재생 / 일시정지",null,(_,_)=>TogglePlay());m.Items.Add(new ToolStripSeparator());m.Items.Add(compareMode==CompareMode.SideBySide?"2개 영상 동시 재생 끄기":"2개 영상 동시 재생 · V",null,(_,_)=>ToggleDualPlay());m.Items.Add(compareMode==CompareMode.AbSlider?"A | B 슬라이드 비교 끄기":"A | B 슬라이드 비교 · B",null,(_,_)=>ToggleAbCompare());if(CompareActive){m.Items.Add("비교 영상(B) 변경…",null,(_,_)=>ChooseCompareFile());m.Items.Add("A ↔ B 영상 위치 바꾸기",null,(_,_)=>SwapCompareVideos());}m.Items.Add(new ToolStripSeparator());m.Items.Add("화면에 맞춤",null,(_,_)=>{player?.Set("video-unscaled","no");player?.Set("panscan",0);player?.Set("video-zoom",0);comparePlayer?.Set("video-unscaled","no");comparePlayer?.Set("panscan",0);comparePlayer?.Set("video-zoom",0);});m.Items.Add("화면 채우기",null,(_,_)=>{player?.Set("panscan",1);comparePlayer?.Set("panscan",1);});m.Items.Add(magnifierActive?"돋보기 끄기":"돋보기 켜기",null,(_,_)=>ToggleMagnifier());m.Items.Add("원본 크기로 창 조절",null,(_,_)=>OriginalWindowSize());m.Items.Add("항상 위",null,(_,_)=>TopMost=!TopMost);m.Items.Add("전체화면",null,(_,_)=>Fullscreen());m.Items.Add("파일 정보",null,(_,_)=>ToggleSide("info"));m.Items.Add(new ToolStripSeparator());m.Items.Add("영상 기본 앱 설정",null,(_,_)=>Safe(WindowsIntegration.OpenDefaultApps));m.Items.Add("업데이트 확인",null,(_,_)=>_=CheckForUpdates(true));m.Items.Add(new ToolStripSeparator());m.Items.Add("앱 종료",null,(_,_)=>Close());m.Show(Cursor.Position);}
    void SetUpdatingDisplay(bool updating){video.Updating=updating;startupDefaults.Visible=!CompareActive&&video.Empty&&!playbackStarted&&!updating;video.Invalidate();}
    void OnKey(object? s,KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && CancelInkColorPick()) { e.Handled = e.SuppressKeyPress = true; return; }
        if(ActiveControl is TextBoxBase||ActiveControl is NumericUpDown)return;
        bool done=true;Safe(()=>{switch(e.KeyCode){case Keys.O:if(e.Control&&e.Shift)ChooseFolder();else if(e.Control)OpenFiles();else done=false;break;case Keys.Space:TogglePlay();break;case Keys.D:ToggleInk();break;case Keys.V:if(!e.Control&&!e.Alt)ToggleDualPlay();else done=false;break;case Keys.B:if(!e.Control&&!e.Alt)ToggleAbCompare();else done=false;break;case Keys.Z:if(e.Control&&inkMode)inkCanvas.Undo();else if(!e.Control&&!e.Alt)ToggleMagnifier();else done=false;break;case Keys.PageUp:Next(-1);break;case Keys.PageDown:Next(1);break;case Keys.Left:if(e.Control)Next(-1);else SeekBy(e.Shift?-10:-5);break;case Keys.Right:if(e.Control)Next(1);else SeekBy(e.Shift?10:5);break;case Keys.Up:ChangeVolume(e.Shift?10:5);break;case Keys.Down:ChangeVolume(e.Shift?-10:-5);break;case Keys.Oemcomma:Frame(-1);break;case Keys.OemPeriod:Frame(1);break;case Keys.M:player?.Command("cycle","mute");SyncCompareVolume();break;case Keys.F11:case Keys.F:Fullscreen();break;case Keys.D0:if(e.Control)OriginalWindowSize();else done=false;break;case Keys.Escape:if(compareIntro.Visible)DismissCompareIntro();else if(magnifierIntro.Visible)DismissMagnifierIntro();else if(magnifierActive)SetMagnifier(false);else if(full)Fullscreen();else if(side.Visible)ToggleSide(sideMode);else if(CompareActive)SetCompareMode(CompareMode.None);break;case Keys.P:ToggleSide("playlist");break;case Keys.E:ToggleSide("edit");break;case Keys.I:ToggleSide("info");break;case Keys.S:Screenshot();break;case Keys.C:if(e.Control)CopyScreenshot();else done=false;break;case Keys.Home:SyncAllSeek(0);break;case Keys.OemOpenBrackets:markIn=position;status.Text="시작점 지정: "+Clock(position);break;case Keys.OemCloseBrackets:markOut=position;status.Text="끝점 지정: "+Clock(position);break;default:done=false;break;}});if(done){e.Handled=true;e.SuppressKeyPress=true;}
    }
    void ChangeVolume(double d){if(player==null)return;var v=Math.Clamp(player.Number("volume")+d,0,100);player.Set("volume",v);player.Set("mute","no");SyncCompareVolume();UpdateControls();}
    void SeekBy(double seconds){if(current==null)return;StopShuttle();ClearAnnotations();double nextPos=Math.Max(0,position+seconds);player?.Seek(seconds,true);if(CompareActive&&comparePlayer!=null&&compareFile!=null){double durB=comparePlayer.Number("duration");comparePlayer.Seek(durB>0?Math.Clamp(nextPos,0,Math.Max(0,durB-0.02)):nextPos,false);}eofHandled=false;}
    public bool PreFilterMessage(ref Message m)
    {
        if(m.Msg==0x100&&Native.GetForegroundWindow()==Handle){var key=(Keys)(int)m.WParam;if(key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown){Control? focus=ActiveControl;while(focus is ContainerControl cc&&cc.ActiveControl!=null)focus=cc.ActiveControl;bool nativeView=nativeFiles?.ContainsFocus==true;if(!nativeView&&focus is not TextBoxBase&&focus is not ComboBox&&focus is not TrackBar){var e=new KeyEventArgs(key|ModifierKeys);OnKey(this,e);if(e.Handled)return true;}}}
        bool onMagnifier=magnifierActive&&(m.HWnd==magnifier!.Handle||magnifier.HitTestScreen(Cursor.Position));
        if(m.Msg==0x20A&&onMagnifier&&(Native.GetForegroundWindow()==Handle||Native.GetForegroundWindow()==magnifier!.Handle)){
            var magDelta=(short)(((long)m.WParam>>16)&0xffff);Safe(()=>magnifier!.AdjustZoomByWheel(magDelta));return true;
        }
        if(onMagnifier&&(m.Msg==0x201||m.Msg==0x207||m.Msg==0x204))return false;
        if(abSliderHandle.Visible&&m.Msg==0x201&&(m.HWnd==abSliderHandle.Handle||abSliderHandle.Bounds.Contains(PointToClient(Cursor.Position))))return false;
        if(m.Msg==0x207&&Native.GetForegroundWindow()==Handle){var point=PointToClient(Cursor.Position);if(ClientRectangle.Contains(point)&&!(side.Visible&&side.Bounds.Contains(point))){Safe(Fullscreen);return true;}}
        if(m.Msg==0x201&&!full&&WindowState==FormWindowState.Normal&&Native.GetForegroundWindow()==Handle){
            var hit=PointToClient(Cursor.Position);if(ClientRectangle.Contains(hit)){int edge=10;bool l=hit.X<edge,r=hit.X>=Width-edge,t=hit.Y<edge,b=hit.Y>=Height-edge;int code=t&&l?13:t&&r?14:b&&l?16:b&&r?17:l?10:r?11:t?12:b?15:0;
                if(code!=0){Native.ReleaseCapture();Native.SendMessage(Handle,0xA1,(IntPtr)code,IntPtr.Zero);return true;}
            }
        }
        if(m.Msg!=0x20A||Native.GetForegroundWindow()!=Handle||player==null)return false;
        var p=PointToClient(Cursor.Position);if(!ClientRectangle.Contains(p)||side.Visible&&side.Bounds.Contains(p))return false;
        var delta=(short)(((long)m.WParam>>16)&0xffff);Safe(()=>Wheel(delta,p));return true;
    }
    public void Wheel(int delta,Point p)
    {
        if(delta==0)return;if(p.X<videoStage.Right/2){ChangeVolume(Math.Sign(delta)*2);volumeFeedbackUntil=DateTime.UtcNow.AddMilliseconds(1300);lastPointerMove=DateTime.UtcNow;UpdateChromeVisibility(p);ShowVolumeFlyout();return;}if(current==null)return;
        ClearAnnotations();var now=DateTime.UtcNow;var gap=(now-lastWheel).TotalMilliseconds;var direction=-Math.Sign(delta);wheelBurst=gap<150&&direction==lastDirection?wheelBurst+1:1;lastWheel=now;lastDirection=direction;
        if(!shuttle)shuttleResume=!player!.Flag("pause");shuttle=true;player!.Set("pause","yes");if(CompareActive)comparePlayer?.Set("pause","yes");
        if(wheelBurst<3){player.Command(direction>0?"frame-step":"frame-back-step");if(CompareActive)comparePlayer?.Command(direction>0?"frame-step":"frame-back-step");status.Text=direction>0?"다음 프레임":"이전 프레임";}
        else{double rate=Math.Clamp(wheelBurst*0.65,2,16);double seconds=Math.Max(1/Math.Max(1,info?.Fps??30),Math.Clamp(gap/1000,0.015,0.15)*rate);player.Seek(direction*seconds,true);if(CompareActive)comparePlayer?.Seek(direction*seconds,true);status.Text=$"{(direction>0?"앞으로":"뒤로")} {rate:0.#}× 탐색";}
        wheelTimer.Stop();wheelTimer.Start();
    }
    void DragEnterFiles(object? s,DragEventArgs e){e.Effect=e.Data?.GetDataPresent(DataFormats.FileDrop)==true?DragDropEffects.Copy:DragDropEffects.None;}
    void DragOverFiles(object? s,DragEventArgs e){DragEnterFiles(s,e);if(CompareActive){var sp=videoStage.PointToClient(new Point(e.X,e.Y));bool rightSide=sp.X>=CurrentCompareSplitX();if(video.DropHover==rightSide||compareSurface.DropHover!=rightSide){video.DropHover=!rightSide;compareSurface.DropHover=rightSide;video.Invalidate();compareSurface.Invalidate();}title.Text=rightSide?"▶ 놓으면 오른쪽(B) 비교 영상으로 열기":"▶ 놓으면 왼쪽(A) 영상으로 열기";return;}var p=PointToClient(new Point(e.X,e.Y));title.Text=p.Y<videoStage.Height/3?"＋ 놓으면 재생목록에 추가":"▶ 놓으면 즉시 재생";}
    void DropFiles(object? s,DragEventArgs e){ClearCompareDropHover();if(e.Data?.GetData(DataFormats.FileDrop) is string[] files&&files.Length>0){if(CompareActive){var expanded=new List<string>();foreach(var f in files){if(Directory.Exists(f))expanded.AddRange(Directory.EnumerateFiles(f).Where(x=>MediaTools.Extensions.Contains(Path.GetExtension(x))).Order(StringComparer.OrdinalIgnoreCase));else if(File.Exists(f))expanded.Add(Path.GetFullPath(f));}if(expanded.Count>=2){AddFiles(new[]{expanded[0]},true);LoadCompareFile(expanded[1]);}else if(expanded.Count==1){var sp=videoStage.PointToClient(new Point(e.X,e.Y));if(sp.X>=CurrentCompareSplitX()){LoadCompareFile(expanded[0]);status.Text="비교 영상(B) 열림: "+Path.GetFileName(expanded[0]);}else AddFiles(new[]{expanded[0]},true);}UpdateCompareBarText();return;}var p=PointToClient(new Point(e.X,e.Y));AddFiles(files,p.Y>=videoStage.Height/3);title.Text=current==null?"MooVideo":Path.GetFileName(current)+"   ·   MooVideo";}}
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);if(m.Msg==0x84&&!full&&WindowState==FormWindowState.Normal){var pt=PointToClient(new Point((short)((long)m.LParam&0xffff),(short)(((long)m.LParam>>16)&0xffff)));int edge=10;bool l=pt.X<edge,r=pt.X>=Width-edge,t=pt.Y<edge,b=pt.Y>=Height-edge;m.Result=(IntPtr)(t&&l?13:t&&r?14:b&&l?16:b&&r?17:l?10:r?11:t?12:b?15:(int)m.Result);}
    }
    void HandleExternalOpen(string[] incoming)
    {
        if(closing)return;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(!TopMost){TopMost=true;TopMost=false;}
        Activate();BringToFront();Native.SetForegroundWindow(Handle);
        var files=incoming.Where(File.Exists).ToArray();
        if(files.Length==0)return;
        if(exportBusy){status.Text="진행 중인 편집 작업을 완료하거나 취소한 뒤 다른 영상을 열어 주세요.";return;}
        AddFiles(files,true);
    }
    void OnClosing(object? sender,FormClosingEventArgs e)
    {
        if(exportBusy){MessageBox.Show(this,"작업을 취소하거나 완료한 뒤 닫아 주세요.","MooVideo");e.Cancel=true;return;}
        closing=true;singleInstance?.Stop();if(updatePrompt!=null&&!updatePrompt.IsDisposed){try{updatePrompt.Close();}catch{}}Remember();prefs.Save();timer.Stop();wheelTimer.Stop();probeToken?.Cancel();CancelUpdate();libraryToken?.Cancel();keyToken?.Cancel();Application.RemoveMessageFilter(this);magnifier?.CloseOverlay();magnifier?.Dispose();magnifier=null;DisposeCompare();player?.Dispose();player=null;
        timer.Dispose();wheelTimer.Dispose();tips.Dispose();
    }
}
