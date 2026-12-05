using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace AniVault.ViewModels;

public sealed partial class MediaReviewViewModel(IMediaReviewService reviews, IDialogService dialogs, ILocalizationService loc)
    : ObservableObject
{
    private MediaReview _review = null!;
    private string _savedText = string.Empty;

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private bool _showPreview = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private bool _isBusy;

    public bool HasChanges => Text != _savedText;
    public bool CanEdit => !IsBusy;
    private bool CanSave => CanEdit && HasChanges;

    public void Initialize(MediaReview review)
    {
        _review = review;
        Title = review.Title;
        _savedText = review.Text ?? string.Empty;
        Text = _savedText;
    }

    partial void OnTextChanged(string value)
    {
        Message = string.Empty;
        SaveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => TrySaveAsync();

    public async Task<bool> TrySaveAsync()
    {
        if (!CanSave)
        {
            return !HasChanges;
        }

        IsBusy = true;
        try
        {
            var text = Text;
            if (!await reviews.SaveAsync(_review.MediaId, text))
            {
                Message = loc.Text("Detail.NotFound");
                return false;
            }

            _savedText = text;
            Message = loc.Text("Review.Saved");
            return true;
        }
        catch (SqliteException)
        {
            Message = loc.Text("Review.SaveFailed");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public DialogChoice AskBeforeClosing() => dialogs.AskThreeWay(loc.Text("Review.Unsaved"),
        loc.Text("Review.Title"), loc.Text("Common.Save"), loc.Text("Review.Discard"));

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task ImportAsync()
    {
        var filter = loc.Text("Review.TextFiles") + "|*.txt;*.md;*.markdown";
        var path = dialogs.PickFile(loc.Text("Review.Import"), filter);
        if (path is null || (Text.Length > 0 && !dialogs.Confirm(loc.Text("Review.ReplaceDraft"), loc.Text("Review.Title"))))
        {
            return;
        }

        IsBusy = true;
        try
        {
            Text = await reviews.ImportAsync(path);
            Message = loc.Text("Review.Imported");
        }
        catch (DecoderFallbackException)
        {
            Message = loc.Text("Review.ImportEncoding");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = loc.Text("Review.ImportFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task ExportAsync()
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(Title.Select(character => invalid.Contains(character) ? '_' : character)).Trim(' ', '.');
        var filter = loc.Text("Review.MarkdownFile") + "|*.md|" + loc.Text("Review.PlainTextFile") + "|*.txt";
        var path = dialogs.PickSaveFile(loc.Text("Review.Export"), filter, loc.Format("Review.DefaultFile", name));
        if (path is null)
        {
            return;
        }

        if (Path.GetExtension(path).ToLowerInvariant() is not (".txt" or ".md"))
        {
            Message = loc.Text("Review.ExportFormat");
            return;
        }

        IsBusy = true;
        try
        {
            var current = await reviews.GetAsync(_review.MediaId);
            if (current is null)
            {
                Message = loc.Text("Detail.NotFound");
                return;
            }

            await reviews.ExportAsync(path, current with { Text = Text });
            Message = loc.Text("Review.Exported");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EncoderFallbackException or SqliteException)
        {
            Message = loc.Text("Review.ExportFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
