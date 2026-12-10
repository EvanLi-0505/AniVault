using System.ComponentModel;
using System.Text.Json;
using AniVault.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AniVault.Services;

public interface IDanmakuSettingsService : INotifyPropertyChanged
{
    DanmakuDisplayOptions Current { get; }
    Task LoadAsync();
    Task SaveAsync(DanmakuDisplayOptions options);
}

internal sealed class DanmakuSettingsService(ISettingsService settings, ILogger<DanmakuSettingsService> logger)
    : ObservableObject, IDanmakuSettingsService
{
    internal const string SettingKey = "playback.danmakuDisplay";
    private readonly SemaphoreSlim _settingsLock = new(1);
    private DanmakuDisplayOptions? _saved;
    private DanmakuDisplayOptions _current = new();

    public DanmakuDisplayOptions Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }

    public async Task LoadAsync()
    {
        await _settingsLock.WaitAsync();
        try
        {
            if (_saved is not null)
            {
                return;
            }
            var json = await settings.GetAsync(SettingKey);
            if (!string.IsNullOrWhiteSpace(json))
            {
                try
                {
                    Current = JsonSerializer.Deserialize<DanmakuDisplayOptions>(json)?.Normalized() ?? new();
                }
                catch (JsonException)
                {
                    logger.LogWarning("Could not read the saved danmaku display settings.");
                }
            }
            _saved = Current;
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    public async Task SaveAsync(DanmakuDisplayOptions options)
    {
        var snapshot = options.Normalized();
        Current = snapshot;
        await _settingsLock.WaitAsync();
        try
        {
            if (snapshot == Current && snapshot != _saved)
            {
                await settings.SetAsync(SettingKey, JsonSerializer.Serialize(snapshot));
                _saved = snapshot;
            }
        }
        finally
        {
            _settingsLock.Release();
        }
    }
}
