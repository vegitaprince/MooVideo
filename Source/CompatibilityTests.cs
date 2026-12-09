using System.Globalization;
using System.Text.Json;

namespace MooVideo;

internal static class CompatibilityTests
{
    internal static async Task Run(string dir, Action<bool, string> check)
    {
        string source = Path.Combine(dir, "test 영상 with spaces.mp4"), wav = Path.Combine(dir, "float soundtrack.wav");
        await MediaTools.Run("ffmpeg", ["-v", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=880:sample_rate=48000", "-t", "2", "-ac", "2", "-c:a", "pcm_f32le", wav]);
        async Task<string[]> Hashes(string path) => (await MediaTools.Run("ffprobe", ["-v", "error", "-select_streams", "v:0", "-show_packets", "-show_entries", "packet=data_hash", "-show_data_hash", "sha256", "-of", "csv=p=0", path])).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
        var inputHashes = await Hashes(source);
        foreach (string operation in new[] { "append", "replace" })
        {
            string path = Path.Combine(dir, "compatible-" + operation + ".mp4");
            if (File.Exists(path)) File.Delete(path);
            await MediaTools.Export(source, path, operation, 0, 0, wav, CancellationToken.None);
            var media = await MediaTools.Probe(path); var audio = media.Streams.EnumerateArray().Where(s => s.GetProperty("codec_type").GetString() == "audio").ToArray();
            check(audio.Length == (operation == "append" ? 2 : 1), operation + " retains the intended audio stream count");
            check(audio[0].GetProperty("codec_name").GetString() == "aac" && audio[0].GetProperty("profile").GetString() == "LC" && audio[0].GetProperty("sample_rate").GetString() == "48000", operation + " converts incompatible float PCM to AAC-LC at 48 kHz");
            check(audio[0].GetProperty("disposition").GetProperty("default").GetInt32() == 1 && audio.Skip(1).All(s => s.GetProperty("disposition").GetProperty("default").GetInt32() == 0), operation + " marks only the newly added first audio track as default");
            var outputHashes = await Hashes(path);
            check(inputHashes.SequenceEqual(outputHashes), operation + " leaves every encoded video packet unchanged");
            string meters = await MediaTools.Run("ffmpeg", ["-v", "error", "-i", path, "-map", "0:a:0", "-af", "astats=metadata=1:reset=0,ametadata=print:key=lavfi.astats.Overall.RMS_level:file=-", "-f", "null", "-"]);
            var levels = meters.Split('\n').Where(l => l.StartsWith("lavfi.astats.Overall.RMS_level=", StringComparison.Ordinal)).Select(l => double.TryParse(l[(l.IndexOf('=') + 1)..], CultureInfo.InvariantCulture, out var number) ? number : double.NegativeInfinity);
            check(levels.Any(level => level > -50), operation + " first/default audio stream decodes to audible samples");
        }
        string copy = Path.Combine(dir, "original-audio-copy.mkv"); if (File.Exists(copy)) File.Delete(copy);
        await MediaTools.Export(source, copy, "replace", 0, 0, wav, CancellationToken.None, compatibleAudio: false);
        check((await MediaTools.Probe(copy)).Streams.EnumerateArray().Single(s => s.GetProperty("codec_type").GetString() == "audio").GetProperty("codec_name").GetString() == "pcm_f32le", "opting out of compatibility retains the original audio codec");

        var folder = Path.Combine(dir, "playlist-policy"); Directory.CreateDirectory(folder);
        foreach (string name in new[] { "clip_1.mp4", "clip_2.mov", "clip_10.mkv", "clip_preview1.mp4", "other.mp4", "clip_3.mp3", "notes.txt" }) File.WriteAllText(Path.Combine(folder, name), "fixture");
        Directory.CreateDirectory(Path.Combine(folder, "nested")); File.WriteAllText(Path.Combine(folder, "nested", "clip_4.mp4"), "fixture");
        string selected = Path.Combine(folder, "clip_2.mov"); var all = FolderPlaylist.Find(selected, FolderPlaylist.All); var related = FolderPlaylist.Find(selected, FolderPlaylist.Similar);
        check(all.Length == 5 && !all.Any(p => p.EndsWith(".mp3")) && !all.Any(p => p.Contains("nested")), "folder playlist includes only top-level video files");
        check(related.Select(Path.GetFileName).SequenceEqual(new[] { "clip_1.mp4", "clip_2.mov", "clip_10.mkv" }), "similar-name playlist matches the numbered family and sorts 2 before 10");
        File.WriteAllText(Path.Combine(folder, "clip-20.mp4"), "fixture");
        check(FolderPlaylist.Find(selected, FolderPlaylist.Similar).Select(Path.GetFileName).SequenceEqual(new[] { "clip_1.mp4", "clip_2.mov", "clip_10.mkv", "clip-20.mp4" }), "similar family stays numerically ordered across underscores and hyphens");
        check(FolderPlaylist.Find(Path.Combine(folder, "other.mp4"), FolderPlaylist.Similar).Length == 1, "a filename without a numbered family does not collect unrelated videos");
        check(FolderPlaylist.Normalize("unknown") == FolderPlaylist.All, "invalid saved playlist mode falls back to folder videos");
        using var cancel = new CancellationTokenSource(); cancel.Cancel(); bool canceled = false; try { FolderPlaylist.Find(selected, FolderPlaylist.All, cancel.Token); } catch (OperationCanceledException) { canceled = true; }
        check(canceled, "folder enumeration observes cancellation");
        check(Theme.ResolveIconFont(["Segoe UI", "Segoe MDL2 Assets"]) == "Segoe MDL2 Assets", "Windows 10 font set uses its bundled MDL2 icons without Fluent Icons");
        check(Theme.ResolveIconFont(["Segoe Fluent Icons", "Segoe MDL2 Assets"]) == "Segoe Fluent Icons", "Windows 11 keeps its existing Fluent icon font");
        using var one = new Bitmap(48, 48); using var list = new Bitmap(48, 48);
        using (var g = Graphics.FromImage(one)) { g.Clear(Theme.Panel); RepeatIcon.Draw(g, new Rectangle(0, 0, 48, 48), Theme.Text, true); }
        using (var g = Graphics.FromImage(list)) { g.Clear(Theme.Panel); RepeatIcon.Draw(g, new Rectangle(0, 0, 48, 48), Theme.Text, false); }
        int differences = 0; for (int y = 15; y < 35; y++) for (int x = 15; x < 35; x++) if (one.GetPixel(x, y) != list.GetPixel(x, y)) differences++;
        check(differences > 10, "repeat-one icon renders the numeral 1 inside the repeat arrows");
        one.Save(Path.Combine(dir, "repeat-one.png")); list.Save(Path.Combine(dir, "repeat-list.png"));
    }
}

public sealed partial class PlayerForm
{
    async Task RunCurrentChangesSmoke()
    {
        string dir = initialArgs[Array.IndexOf(initialArgs, "--ui-smoke") + 1]; var checks = new List<string>();
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add("PASS " + name); File.AppendAllText(Path.Combine(dir, "changes-ui-progress.txt"), "PASS " + name + "\n"); }
        try
        {
            Check(player != null, "native player initialized for new UI checks");
            Check(playlist.Count == 0, "startup ignores the previous session's sticky playlist");
            await RunPlaylistPolicySmoke(dir, Check);
            var renderer = new DarkMenuRenderer();
            Check(renderer.ColorTable.MenuItemSelected == Theme.Hover && renderer.ColorTable.ToolStripDropDownBackground == Theme.Panel, "menu hover and background use the readable dark palette");
            ClientSize = new Size(1100, 720); UpdateChromeVisibility(new Point(100, 100));
            using var capture = new Bitmap(Width, Height); DrawToBitmap(capture, new Rectangle(Point.Empty, Size)); capture.Save(Path.Combine(dir, "playlist-scope-ui.png"));
            checks.Add("ALL PASSED");
        }
        catch (Exception ex) { checks.Add("FAIL " + ex); Environment.ExitCode = 1; }
        finally { await File.WriteAllLinesAsync(Path.Combine(dir, "changes-ui-results.txt"), checks); Close(); }
    }
    async Task RunPlaylistPolicySmoke(string dir, Action<bool, string> check)
    {
        async Task Ready() { var until = DateTime.UtcNow.AddSeconds(8); while (playlistBuilding && DateTime.UtcNow < until) await Task.Delay(30); check(!playlistBuilding, "automatic playlist scan completes"); }
        string a = Path.GetFullPath(Path.Combine(dir, "queue-a")), b = Path.GetFullPath(Path.Combine(dir, "queue-b")); Directory.CreateDirectory(a); Directory.CreateDirectory(b);
        string source = Path.Combine(dir, "test 영상 with spaces.mp4");
        foreach (string name in new[] { "clip_1.mp4", "clip_2.mp4", "clip_10.mp4", "unrelated.mp4" }) File.Copy(source, Path.Combine(a, name), true);
        foreach (string name in new[] { "other_1.mp4", "other_2.mp4" }) File.Copy(source, Path.Combine(b, name), true);
        File.WriteAllText(Path.Combine(a, "clip_3.mp3"), "not video");
        prefs.PlaylistScope = FolderPlaylist.All; AddFiles([Path.Combine(a, "clip_2.mp4")], true); await Ready();
        File.WriteAllText(Path.Combine(dir, "playlist-state.txt"), $"folder={a}\nindex={index}\ncurrent={current}\n" + string.Join("\n", playlist));
        check(playlist.Count == 4 && playlist.All(p => Path.GetDirectoryName(p) == a) && index == 1, "opening a video replaces the prior queue with that folder and selects the opened file");
        await Task.Delay(500); player!.Set("pause", "yes"); player.Seek(2); await Task.Delay(180); double positionBefore = player.Number("time-pos");
        SetPlaylistScope(FolderPlaylist.Similar); await Ready();
        check(playlist.Count == 3 && playlist.All(p => Path.GetFileName(p).StartsWith("clip_", StringComparison.Ordinal)), "playlist selector switches to matching names");
        check(player.Flag("pause") && Math.Abs(player.Number("time-pos") - positionBefore) < .1, "changing playlist scope preserves playback position and pause state");
        AddFiles([Path.Combine(b, "other_2.mp4")], true); await Ready();
        check(playlist.Count == 2 && playlist.All(p => Path.GetDirectoryName(p) == b), "opening another folder removes all previous folder entries");
        AddFiles([Path.Combine(a, "clip_1.mp4")], false);
        check(playlist.Count == 3, "explicit manual queue additions remain available");
        AddFiles([Path.Combine(a, "clip_2.mp4")], true); AddFiles([Path.Combine(b, "other_2.mp4")], true); await Ready();
        check(current == Path.Combine(b, "other_2.mp4") && playlist.All(p => Path.GetDirectoryName(p) == b), "rapid opens cannot restore a stale folder scan");
        ToggleSide("playlist"); await Task.Delay(200); check(playlistPolicyButton != null && !playlistPolicyButton.IsDisposed && playlistPolicyButton.Visible, "playlist scope selector is visible in the playlist header");
        CycleRepeat(); check(repeat == "one" && loop.AccessibleName!.Contains("한 곡"), "repeat-one mode has a distinct accessible label");
        CycleRepeat(); check(repeat == "all" && loop.AccessibleName!.Contains("목록"), "list-repeat mode has a distinct accessible label"); CycleRepeat();
        SetPlaylistScope(FolderPlaylist.All); await Ready();
    }
}
