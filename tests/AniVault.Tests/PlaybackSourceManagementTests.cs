using AniVault.Playback;
using AniVault.Services;

namespace AniVault.Tests;

public sealed class PlaybackSourceManagementTests
{
    [Fact]
    public void TransferRoundTripUsesOnlyTheShareableFields()
    {
        var source = new CustomPlaybackSource("Feed", "https://feed.example/search?q={title}", IsPreset: true,
            AutoLoadEpisodes: true, Id: "internal", Disabled: true, IconPng: "local icon");
        Assert.True(PlaybackSourceTransfer.IsShareable(source));
        var transferred = PlaybackSourceTransfer.Deserialize(PlaybackSourceTransfer.Serialize(source));
        Assert.Equal(new CustomPlaybackSource(source.Name, source.UrlTemplate), transferred);
        Assert.False(PlaybackSourceTransfer.IsShareable(source with { UrlTemplate = source.UrlTemplate + "&key=private" }));
        Assert.False(PlaybackSourceTransfer.IsShareable(source with { UrlTemplate = "https://user:secret@feed.example/?q={title}" }));
        Assert.Null(PlaybackSourceTransfer.Deserialize("{\"Format\":\"AniVault.PlaybackSource.V1\"}"));
    }

    [Fact]
    public async Task LegacyOrderAndPreferencesSurviveReorderAndRestart()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory();
        var secrets = new SecureSettingsService(settings);
        await settings.SetAsync("playback.customSources", """
            [{"Name":"Legacy feed","UrlTemplate":"https://feed.example/?title={title}","IsPreset":true,"AutoLoadEpisodes":true},
             {"Name":"Legacy website","UrlTemplate":"https://view.example/","BrowserOnly":true}]
            """);
        await settings.SetAsync("playback.builtInSources", """
            {"Playback.Xifan":{"Address":"https://mirror.example/","IsPreset":true,"AutoLoadEpisodes":true},
             "Playback.Girigiri":{"Disabled":true}}
            """);
        var catalog = new PlaybackCatalog(http, settings, secrets);
        var cards = await catalog.GetSourceCardsAsync();
        var feed = cards[0];
        var website = cards[1];
        var xifan = cards[2];
        Assert.Equal("Legacy feed", feed.Source.Name);
        Assert.Equal("Legacy website", website.Source.Name);
        Assert.Equal(PlaybackProvider.Xifan, xifan.Source.Provider);
        Assert.DoesNotContain(await catalog.GetSourcesAsync(), source => source.Provider == PlaybackProvider.Girigiri);

        await catalog.SaveSourceOrderAsync([xifan.Id, website.Id, feed.Id, .. cards.Skip(3).Select(card => card.Id)]);
        var restarted = new PlaybackCatalog(http, settings, secrets);
        var reordered = await restarted.GetSourceCardsAsync();
        Assert.Equal(new[] { xifan.Id, website.Id, feed.Id }, reordered.Take(3).Select(card => card.Id));
        var effective = await restarted.GetSourcesAsync();
        Assert.Equal("mirror.example", effective[0].WebsiteOrigin!.Host);
        Assert.Equal("Legacy website", effective[1].Name);
        Assert.True(effective[2].IsPreset && effective[2].AutoLoadEpisodes);
        var edited = reordered[2].Custom! with { Name = "Renamed feed" };
        await restarted.SaveCustomSourcesAsync([edited, website.Custom!]);
        Assert.Equal("Renamed feed", (await restarted.GetSourceCardsAsync())[2].Source.Name);
    }

    [Fact]
    public async Task HideAndRestoreKeepBuiltInOverridesAndDisabledState()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var catalog = new PlaybackCatalog(new FakeHttpClientFactory(), settings, new SecureSettingsService(settings));
        const string id = "Playback.Xifan";
        var options = new BuiltInPlaybackOptions("https://mirror.example/", Disabled: true, IsPreset: true);
        Assert.True(await catalog.SaveBuiltInSourceAsync(id, options));
        await catalog.SetBuiltInHiddenAsync(id, true);
        var hidden = Assert.Single(await catalog.GetSourceCardsAsync(), card => card.BuiltIn?.Id == id);
        Assert.True(hidden.BuiltIn!.Hidden);
        Assert.False(hidden.Enabled);
        await catalog.SetBuiltInHiddenAsync(id, false);
        var restored = Assert.Single(await catalog.GetSourceCardsAsync(), card => card.BuiltIn?.Id == id);
        Assert.False(restored.BuiltIn!.Hidden);
        Assert.False(restored.Enabled);
        Assert.True(restored.Source.IsPreset);
        Assert.Equal("mirror.example", restored.Source.WebsiteOrigin!.Host);
    }
}
