using System;
using System.Threading.Tasks;
using System.Windows;
using AniVault.ViewModels;
using AniVault.Views;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AniVault.Services;

public interface IMediaReviewLauncher
{
    Task OpenAsync(int mediaId);
}

public sealed class MediaReviewLauncher(IServiceProvider services, IMediaReviewService reviews, IDialogService dialogs,
    ILocalizationService loc) : IMediaReviewLauncher
{
    public async Task OpenAsync(int mediaId)
    {
        MediaReview? review;
        try
        {
            review = await reviews.GetAsync(mediaId);
        }
        catch (SqliteException)
        {
            dialogs.ShowError(loc.Text("Review.LoadFailed"));
            return;
        }

        if (review is null)
        {
            dialogs.ShowError(loc.Text("Detail.NotFound"));
            return;
        }

        var viewModel = services.GetRequiredService<MediaReviewViewModel>();
        viewModel.Initialize(review);
        new MediaReviewWindow
        {
            DataContext = viewModel,
            Owner = Application.Current.MainWindow,
        }.ShowDialog();
    }
}
