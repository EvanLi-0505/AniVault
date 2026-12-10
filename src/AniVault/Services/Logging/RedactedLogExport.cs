using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AniVault.Services.Logging;

internal static partial class RedactedLogExport
{
    private const string TimestampFormat = FileLoggerProvider.TimestampFormat;

    internal static async Task WriteAsync(string path, IReadOnlyList<LocalLogEntry> entries, string heading)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, Format(entries, heading)).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static string Format(IReadOnlyList<LocalLogEntry> entries, string heading)
    {
        var output = new StringBuilder().AppendLine(heading).AppendLine();
        foreach (var entry in entries)
        {
            using var reader = new StringReader(entry.Text);
            var line = reader.ReadLine();
            if (line is null || line.Length <= 30 || !DateTime.TryParseExact(line.AsSpan(0, 23), TimestampFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                continue;
            }

            var separator = line.IndexOf(" - ", 30, StringComparison.Ordinal);
            var category = separator > 30 ? line[30..separator] : string.Empty;
            var component = Component(category);
            var message = separator > 30 ? line[(separator + 3)..] : string.Empty;
            output.Append(time.ToString(TimestampFormat, CultureInfo.InvariantCulture)).Append('\t')
                .Append(entry.Level).Append('\t').Append(component).Append('\t')
                .AppendLine(RecognizedDiagnostics(component, message));
        }
        return output.ToString();
    }

    private static string Component(string category)
    {
        // Category names, messages, stack traces and search terms can contain user data.
        if (category.StartsWith("AniVault.Metadata.", StringComparison.Ordinal))
        {
            return "Network";
        }
        if (category.StartsWith("AniVault.Playback.", StringComparison.Ordinal) || category == "AniVault.Views.NativePlayerWindow")
        {
            return "Playback";
        }
        return category.StartsWith("AniVault.Services.Backup.", StringComparison.Ordinal) ? "Backup" : "Application";
    }

    private static string? RecognizedDiagnostics(string component, string message)
    {
        var match = component switch
        {
            "Network" => ProviderEvent().Match(message),
            "Playback" => PlaybackEvent().Match(message),
            _ => null,
        };
        if (match is not { Success: true })
        {
            return null;
        }

        var stage = match.Groups["stage"].Value;
        var status = match.Groups["status"].Value;
        var outcome = status.Length > 0 ? "HTTP " + status : match.Groups["outcome"].Value;
        var elapsed = match.Groups["elapsed"].Value;
        return stage + " " + outcome + (elapsed.Length > 0 ? " " + elapsed + " ms" : string.Empty);
    }

    [GeneratedRegex(@"^Provider HTTP (?<stage>Search|Episodes|StreamAddress|QualityProbe|Metadata|Media) \S+ (?:returned|skipped locally due to) (?<status>[1-5][0-9]{2})\b(?: in (?<elapsed>[0-9]{1,9}) ms\.)?", RegexOptions.CultureInvariant)]
    private static partial Regex ProviderEvent();

    [GeneratedRegex(@"^Playback (?<stage>Search|Episodes|StreamAddress|QualityProbe|MediaConnection|VlcDecode|VlcStop) .+ (?:(?<outcome>Success|Empty|NoAddress|Resolved|TimeoutOrCanceled|Buffering|TimeAdvanced|Completed)|HTTP (?<status>[1-5][0-9]{2})) in (?<elapsed>[0-9]{1,9}) ms\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PlaybackEvent();
}
