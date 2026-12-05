using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using AniVault.Metadata;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

public sealed record AnimeScheduleRow(
    string Title, string? OriginalTitle, string Time, bool IsProjected, int? BangumiId)
{
    public bool HasSubject => BangumiId is > 0;
}

public sealed record AnimeScheduleDay(string Label, IReadOnlyList<AnimeScheduleRow> Rows);

public sealed partial class AnimeScheduleViewModel(
    IAnimeScheduleService schedule, INavigationService navigation, ILocalizationService loc,
    ILogger<AnimeScheduleViewModel> logger) : ViewModelBase
{
    private const int MaxWeekOffset = 5;
    private AnimeScheduleSnapshot? _snapshot;
    private int _weekOffset;

    [ObservableProperty] private bool _isPremiereView;
    [ObservableProperty] private string _periodLabel = string.Empty;
    [ObservableProperty] private string _snapshotLabel = string.Empty;
    [ObservableProperty] private string _notice = string.Empty;
    [ObservableProperty] private IReadOnlyList<AnimeScheduleDay> _days = [];

    public bool HasNoEntries => Days.Count == 0 && !IsBusy;
    public string EmptyMessage => loc.Text(IsPremiereView ? "Schedule.EmptyPremieres" : "Schedule.EmptyWeek");
    public string TimeZoneLabel => loc.Format("Schedule.TimeZone", TimeZoneInfo.Local.DisplayName);

    public override async Task LoadAsync()
    {
        SetLoading(true);
        try
        {
            _snapshot = await schedule.ReadLocalAsync();
            ApplyView();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            logger.LogWarning(error, "Unable to load the anime schedule.");
            Notice = loc.Text("Schedule.OfflineError");
        }
        finally
        {
            SetLoading(false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        SetLoading(true);
        Notice = string.Empty;
        try
        {
            var snapshot = await schedule.RefreshAsync(cancellationToken);
            if (snapshot is null)
            {
                Notice = loc.Text("Schedule.OnlineDisabled");
                return;
            }
            _snapshot = snapshot;
            ApplyView();
            Notice = loc.Text("Schedule.Refreshed");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is MetadataProviderException or HttpRequestException or IOException
                                      or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(error, "Unable to refresh the anime schedule.");
            Notice = error.InnerException is ProviderAccessException pause
                ? loc.Format("Schedule.RetryAfter", pause.RetryAt.LocalDateTime)
                : loc.Text("Schedule.RefreshError");
        }
        finally
        {
            SetLoading(false);
        }
    }

    [RelayCommand]
    private void ShowWeek() => IsPremiereView = false;

    [RelayCommand]
    private void ShowPremieres() => IsPremiereView = true;

    [RelayCommand(CanExecute = nameof(CanGoToPreviousWeek))]
    private void PreviousWeek() => SetWeek(_weekOffset - 1);

    [RelayCommand(CanExecute = nameof(CanGoToNextWeek))]
    private void NextWeek() => SetWeek(_weekOffset + 1);

    [RelayCommand]
    private void ThisWeek() => SetWeek(0);

    [RelayCommand]
    private void GoBack() => navigation.GoBack();

    [RelayCommand]
    private void OpenSubject(int? id)
    {
        if (id is > 0)
        {
            OpenAddress(FormattableString.Invariant($"https://bgm.tv/subject/{id}"));
        }
    }

    [RelayCommand]
    private void OpenSource() => OpenAddress("https://github.com/bangumi-data/bangumi-data");

    private void OpenAddress(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(error, "Unable to open the schedule reference.");
            Notice = loc.Text("Schedule.OpenError");
        }
    }

    private bool CanGoToPreviousWeek() => _weekOffset > 0;
    private bool CanGoToNextWeek() => _weekOffset < MaxWeekOffset;
    private bool CanRefresh() => !IsBusy;

    private void SetWeek(int offset)
    {
        _weekOffset = offset;
        PreviousWeekCommand.NotifyCanExecuteChanged();
        NextWeekCommand.NotifyCanExecuteChanged();
        ApplyView();
    }

    partial void OnIsPremiereViewChanged(bool value)
    {
        OnPropertyChanged(nameof(EmptyMessage));
        ApplyView();
    }

    partial void OnDaysChanged(IReadOnlyList<AnimeScheduleDay> value) => OnPropertyChanged(nameof(HasNoEntries));

    private void SetLoading(bool value)
    {
        IsBusy = value;
        RefreshCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasNoEntries));
    }

    private void ApplyView()
    {
        if (_snapshot is not { } snapshot)
        {
            return;
        }

        var zone = TimeZoneInfo.Local;
        var languageCulture = CultureInfo.GetCultureInfo(loc.Current == AppLanguage.Chinese ? "zh-Hans" : "en-US");
        var today = AnimeSchedule.LocalDate(DateTimeOffset.UtcNow, zone);
        var week = AnimeSchedule.MondayOf(today).AddDays(7 * _weekOffset);
        PeriodLabel = IsPremiereView
            ? loc.Format("Schedule.DateRange", today, today.AddDays(89))
            : loc.Format("Schedule.DateRange", week, week.AddDays(6));
        SnapshotLabel = loc.Format("Schedule.SnapshotDate", snapshot.RetrievedAt.ToLocalTime());
        Days = (IsPremiereView ? AnimeSchedule.Premieres(snapshot, today, zone) : AnimeSchedule.ForWeek(snapshot, week, zone))
            .OrderBy(entry => entry.Date)
            .ThenBy(entry => entry.Time ?? TimeOnly.MaxValue)
            .ThenBy(entry => entry.Title.OriginalTitle, StringComparer.CurrentCulture)
            .GroupBy(entry => entry.Date)
            .Select(group => new AnimeScheduleDay(string.Format(languageCulture, loc.Text("Schedule.DayHeading"), group.Key),
                group.Select(ToRow).ToArray()))
            .ToArray();
    }

    private AnimeScheduleRow ToRow(AnimeScheduleEntry entry)
    {
        var original = entry.Title.OriginalTitle;
        var title = (loc.Current == AppLanguage.Chinese ? entry.Title.ChineseTitle : entry.Title.EnglishTitle) ?? original;
        return new(title, title == original ? null : original,
            entry.Time?.ToString("HH:mm", CultureInfo.CurrentCulture) ?? loc.Text("Schedule.TimeUnknown"),
            entry.IsProjected, entry.Title.BangumiId);
    }
}
