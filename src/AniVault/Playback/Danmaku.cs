using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Xml;

namespace AniVault.Playback;

internal enum DanmakuDensity { Low, Medium, High, All }
internal sealed record DanmakuComment(long Time, string Text, int Mode, int Color);

internal sealed class DanmakuTrack
{
    internal const int MaxDocumentSize = 4 * 1024 * 1024;
    private readonly DanmakuComment[] _comments;
    public int Count => _comments.Length;

    private DanmakuTrack(DanmakuComment[] comments) => _comments = comments;

    internal const int PreviewDuration = 12000;

    internal static DanmakuTrack Preview(string scrolling, string top, string bottom)
        => new([
            new(0, scrolling, 1, 0xFFFFFF), new(0, top, 5, 0xFFFFFF), new(0, bottom, 4, 0xFFFFFF),
            new(2600, scrolling, 1, 0xFFFFFF), new(4000, top, 5, 0xFFFFFF), new(4000, bottom, 4, 0xFFFFFF),
            new(5200, scrolling, 1, 0xFFFFFF), new(7800, scrolling, 1, 0xFFFFFF),
            new(8000, top, 5, 0xFFFFFF), new(8000, bottom, 4, 0xFFFFFF), new(10400, scrolling, 1, 0xFFFFFF),
        ]);

    public static DanmakuTrack Read(Stream stream, CancellationToken ct)
    {
        using var xml = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = MaxDocumentSize,
            IgnoreWhitespace = true,
        });
        if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "i")
        {
            throw new InvalidDataException("Invalid danmaku document.");
        }
        var comments = new List<DanmakuComment>();
        while (!xml.EOF)
        {
            ct.ThrowIfCancellationRequested();
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "d" || xml.Depth != 1)
            {
                xml.Read();
                continue;
            }

            var attributes = xml.GetAttribute("p")?.Split(',', 6);
            var text = xml.ReadElementContentAsString().Trim();
            if (attributes is not { Length: >= 4 } || text.Length is < 1 or > 180 || text.Any(char.IsControl)
                || !double.TryParse(attributes[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var time)
                || !double.IsFinite(time) || time is < 0 or > 86400
                || !int.TryParse(attributes[1], out var mode) || mode is not (1 or 4 or 5)
                || !int.TryParse(attributes[3], out var color) || color is < 0 or > 0xFFFFFF)
            {
                continue;
            }
            comments.Add(new((long)(time * 1000), text, mode, color));
            if (comments.Count > 30_000)
            {
                throw new InvalidDataException("Too many danmaku comments.");
            }
        }
        return new(comments.OrderBy(comment => comment.Time).ToArray());
    }

    internal static DanmakuTrack ReadGamer(Stream stream, CancellationToken ct)
    {
        using var json = JsonDocument.Parse(stream);
        if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() > 30_000)
        {
            throw new InvalidDataException("Invalid Gamer danmaku export.");
        }
        var comments = new List<DanmakuComment>();
        foreach (var item in json.RootElement.EnumerateArray())
        {
            ct.ThrowIfCancellationRequested();
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("time", out var time)
                || time.ValueKind != JsonValueKind.Number || !time.TryGetInt64(out var clock) || clock is < 0 or > 864_000
                || !item.TryGetProperty("position", out var position) || position.ValueKind != JsonValueKind.Number
                || !position.TryGetInt32(out var placement) || placement is < 0 or > 2
                || !item.TryGetProperty("text", out var message) || message.ValueKind != JsonValueKind.String
                || message.GetString()?.Trim() is not { Length: >= 1 and <= 180 } text || text.Any(char.IsControl)
                || !item.TryGetProperty("color", out var color) || color.ValueKind != JsonValueKind.String
                || color.GetString() is not { Length: 7 } hex || hex[0] != '#'
                || !int.TryParse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            {
                continue;
            }
            var mode = placement switch { 0 => 1, 1 => 5, _ => 4 };
            comments.Add(new(clock * 100, text, mode, rgb));
        }
        return new(comments.OrderBy(comment => comment.Time).ToArray());
    }

    public IEnumerable<(int Index, DanmakuComment Comment)> At(long time, DanmakuDensity density, DanmakuDisplayOptions options)
    {
        var cap = density switch { DanmakuDensity.Low => 2, DanmakuDensity.Medium => 5, DanmakuDensity.High => 10, _ => int.MaxValue };
        var oldest = Math.Max(0, time - Math.Max(options.ScrollDuration, DanmakuDisplayOptions.FixedDuration));
        var firstSecond = oldest / 1000 * 1000;
        var lo = 0;
        var hi = _comments.Length;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (_comments[mid].Time < firstSecond)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        var second = -1L;
        var seen = 0;
        for (var i = lo; i < _comments.Length && _comments[i].Time <= time; i++)
        {
            var comment = _comments[i];
            if (!options.Shows(comment.Mode))
            {
                continue;
            }
            if (second != comment.Time / 1000)
            {
                second = comment.Time / 1000;
                seen = 0;
            }
            var duration = comment.Mode == 1 ? options.ScrollDuration : DanmakuDisplayOptions.FixedDuration;
            if (seen++ < cap && time - comment.Time < duration)
            {
                yield return (i, comment);
            }
        }
    }
}

public interface IDanmakuSource
{
    Task<Stream> FetchBilibiliAsync(long cid, CancellationToken ct);
    Task<Stream?> FetchForEpisodeAsync(NativePlaybackQueue queue, NativePlaybackEntry entry, bool includeRelated,
        CancellationToken ct, PlaybackProvider activeProvider = PlaybackProvider.None) => Task.FromResult<Stream?>(null);
    Task RememberBilibiliAsync(NativePlaybackQueue queue, NativePlaybackEntry entry, long cid, CancellationToken ct)
        => Task.CompletedTask;
}
