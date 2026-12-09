using System.Text.Json;

namespace MooVideo;

public static partial class MediaTools
{
    // Only the new audio stream may be encoded; all existing streams keep -c copy.
    internal static string[] CompatibleAudioArgs(string output, JsonElement stream)
    {
        string Text(string name) => stream.TryGetProperty(name, out var value) ? value.ToString() : "";
        int.TryParse(Text("channels"), out int channels); int.TryParse(Text("sample_rate"), out int rate);
        string codec = Text("codec_name"), ext = Path.GetExtension(output).ToLowerInvariant();
        string encoder = ext switch
        {
            ".webm" or ".opus" => "libopus", ".ogg" => "libvorbis",
            ".avi" or ".wav" => "pcm_s16le", ".aiff" or ".aif" => "pcm_s16be",
            ".wmv" or ".asf" => "wmav2", ".mpg" or ".mpeg" or ".vob" => "mp2",
            ".mp3" => "libmp3lame", ".flac" => "flac", _ => "aac"
        };
        bool commonChannels = channels is 1 or 2;
        bool copy = encoder switch
        {
            "aac" => codec == "aac" && Text("profile") == "LC" && commonChannels && rate is 32000 or 44100 or 48000,
            "libopus" => codec == "opus" && commonChannels && rate == 48000,
            "libvorbis" => codec == "vorbis" && commonChannels,
            "libmp3lame" => codec == "mp3" && commonChannels,
            _ => codec == encoder && commonChannels
        };
        if (copy) return [];
        var args = new List<string> { "-c:a:0", encoder, "-ar:a:0", "48000", "-ac:a:0", "2" };
        if (encoder == "aac") args.AddRange(["-profile:a:0", "aac_low"]);
        if (!encoder.StartsWith("pcm_", StringComparison.Ordinal) && encoder != "flac") args.AddRange(["-b:a:0", "192k"]);
        return args.ToArray();
    }
}
