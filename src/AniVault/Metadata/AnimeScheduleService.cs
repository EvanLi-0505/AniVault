using System.IO;
using System.Net.Http;
using System.Text.Json;
using AniVault.Metadata.Providers;
using AniVault.Models;
using AniVault.Services;
using Microsoft.Extensions.Logging;

namespace AniVault.Metadata;

public interface IAnimeScheduleService
{
    Task<AnimeScheduleSnapshot> ReadLocalAsync();

    /// <summary>Returns null when online metadata lookup is disabled.</summary>
    Task<AnimeScheduleSnapshot?> RefreshAsync(CancellationToken cancellationToken);
}

public sealed class AnimeScheduleService : IAnimeScheduleService
{
    private const string Endpoint = "https://raw.githubusercontent.com/bangumi-data/bangumi-data/master/dist/data.json";
    private const int MaxFeedBytes = 16 * 1024 * 1024;
    private const int MaxCacheBytes = 2 * 1024 * 1024;
    private const string SeedResource = "AniVault.Resources.anime-schedule-snapshot.json";
    private readonly ISettingsService _settings;
    private readonly IAppPathService _paths;
    private readonly ILogger<AnimeScheduleService> _logger;
    private readonly ProviderHttp _http;

    public AnimeScheduleService(IHttpClientFactory clientFactory, ISettingsService settings,
        IAppPathService paths, ILogger<AnimeScheduleService> logger)
    {
        _settings = settings;
        _paths = paths;
        _logger = logger;
        _http = new ProviderHttp(clientFactory, "bangumi-data", MaxFeedBytes);
    }

    private string CachePath => Path.Combine(_paths.DisposableCacheDirectory, LibraryCachePaths.Schedule);

    public async Task<AnimeScheduleSnapshot> ReadLocalAsync()
    {
        try
        {
            if (File.Exists(CachePath))
            {
                await using var stream = new FileStream(CachePath, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
                if (stream.Length <= MaxCacheBytes &&
                    await JsonSerializer.DeserializeAsync<AnimeScheduleSnapshot>(stream).ConfigureAwait(false) is
                        { Titles.Length: > 0 } snapshot &&
                    snapshot.Titles.All(title => title is not null && !string.IsNullOrWhiteSpace(title.OriginalTitle)))
                {
                    return snapshot;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Unable to read the local anime schedule. Using the bundled snapshot.");
        }

        await using var seed = typeof(AnimeScheduleService).Assembly.GetManifestResourceStream(SeedResource)
            ?? throw new InvalidOperationException("The bundled anime schedule is missing.");
        using var feed = await JsonDocument.ParseAsync(seed).ConfigureAwait(false);
        var retrievedAt = feed.RootElement.GetProperty("retrievedAt").GetDateTimeOffset();
        return AnimeSchedule.Parse(feed.RootElement, retrievedAt);
    }

    public async Task<AnimeScheduleSnapshot?> RefreshAsync(CancellationToken cancellationToken)
    {
        if (!await _settings.GetBoolAsync(SettingKeys.OnlineSearchEnabled, SettingKeys.DefaultOnlineSearchEnabled,
                cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        using var feed = await _http.GetJsonAsync(Endpoint, cancellationToken).ConfigureAwait(false);
        var snapshot = AnimeSchedule.Parse(feed.RootElement, DateTimeOffset.UtcNow);
        var target = CachePath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var stage = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       bufferSize: 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (stream.Length > MaxCacheBytes)
                {
                    throw new IOException("The anime schedule cache exceeds the maximum size.");
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(stage, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(stage))
            {
                File.Delete(stage);
            }
        }
        return snapshot;
    }
}
