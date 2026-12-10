using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AniVault.Models;
using Microsoft.Win32;

namespace AniVault.Services;

public enum AppTheme
{
    Dark,
    Light,
    System,
}

public enum AppAccent { Default, Teal, Green, Violet, Rose, Amber }

/// <summary>
/// Swaps the application's theme resource dictionary at runtime and remembers the choice.
/// Every View references colours with <c>DynamicResource</c>, so a swap is instant.
/// </summary>
public interface IThemeService
{
    AppTheme Current { get; }
    AppAccent Accent { get; }
    string FontName { get; }
    IReadOnlyList<string> FontOptions { get; }

    /// <summary>Loads the saved theme and applies it. Call once at startup.</summary>
    Task InitializeAsync();

    Task SetThemeAsync(AppTheme theme);
    Task SetAccentAsync(AppAccent accent);
    Task SetFontAsync(string? font);
}

public sealed class ThemeService(ISettingsService settings) : IThemeService, IDisposable
{
    private const string ThemeMarker = "Theme.xaml";
    private const string DefaultFont = "Segoe UI, Microsoft YaHei UI, sans-serif";
    private readonly SemaphoreSlim _saveGate = new(1);
    private readonly Lazy<IReadOnlyList<string>> _fonts = new(() => [string.Empty, .. Fonts.SystemFontFamilies
        .Select(font => font.Source).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)]);
    private bool _watchingSystem;
    private AppTheme? _appliedTheme;
    public AppTheme Current { get; private set; } = AppTheme.Dark;
    public AppAccent Accent { get; private set; }
    public string FontName { get; private set; } = string.Empty;
    public IReadOnlyList<string> FontOptions => _fonts.Value;

    public async Task InitializeAsync()
    {
        Current = ParseOrDefault<AppTheme>(await settings.GetAsync(SettingKeys.Theme));
        Accent = ParseOrDefault<AppAccent>(await settings.GetAsync(SettingKeys.ThemeAccent));
        FontName = AvailableFont(await settings.GetAsync(SettingKeys.UiFont));
        ApplyPalette();
        ApplyFont();
        UpdateSystemSubscription();
    }

    public async Task SetThemeAsync(AppTheme theme)
    {
        if (theme == Current || !Enum.IsDefined(theme))
        {
            return;
        }

        Current = theme;
        ApplyPalette();
        UpdateSystemSubscription();
        await SaveAsync(SettingKeys.Theme, () => Current.ToString());
    }

    public async Task SetAccentAsync(AppAccent accent)
    {
        if (accent == Accent || !Enum.IsDefined(accent))
        {
            return;
        }
        Accent = accent;
        ApplyPalette();
        await SaveAsync(SettingKeys.ThemeAccent, () => Accent.ToString());
    }

    public async Task SetFontAsync(string? font)
    {
        var available = AvailableFont(font);
        if (FontName == available)
        {
            return;
        }
        FontName = available;
        ApplyFont();
        await SaveAsync(SettingKeys.UiFont, () => FontName.Length == 0 ? null : FontName);
    }

    private string AvailableFont(string? font) => string.IsNullOrWhiteSpace(font) ? string.Empty
        : FontOptions.FirstOrDefault(option => string.Equals(option, font, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

    private async Task SaveAsync(string key, Func<string?> value)
    {
        await _saveGate.WaitAsync();
        try { await settings.SetAsync(key, value()); }
        finally { _saveGate.Release(); }
    }

    private void ApplyFont()
    {
        if (Application.Current is { } app)
        {
            app.Resources["Font.App"] = new FontFamily(FontName.Length == 0 ? DefaultFont : $"{FontName}, {DefaultFont}");
        }
    }

    private void ApplyPalette(bool systemChange = false)
    {
        if (Application.Current is null)
        {
            return;
        }

        var theme = Current == AppTheme.System ? ReadSystemTheme() : Current;
        if (systemChange && _appliedTheme == theme)
        {
            return;
        }
        var uri = new Uri(
            $"pack://application:,,,/AniVault;component/Resources/Themes/{theme}Theme.xaml", UriKind.Absolute);
        var dictionary = new ResourceDictionary { Source = uri };
        if (Accent != AppAccent.Default)
        {
            var color = ((SolidColorBrush)dictionary[$"Brush.Accent.{Accent}"]).Color;
            SetAccentColor(dictionary, "Primary", color);
            SetAccentColor(dictionary, "PrimaryHover", Blend(color, theme == AppTheme.Dark ? Colors.White : Colors.Black, 0.12));
            SetAccentColor(dictionary, "PrimaryPressed", Blend(color, Colors.Black, theme == AppTheme.Dark ? 0.12 : 0.22));
        }

        var merged = Application.Current.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d =>
            d.Source is { } s && s.OriginalString.EndsWith(ThemeMarker, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            merged[merged.IndexOf(existing)] = dictionary;
        }
        else
        {
            merged.Insert(0, dictionary);
        }
        _appliedTheme = theme;
    }

    private static T ParseOrDefault<T>(string? value) where T : struct, Enum
        => Enum.TryParse<T>(value, ignoreCase: true, out var result) && Enum.IsDefined(result) ? result : default;

    private static void SetAccentColor(ResourceDictionary palette, string name, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        palette[$"Color.{name}"] = color;
        palette[$"Brush.{name}"] = brush;
    }

    private static Color Blend(Color from, Color towards, double amount)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromRgb(Mix(from.R, towards.R), Mix(from.G, towards.G), Mix(from.B, towards.B));
    }

    private static AppTheme ReadSystemTheme()
    {
        try
        {
            const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return Registry.GetValue(personalize, "AppsUseLightTheme", 1) is 0 ? AppTheme.Dark : AppTheme.Light;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return AppTheme.Dark;
        }
    }

    private void UpdateSystemSubscription()
    {
        var follow = Current == AppTheme.System && Application.Current is not null;
        if (follow && !_watchingSystem)
        {
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            _watchingSystem = true;
        }
        else if (!follow && _watchingSystem)
        {
            StopWatchingSystem();
        }
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Application.Current?.Dispatcher is { HasShutdownStarted: false } dispatcher)
        {
            _ = dispatcher.InvokeAsync(() =>
            {
                if (_watchingSystem && Current == AppTheme.System)
                {
                    ApplyPalette(systemChange: true);
                }
            }, DispatcherPriority.Background);
        }
    }

    public void Dispose() => StopWatchingSystem();

    private void StopWatchingSystem()
    {
        if (_watchingSystem)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _watchingSystem = false;
        }
    }
}
