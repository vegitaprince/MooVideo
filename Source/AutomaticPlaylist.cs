namespace MooVideo;

public sealed partial class PlayerForm
{
    CancellationTokenSource? playlistRefreshToken;
    int playlistRefreshVersion;
    bool playlistBuilding;
    ToolButton? playlistPolicyButton;
    void InitializePlaylistPolicy()
    {
        prefs.PlaylistScope = FolderPlaylist.Normalize(prefs.PlaylistScope);
        FormClosed += (_, _) => { CancelPlaylistRefresh(); playlistRefreshToken?.Dispose(); };
    }
    void CancelPlaylistRefresh()
    {
        playlistRefreshVersion++; playlistRefreshToken?.Cancel(); playlistBuilding = false;
    }
    async Task RefreshAutomaticPlaylist(string file)
    {
        CancelPlaylistRefresh(); playlistRefreshToken?.Dispose(); playlistRefreshToken = new();
        int version = playlistRefreshVersion; var token = playlistRefreshToken.Token; string mode = prefs.PlaylistScope; playlistBuilding = true;
        try
        {
            var entries = await Task.Run(() => FolderPlaylist.Find(file, mode, token), token);
            if (token.IsCancellationRequested || closing || version != playlistRefreshVersion || !string.Equals(current, file, StringComparison.OrdinalIgnoreCase)) return;
            playlist.Clear(); playlist.AddRange(entries); index = playlist.FindIndex(p => p.Equals(file, StringComparison.OrdinalIgnoreCase)); libraryPage = 0;
            if (sideMode == "playlist") BuildLibrary();
        }
        catch (OperationCanceledException) { }
        finally { if (version == playlistRefreshVersion) playlistBuilding = false; }
    }
    void SetPlaylistScope(string mode)
    {
        mode = FolderPlaylist.Normalize(mode); if (prefs.PlaylistScope == mode) return;
        prefs.PlaylistScope = mode; prefs.Save();
        if (current != null)
        {
            playlist.Clear(); playlist.Add(current); index = 0; _ = RefreshAutomaticPlaylist(current);
        }
        if (sideMode == "playlist") BuildLibrary();
        status.Text = mode == FolderPlaylist.Similar ? "자동 목록: 같은 폴더의 비슷한 이름" : "자동 목록: 같은 폴더의 모든 영상";
    }
    void ShowPlaylistScopeMenu()
    {
        var menu = Menu();
        foreach (var item in new[] { (FolderPlaylist.All, "같은 폴더의 모든 영상"), (FolderPlaylist.Similar, "비슷한 이름의 영상만") })
        {
            var entry = new ToolStripMenuItem(item.Item2) { Checked = prefs.PlaylistScope == item.Item1 };
            string mode = item.Item1; entry.Click += (_, _) => SetPlaylistScope(mode); menu.Items.Add(entry);
        }
        menu.Show(Cursor.Position);
    }
    ToolButton CreatePlaylistScopeButton()
    {
        bool similar = prefs.PlaylistScope == FolderPlaylist.Similar;
        playlistPolicyButton = Button(similar ? "\uE71C" : "\uE8FD", similar ? "자동 목록: 비슷한 이름 · 클릭해 변경" : "자동 목록: 같은 폴더 전체 · 클릭해 변경", ShowPlaylistScopeMenu);
        return playlistPolicyButton;
    }
}
