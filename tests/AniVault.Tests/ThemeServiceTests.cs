using System.Threading.Tasks;
using AniVault.Models;
using AniVault.Services;

namespace AniVault.Tests;

public class ThemeServiceTests
{
    [Fact]
    public async Task Theme_Defaults_To_Dark_And_Persists_Changes()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var service = new ThemeService(settings);

        await service.InitializeAsync();
        Assert.Equal(AppTheme.Dark, service.Current);

        await service.SetThemeAsync(AppTheme.Light);
        Assert.Equal(AppTheme.Light, service.Current);
        Assert.Equal("Light", await settings.GetAsync(SettingKeys.Theme));

        // A fresh service reads the saved value.
        var reloaded = new ThemeService(settings);
        await reloaded.InitializeAsync();
        Assert.Equal(AppTheme.Light, reloaded.Current);
    }

    [Fact]
    public async Task AppearanceChoicesReloadIndependentlyAndInvalidValuesFallBack()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        await settings.SetAsync(SettingKeys.Theme, "300");
        await settings.SetAsync(SettingKeys.ThemeAccent, "bad");
        await settings.SetAsync(SettingKeys.UiFont, "missing font fixture");
        using var service = new ThemeService(settings);
        await service.InitializeAsync();
        Assert.Equal(AppTheme.Dark, service.Current);
        Assert.Equal(AppAccent.Default, service.Accent);
        Assert.Equal(string.Empty, service.FontName);

        var installedFont = service.FontOptions.First(name => !string.IsNullOrEmpty(name));
        await service.SetThemeAsync(AppTheme.System);
        await service.SetAccentAsync(AppAccent.Teal);
        await service.SetFontAsync(installedFont);

        using var reloaded = new ThemeService(settings);
        await reloaded.InitializeAsync();
        Assert.Equal(AppTheme.System, reloaded.Current);
        Assert.Equal(AppAccent.Teal, reloaded.Accent);
        Assert.Equal(installedFont, reloaded.FontName);
        await reloaded.SetThemeAsync(AppTheme.Light);
        Assert.Equal("Teal", await settings.GetAsync(SettingKeys.ThemeAccent));
        Assert.Equal(installedFont, await settings.GetAsync(SettingKeys.UiFont));
    }
}
