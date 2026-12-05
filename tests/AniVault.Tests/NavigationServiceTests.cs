using System.Threading.Tasks;
using AniVault.Services;
using AniVault.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AniVault.Tests;

public class NavigationServiceTests
{
    [Fact]
    public async Task Refresh_Reuses_The_Current_Page_And_Coalesces_Overlapping_Loads()
    {
        var page = new CountingPage();
        using var services = new ServiceCollection().AddSingleton(page).BuildServiceProvider();
        var navigation = new NavigationService(services, NullLogger<NavigationService>.Instance);
        var navigations = 0;
        navigation.CurrentViewModelChanged += () => navigations++;
        navigation.NavigateTo<CountingPage>();
        Assert.Equal(1, page.LoadCount);
        page.Pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = navigation.RefreshCurrentAsync();
        await navigation.RefreshCurrentAsync();
        Assert.Equal(2, page.LoadCount);
        Assert.Same(page, navigation.CurrentViewModel);
        Assert.Equal(1, navigations);
        page.Pending.SetResult();
        await refresh;
    }

    private sealed class CountingPage : ViewModelBase
    {
        public int LoadCount { get; private set; }
        public TaskCompletionSource? Pending { get; set; }

        public override Task LoadAsync()
        {
            LoadCount++;
            return Pending?.Task ?? Task.CompletedTask;
        }
    }
}
