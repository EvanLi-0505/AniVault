using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Xml;

namespace AniVault.Playback;

internal enum DanmakuDensity { Low, Medium, High, All }
internal sealed record DanmakuComment(long Time, string Text, int Mode, int Color);

internal sealed class DanmakuTrack
{
    internal const int MaxDocumentSize = 4 * 1024 * 1024;
    internal const int Duration = 7000;
    private readonly DanmakuComment[] _comments;
    private readonly int[] _positionsInSecond;
    public int Count => _comments.Length;

    private DanmakuTrack(DanmakuComment[] comments)
    {
        _comments = comments;
        _positionsInSecond = new int[comments.Length];
        for (var i = 1; i < comments.Length; i++)
        {
            if (comments[i].Time / 1000 == comments[i - 1].Time / 1000)
            {
                _positionsInSecond[i] = _positionsInSecond[i - 1] + 1;
            }
        }
    }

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

    public IEnumerable<(int Index, DanmakuComment Comment)> At(long time, DanmakuDensity density)
    {
        var cap = density switch { DanmakuDensity.Low => 2, DanmakuDensity.Medium => 5, DanmakuDensity.High => 10, _ => int.MaxValue };
        var lo = 0;
        var hi = _comments.Length;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (_comments[mid].Time <= time - Duration)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        for (var i = lo; i < _comments.Length && _comments[i].Time <= time; i++)
        {
            if (_positionsInSecond[i] < cap)
            {
                yield return (i, _comments[i]);
            }
        }
    }
}

public interface IDanmakuSource
{
    Task<Stream> FetchBilibiliAsync(long cid, CancellationToken ct);
}

internal sealed class DanmakuSource(IHttpClientFactory clients, IPlaybackCatalog catalog) : IDanmakuSource
{
    internal const string ClientName = "danmaku";

    public async Task<Stream> FetchBilibiliAsync(long cid, CancellationToken ct)
    {
        if (cid <= 0 || !await catalog.IsEnabledAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("Online viewing is disabled or the episode ID is invalid.");
        }
        using var client = clients.CreateClient(ClientName);
        var response = await client.GetByteArrayAsync(
            FormattableString.Invariant($"https://comment.bilibili.com/{cid}.xml"), ct).ConfigureAwait(false);
        return new MemoryStream(response, writable: false);
    }
}
