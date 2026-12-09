using System.Numerics;
using System.Text.RegularExpressions;

namespace MooVideo;

internal static class FolderPlaylist
{
    internal const string All = "folder", Similar = "similar";
    static readonly Regex Numbered = new(@"^(.*?)([0-9]+)([^0-9]*)$", RegexOptions.CultureInvariant);
    internal static readonly HashSet<string> VideoExtensions = new(MediaTools.Extensions.Where(e => !new[] { ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".opus", ".aiff" }.Contains(e, StringComparer.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
    internal static string Normalize(string? mode) => string.Equals(mode, Similar, StringComparison.OrdinalIgnoreCase) ? Similar : All;
    static string Prefix(Match m) => m.Groups[1].Value.TrimEnd(' ', '_', '-');
    internal static string[] Find(string file, string? mode, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        file = Path.GetFullPath(file); string directory = Path.GetDirectoryName(file)!;
        bool similar = Normalize(mode) == Similar; var name = Numbered.Match(Path.GetFileNameWithoutExtension(file));
        if (!VideoExtensions.Contains(Path.GetExtension(file)) || similar && !name.Success) return File.Exists(file) ? [file] : [];
        try
        {
            var found = new List<string>();
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                token.ThrowIfCancellationRequested(); if (!VideoExtensions.Contains(Path.GetExtension(path))) continue;
                if (similar)
                {
                    var other = Numbered.Match(Path.GetFileNameWithoutExtension(path));
                    if (!other.Success || !Prefix(other).Equals(Prefix(name), StringComparison.OrdinalIgnoreCase) || !other.Groups[3].Value.Equals(name.Groups[3].Value, StringComparison.OrdinalIgnoreCase)) continue;
                }
                found.Add(Path.GetFullPath(path));
            }
            if (File.Exists(file) && !found.Contains(file, StringComparer.OrdinalIgnoreCase)) found.Add(file);
            var unique = found.Distinct(StringComparer.OrdinalIgnoreCase);
            return similar ? unique.OrderBy(p => BigInteger.Parse(Numbered.Match(Path.GetFileNameWithoutExtension(p)).Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray() : unique.Order(NaturalPathComparer.Instance).ToArray();
        }
        catch (IOException) { return File.Exists(file) ? [file] : []; }
        catch (UnauthorizedAccessException) { return File.Exists(file) ? [file] : []; }
    }
    sealed class NaturalPathComparer : IComparer<string>
    {
        internal static readonly NaturalPathComparer Instance = new();
        public int Compare(string? left, string? right)
        {
            string a = Path.GetFileName(left) ?? "", b = Path.GetFileName(right) ?? ""; int x = 0, y = 0;
            while (x < a.Length && y < b.Length)
            {
                if (char.IsAsciiDigit(a[x]) && char.IsAsciiDigit(b[y]))
                {
                    int sx = x, sy = y; while (x < a.Length && char.IsAsciiDigit(a[x])) x++; while (y < b.Length && char.IsAsciiDigit(b[y])) y++;
                    int result = BigInteger.Parse(a[sx..x], System.Globalization.CultureInfo.InvariantCulture).CompareTo(BigInteger.Parse(b[sy..y], System.Globalization.CultureInfo.InvariantCulture));
                    if (result != 0) return result;
                }
                else { int result = char.ToUpperInvariant(a[x++]).CompareTo(char.ToUpperInvariant(b[y++])); if (result != 0) return result; }
            }
            int length = (a.Length - x).CompareTo(b.Length - y); return length != 0 ? length : StringComparer.OrdinalIgnoreCase.Compare(left, right);
        }
    }
}
