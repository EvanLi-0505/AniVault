using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace AniVault.Playback;

internal sealed record HlsFile(Uri Address, string Name);
internal sealed record HlsPlan(string Playlist, IReadOnlyList<HlsFile> Files);
internal sealed record HlsVariant(Uri Address, long Bandwidth, int? Height);

internal static partial class OfflineHls
{
    internal const int MaxPlaylistBytes = 1024 * 1024;

    public static string[] ReadLines(string text)
    {
        var lines = text.TrimStart('\uFEFF').Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.FirstOrDefault() != "#EXTM3U")
        {
            throw new InvalidDataException("Invalid HLS playlist.");
        }

        return lines;
    }

    public static IReadOnlyList<HlsVariant> ReadVariants(string[] lines, Uri address)
    {
        var variants = new List<HlsVariant>();
        for (var i = 1; i < lines.Length - 1; i++)
        {
            var tag = lines[i];
            if (!tag.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal) || tag.Contains("AUDIO=", StringComparison.Ordinal))
            {
                continue;
            }

            if (!lines[i + 1].StartsWith('#') && Resolve(address, lines[i + 1]) is { } variant)
            {
                var bandwidth = Bandwidth().Match(tag).Groups[1].Value;
                var resolution = Resolution().Match(tag).Groups[1].Value;
                variants.Add(new(variant, long.TryParse(bandwidth, CultureInfo.InvariantCulture, out var rate) ? rate : 0,
                    int.TryParse(resolution, CultureInfo.InvariantCulture, out var height) && height > 0 ? height : null));
            }
        }

        return variants;
    }

    public static HlsPlan PlanMedia(string[] lines, Uri address)
    {
        if (!lines.Contains("#EXT-X-ENDLIST") || lines.Any(IsUnsupportedTag))
        {
            throw new InvalidDataException("The HLS playlist cannot be stored offline.");
        }

        var files = new List<HlsFile>();
        var playlist = new List<string> { "#EXTM3U" };
        var segments = 0;
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var asset = MapUri().Match(line).Groups[1].Value;
                if (asset.Length == 0 || line.Contains("BYTERANGE=", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Unsupported initialization segment.");
                }

                playlist.Add($"#EXT-X-MAP:URI=\"{Add(asset, "init", ".mp4")}\"");
            }
            else if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                // The optional title is irrelevant to local playback.
                playlist.Add(line.Split(',', 2)[0] + ",");
            }
            else if (IsLocalTag(line))
            {
                playlist.Add(line);
            }
            else if (!line.StartsWith('#'))
            {
                playlist.Add(Add(line, "segment", ".ts"));
                segments++;
            }
        }

        if (segments == 0)
        {
            throw new InvalidDataException("No media segments.");
        }

        return new HlsPlan(string.Join('\n', playlist) + "\n", files);

        string Add(string value, string prefix, string fallbackExtension)
        {
            if (files.Count >= 10_000 || Resolve(address, value) is not { } target)
            {
                throw new InvalidDataException("Unsupported segment address.");
            }

            var extension = Path.GetExtension(target.AbsolutePath).ToLowerInvariant();
            if (extension is not (".ts" or ".mp4" or ".m4s" or ".aac" or ".mp3"))
            {
                extension = fallbackExtension;
            }
            var name = FormattableString.Invariant($"{prefix}-{files.Count:00000}{extension}");
            files.Add(new HlsFile(target, name));
            return name;
        }
    }

    public static bool IsLocalPlaylist(string path) => GetLocalAssets(path) is not null;

    public static IReadOnlyList<string>? GetLocalAssets(string path)
    {
        if (new FileInfo(path).Length > MaxPlaylistBytes)
        {
            return null;
        }

        var lines = ReadLines(File.ReadAllText(path));
        var folder = Path.GetDirectoryName(path)!;
        if (!lines.Contains("#EXT-X-ENDLIST"))
        {
            return null;
        }
        var assets = new List<string>();
        foreach (var line in lines.Skip(1))
        {
            if (IsLocalTag(line) || SegmentDuration().IsMatch(line))
            {
                continue;
            }

            var name = line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal) ? ExactMap().Match(line).Groups[1].Value : line;
            if (!LocalName().IsMatch(name) || !File.Exists(Path.Combine(folder, name)))
            {
                return null;
            }
            assets.Add(name);
        }
        return assets;
    }

    private static Uri? Resolve(Uri origin, string value) =>
        Uri.TryCreate(origin, value, out var address) ? PlaybackCatalog.TryHttpsUrl(address.AbsoluteUri) : null;

    private static bool IsLocalTag(string line) => line is "#EXT-X-ENDLIST" or "#EXT-X-DISCONTINUITY"
        or "#EXT-X-PLAYLIST-TYPE:VOD" or "#EXT-X-INDEPENDENT-SEGMENTS" || NumericTag().IsMatch(line);

    private static bool IsUnsupportedTag(string line) =>
        (line.StartsWith("#EXT-X-KEY:", StringComparison.Ordinal) && line != "#EXT-X-KEY:METHOD=NONE")
        || line.StartsWith("#EXT-X-SESSION-KEY:", StringComparison.Ordinal)
        || line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal)
        || line.StartsWith("#EXT-X-PART", StringComparison.Ordinal)
        || line.StartsWith("#EXT-X-SKIP:", StringComparison.Ordinal)
        || line == "#EXT-X-GAP";

    [GeneratedRegex("(?:[:,])BANDWIDTH=([0-9]+)")]
    private static partial Regex Bandwidth();

    [GeneratedRegex("(?:[:,])RESOLUTION=[0-9]+x([0-9]+)(?:,|$)")]
    private static partial Regex Resolution();

    [GeneratedRegex("""(?:[:,])URI="([^"]+)"(?:,|$)""")]
    private static partial Regex MapUri();

    [GeneratedRegex("""^#EXT-X-MAP:URI="([^"]+)"$""")]
    private static partial Regex ExactMap();

    [GeneratedRegex("""^(?:segment|init)-[0-9]{5}\.(?:ts|mp4|m4s|aac|mp3)$""")]
    private static partial Regex LocalName();

    [GeneratedRegex("""^#EXT-X-(?:VERSION|TARGETDURATION|MEDIA-SEQUENCE|DISCONTINUITY-SEQUENCE):[0-9]+$""")]
    private static partial Regex NumericTag();

    [GeneratedRegex("""^#EXTINF:[0-9]+(?:\.[0-9]+)?,$""")]
    private static partial Regex SegmentDuration();
}
