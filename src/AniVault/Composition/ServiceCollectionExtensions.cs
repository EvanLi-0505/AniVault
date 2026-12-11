using System;
using AniVault.Data;
using AniVault.Metadata;
using AniVault.Metadata.Providers;
using AniVault.Playback;
using AniVault.Services;
using AniVault.Services.Artwork;
using AniVault.Services.Backup;
using AniVault.Services.Export;
using AniVault.Services.Logging;
using AniVault.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AniVault.Composition;

/// <summary>
/// The DI composition root, split into one method per subsystem so each stays small and a new
/// subsystem is a one-line addition in <see cref="App.BuildServiceProvider"/> rather than more
/// lines dropped into one long method.
///
/// This is also the template for adding a future pluggable subsystem (see
/// <c>Metadata/</c> + <see cref="AddMetadataServices"/> for the reference shape — provider
/// interface, isolated HTTP client, a service that gates network calls behind an explicit
/// setting, and its own launcher service for the UI). <c>Playback/</c> applies the same
/// pattern with the separate <c>network.onlineWatchEnabled</c> setting.
/// </summary>
internal static class ServiceCollectionExtensions
{
    /// <summary>Services with no feature attached to them: paths, navigation, dialogs, settings, theme, localization.</summary>
    public static IServiceCollection AddCoreInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IBootstrapConfigService, BootstrapConfigService>();
        services.AddSingleton<IAppPathService, AppPathService>();
        services.AddSingleton<ILibraryCacheService, LibraryCacheService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IMediaEditorService, MediaEditorService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<ISecureSettingsService, SecureSettingsService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<LocalizationService>();
        services.AddSingleton<ILocalizationService>(sp => sp.GetRequiredService<LocalizationService>());
        services.AddSingleton<ILocalLogReader>(sp => sp.GetRequiredService<FileLoggerProvider>());
        services.AddSingleton<MainWindow>();

