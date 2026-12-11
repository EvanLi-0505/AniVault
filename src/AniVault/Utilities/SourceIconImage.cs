using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AniVault.Utilities;

internal static class SourceIconImage
{
    private const int IconSize = 96;
    private const int ImportByteLimit = 8 * 1024 * 1024;
    private const int ImportDimensionLimit = 4096;
    private const int StoredByteLimit = 48 * 1024;
    private const string BundledPrefix = "AniVault.Resources.SourceIcons.";
    private const string PngExtension = ".png";
    private static readonly Lazy<IReadOnlyDictionary<string, ImageSource>> BundledIcons = new(LoadBundledIcons);

    internal static ImageSource? BundledFor(string? builtInId)
        => builtInId is null ? null : BundledIcons.Value.GetValueOrDefault(builtInId);

    internal static Task<string?> ImportAsync(string path) => Task.Run(() => Import(path));

    internal static Task<string?> ImportAsync(byte[] bytes) => Task.Run(() =>
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return Import(stream);
    });

    private static string? Import(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || new Uri(path).IsUnc)
            {
                return null;
            }
            using var file = File.OpenRead(path);
            return Import(file);
        }
        catch (Exception ex) when (IsImageError(ex))
        {
            return null;
        }
    }

    private static string? Import(Stream input)
    {
        try
        {
            if (input.Length is <= 0 or > ImportByteLimit)
            {
                return null;
            }
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);
            if (decoder is not (PngBitmapDecoder or JpegBitmapDecoder or BmpBitmapDecoder or GifBitmapDecoder or IconBitmapDecoder)
                || decoder.Frames.Count == 0)
            {
                return null;
            }

            var frame = decoder is IconBitmapDecoder
                ? decoder.Frames.MaxBy(item => Math.Max(item.PixelWidth, item.PixelHeight))!
                : decoder.Frames[0];
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            if (width is <= 0 or > ImportDimensionLimit || height is <= 0 or > ImportDimensionLimit)
            {
                return null;
            }
            var scale = Math.Min(1d, (double)IconSize / Math.Max(width, height));
            BitmapSource resized = frame;
            if (scale < 1)
            {
                var scaledWidth = Math.Max(1, Math.Round(width * scale));
                var scaledHeight = Math.Max(1, Math.Round(height * scale));
                resized = new TransformedBitmap(frame, new ScaleTransform(scaledWidth / width, scaledHeight / height));
            }
            var pixels = new FormatConvertedBitmap(resized, PixelFormats.Bgra32, null, 0);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using var encoded = new MemoryStream();
            encoder.Save(encoded);
            return encoded.Length <= StoredByteLimit ? Convert.ToBase64String(encoded.ToArray()) : null;
        }
        catch (Exception ex) when (IsImageError(ex))
        {
            return null;
        }
    }

    internal static ImageSource? Decode(string? storedPng)
    {
        if (storedPng is null || storedPng.Length > (StoredByteLimit + 2) / 3 * 4)
        {
            return null;
        }

        try
        {
            return DecodePng(Convert.FromBase64String(storedPng));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static ImageSource? DecodePng(byte[] bytes)
    {
        ReadOnlySpan<byte> pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (bytes.Length is < 24 or > StoredByteLimit || !bytes.AsSpan().StartsWith(pngSignature)
            || !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8)
            || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4)) is 0 or > IconSize
            || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4)) is 0 or > IconSize)
        {
            return null;
        }
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception ex) when (IsImageError(ex))
        {
            return null;
        }
    }

    private static IReadOnlyDictionary<string, ImageSource> LoadBundledIcons()
    {
        var icons = new Dictionary<string, ImageSource>(StringComparer.Ordinal);
        var assembly = typeof(SourceIconImage).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(BundledPrefix, StringComparison.Ordinal)
                || !name.EndsWith(PngExtension, StringComparison.Ordinal))
            {
                continue;
            }
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null || stream.Length is <= 0 or > StoredByteLimit)
            {
                continue;
            }
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (DecodePng(bytes) is { } image)
            {
                icons.Add(name[BundledPrefix.Length..^PngExtension.Length], image);
            }
        }
        return icons;
    }

    private static bool IsImageError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or InvalidOperationException or FormatException or COMException;
}
