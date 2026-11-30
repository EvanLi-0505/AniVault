using System;
using System.Threading.Tasks;
using System.Windows;
using AniVault.ViewModels;
using AniVault.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AniVault.Services;

/// <summary>
/// Opens the rating questionnaire. Lives in the composition root so ViewModels can
/// launch it without referencing a View type.
/// </summary>
public interface IRatingCalculatorService
{
    /// <summary>Returns the score the user chose to assign, or null if they cancelled.</summary>
    Task<double?> RunAsync(string title);
}

public sealed class RatingCalculatorService : IRatingCalculatorService
{
    private readonly IServiceProvider _services;
    private RatingCalculatorWindow? _window;

    public RatingCalculatorService(IServiceProvider services)
    {
        _services = services;
    }

    public Task<double?> RunAsync(string title)
    {
        if (_window is not null)
        {
            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }

            _window.Activate();
            return Task.FromResult<double?>(null);
        }

        var viewModel = _services.GetRequiredService<RatingCalculatorViewModel>();
        var window = new RatingCalculatorWindow
        {
            DataContext = viewModel,
            Owner = Application.Current.MainWindow,
            Tag = title,
        };

        var completion = new TaskCompletionSource<double?>(TaskCreationOptions.RunContinuationsAsynchronously);
        double? assigned = null;
        viewModel.Assigned += score =>
        {
            assigned = score;
            window.Close();
        };
        viewModel.Cancelled += window.Close;
        window.Closed += (_, _) =>
        {
            _window = null;
            completion.SetResult(assigned);
        };

        window.Show();
        _window = window;
        return completion.Task;
    }
}