        return services;
    }

    /// <summary>
    /// The connection string is resolved lazily (on first <c>CreateDbContext</c>), so the app
    /// can start and show first-run setup before a data directory has been chosen.
    /// </summary>
    public static IServiceCollection AddDatabase(this IServiceCollection services)
    {
        services.AddSingleton<IDbContextFactory<AppDbContext>, RuntimeDbContextFactory>();
        services.AddSingleton<DatabaseInitializer>();

        return services;
    }

    /// <summary>The local-library business logic — everything that works with zero network access.</summary>
    public static IServiceCollection AddDomainServices(this IServiceCollection services)
    {
        services.AddSingleton<IMediaService, MediaService>();
        services.AddSingleton<IMediaQueryService, MediaQueryService>();
        services.AddSingleton<ITagService, TagService>();
        services.AddSingleton<IArtworkService, ArtworkService>();
        services.AddSingleton<IMediaCardFactory, MediaCardFactory>();
        services.AddSingleton<IBackupService, BackupService>();
        services.AddSingleton<ILibraryExportService, LibraryExportService>();

        return services;
    }

    /// <summary>
    /// Metadata networking runs only from an explicit user action
    /// while <c>network.onlineSearchEnabled</c> is on (enforced in <see cref="MetadataService"/>,
    /// never here). One shared, capped, identified <see cref="System.Net.Http.HttpClient"/> for
    /// every provider.
    /// </summary>
    public static IServiceCollection AddMetadataServices(this IServiceCollection services, string appVersion)
    {
        services.AddSingleton<ProviderRequestPolicy>();
        services.AddSingleton<IAnimeScheduleService, AnimeScheduleService>();
        services.AddSingleton<IAnimeFlowDirectoryClient, AnimeFlowDirectoryClient>();
        services.AddSingleton<ISourceIconDownloadService, SourceIconDownloadService>();
        services.AddHttpClient(ProviderHttp.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"AniVault/{appVersion} (personal media library)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        })
        .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
        })
        .AddHttpMessageHandler(sp => new ProviderRequestHandler(sp.GetRequiredService<ProviderRequestPolicy>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ProviderRequestHandler>>(), media: false))
        .RemoveAllLoggers();

        services.AddSingleton<ICustomProviderStore, CustomProviderStore>();
        services.AddSingleton<IMetadataProvider, BangumiProvider>();
        services.AddSingleton<IMetadataProvider, AniListProvider>();
        services.AddSingleton<IMetadataProvider, JikanProvider>();
        services.AddSingleton<IMetadataProvider, KitsuProvider>();
        services.AddSingleton<IMetadataProvider, TmdbProvider>();
        services.AddSingleton<IMetadataProvider, CustomMetadataProvider>();
        services.AddSingleton<IMetadataService, MetadataService>();
        services.AddSingleton<IImageDownloadService, ImageDownloadService>();
        services.AddSingleton<IMetadataImporter, MetadataImporter>();
        services.AddSingleton<IOnlineSearchService, OnlineSearchService>();
        services.AddSingleton<ICustomProviderService, CustomProviderService>();

        return services;
    }

    /// <summary>
    /// Small, self-contained features that are neither core infrastructure nor part of the
    /// metadata subsystem. Each is a launcher service + its own window/ViewModel pair — the
    /// pattern to copy for the next standalone feature.
    /// </summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddSingleton<IRatingCalculatorService, RatingCalculatorService>();
        services.AddSingleton<IMediaReviewService, MediaReviewService>();
        services.AddSingleton<IMediaReviewLauncher, MediaReviewLauncher>();
        services.AddSingleton<IRatingGuideService, RatingGuideService>();
        services.AddSingleton<ICompressArtworkService, CompressArtworkService>();

        return services;
    }

    public static IServiceCollection AddPlaybackServices(this IServiceCollection services, string appVersion)
    {
        services.AddHttpClient(PlaybackCatalog.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(12);
            client.MaxResponseContentBufferSize = 1024 * 1024;
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"AniVault/{appVersion}");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        })
        .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
        })
        .AddHttpMessageHandler(sp => new ProviderRequestHandler(sp.GetRequiredService<ProviderRequestPolicy>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ProviderRequestHandler>>(), media: false))
        .RemoveAllLoggers();
        services.AddHttpClient(PlaybackCache.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"AniVault/{appVersion}");
        })
            .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            })
        .AddHttpMessageHandler(sp => new ProviderRequestHandler(sp.GetRequiredService<ProviderRequestPolicy>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ProviderRequestHandler>>(), media: true))
            .RemoveAllLoggers();
        services.AddSingleton<IPlaybackCatalog, PlaybackCatalog>();
        services.AddSingleton<IPlaybackCache, PlaybackCache>();
        services.AddHttpClient(DanmakuSource.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(8);
            client.MaxResponseContentBufferSize = DanmakuTrack.MaxDocumentSize;
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"AniVault/{appVersion}");
        }).ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = false,
            UseCookies = false,
        }).AddHttpMessageHandler(sp => new ProviderRequestHandler(sp.GetRequiredService<ProviderRequestPolicy>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ProviderRequestHandler>>(), media: false)).RemoveAllLoggers();
        services.AddSingleton<IDanmakuSource, DanmakuSource>();
        services.AddSingleton<IDanmakuSettingsService, DanmakuSettingsService>();
        services.AddSingleton<IOnlinePrecache, OnlinePrecache>();
        services.AddSingleton<IPlaybackLauncher, PlaybackLauncher>();
        services.AddSingleton<INativePlaybackLauncher, NativePlaybackLauncher>();
        services.AddSingleton<ISeasonDownloadLauncher, SeasonDownloadLauncher>();
        services.AddTransient<PlaybackViewModel>();
        services.AddTransient<PlaybackSettingsViewModel>();
        return services;
    }

    /// <summary>Page/window ViewModels. The shell is a singleton (one nav back-stack); everything else is transient.</summary>
    public static IServiceCollection AddViewModels(this IServiceCollection services)
    {
        services.AddSingleton<ShellViewModel>();
        services.AddTransient<LibraryLayout>();
        services.AddTransient<FirstRunViewModel>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<AnimeScheduleViewModel>();
        services.AddTransient<LibraryViewModel>();
        services.AddTransient<MediaDetailViewModel>();
        services.AddTransient<TagsViewModel>();
        services.AddTransient<SeasonsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<SettingsLogsViewModel>();
        services.AddTransient<SettingsCacheViewModel>();
        services.AddTransient<SettingsDanmakuViewModel>();
        services.AddTransient<BackupExportViewModel>();
        services.AddTransient<MetadataSettingsViewModel>();
        services.AddTransient<CustomProviderViewModel>();
        services.AddTransient<RatingCalculatorViewModel>();
        services.AddTransient<MediaReviewViewModel>();
        services.AddTransient<OnlineSearchViewModel>();
        services.AddTransient<CompressArtworkViewModel>();
        services.AddTransient<MediaEditorViewModel>();
        services.AddTransient<TagPickerViewModel>();
        services.AddTransient<FilterPanelViewModel>();

        return services;
    }
}
