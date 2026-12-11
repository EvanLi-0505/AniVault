using AniVault.Services;

namespace AniVault.Tests;

public sealed class LocalizationServiceTests
{
    [Fact]
    public async Task DefaultsToChineseAndPreservesSavedEnglish()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var localization = new LocalizationService(settings);
        Assert.Equal(AppLanguage.Chinese, localization.Current);
        await localization.InitializeAsync();
        Assert.Equal(AppLanguage.Chinese, localization.Current);
        await localization.SetLanguageAsync(AppLanguage.English);
        var reopened = new LocalizationService(settings);
        await reopened.InitializeAsync();
        Assert.Equal(AppLanguage.English, reopened.Current);
        await reopened.SetLanguageAsync(AppLanguage.Chinese);
    }
}
