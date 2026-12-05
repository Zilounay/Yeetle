using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.Application.Diagnostics;
using Yeetle.Application.Library;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Library;
using Yeetle.Domain.Tagging;

namespace Yeetle.App.ViewModels;

// One bar of the weeks card: its height in pixels and its tooltip.
public sealed record WeekBar(double Height, string Tip);

// The home dashboard's four cards under "Ready to review" (#96, decided in #63). Read in the background,
// with placeholders until then (#78); the cards' clicks go to the main window.
public sealed partial class HomeViewModel(HomeDashboard dashboard, ILog log) : ViewModelBase
{
    // The tallest bar of the weeks card, in pixels.
    private const double BarHeight = 64;
    private const string DateFormat = "d MMM";
    private const string Separator = " · ";

    private HomeView? _view;

    // Several refreshes can run at once (a commit also changes the library): only the last one shows.
    private int _refresh;

    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    private string _readyDetail = string.Empty;

    [ObservableProperty]
    private LastSessionFigures? _lastSession;

    [ObservableProperty]
    private string _lastSessionDate = string.Empty;

    [ObservableProperty]
    private string _lastSessionCounts = string.Empty;

    [ObservableProperty]
    private string _lastSessionFiles = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<KeptClip> _recentlyKept = [];

    [ObservableProperty]
    private IReadOnlyList<WeekBar> _weeks = [];

    [ObservableProperty]
    private string _thisWeek = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<TagCount> _topTags = [];

    public bool HasLastSession => IsLoaded && LastSession is not null;
    public bool HasRecentlyKept => IsLoaded && RecentlyKept.Count > 0;
    public bool HasWeeks => IsLoaded && Weeks.Count > 0;
    public bool HasTopTags => IsLoaded && TopTags.Count > 0;

    // Empty states (#96): one line instead of zeros, once the numbers are in.
    public bool NoLastSession => IsLoaded && LastSession is null;
    public bool NoRecentlyKept => IsLoaded && RecentlyKept.Count == 0;
    public bool NoWeeks => IsLoaded && Weeks.Count == 0;
    public bool NoTopTags => IsLoaded && TopTags.Count == 0;

    public int LastSessionTotal => LastSession is { } last ? last.Kept + last.Yeeted + last.Skipped : 0;

    public event EventHandler<ClipId>? OpenClipRequested;
    public event EventHandler<long>? ShowSessionRequested;
    public event EventHandler<TagId>? ShowTagRequested;
    public event EventHandler? ShowExplorerRequested;

    // After a scan, a commit, a wipe or a change in the library. The cards on screen stay until the new
    // numbers arrive.
    public async Task RefreshAsync()
    {
        var refresh = ++_refresh;
        try
        {
            var view = await dashboard.LoadAsync();
            if (refresh != _refresh)
                return;
            _view = view;
            Show();
        }
        catch (Exception e)
        {
            // The cards are extras: they stay as they were (or empty) rather than pulsing forever.
            log.Error("The home dashboard could not be read.", e);
            ShowLoaded();
        }
    }

    public void Relocalize() => Show();

    private void Show()
    {
        if (_view is not { } view)
            return;
        var ready = view.Ready;
        ReadyDetail = ready.Clips == 0 || ready.Oldest is not { } oldest
            ? string.Empty
            : string.Format(Strings.HomeReadyDetail, ready.Folders, oldest.ToString(DateFormat, CultureInfo.CurrentCulture),
                Duration(view.ReviewTime), view.Speed.ToString(CultureInfo.CurrentCulture));
        LastSession = view.LastSession;
        if (view.LastSession is { } last)
        {
            LastSessionDate = last.EndedAt.ToString("D", CultureInfo.CurrentCulture);
            LastSessionCounts = string.Join(Separator, string.Format(Strings.CountKept, last.Kept),
                string.Format(Strings.CountYeeted, last.Yeeted), string.Format(Strings.CountSkipped, last.Skipped));
            LastSessionFiles = last.Deleted + last.Renamed == 0
                ? string.Empty
                : string.Format(Strings.HomeLastSessionFiles, last.Deleted, last.Renamed);
        }
        RecentlyKept = view.RecentlyKept;
        var most = Math.Max(1, view.Weeks.Max(w => w.Clips));
        Weeks = view.Weeks.Sum(w => w.Clips) == 0
            ? []
            : view.Weeks.Select(w => new WeekBar(Math.Max(1, BarHeight * w.Clips / most),
                string.Format(Strings.HomeWeekTip, w.Monday.ToString(DateFormat, CultureInfo.CurrentCulture), w.Clips))).ToList();
        ThisWeek = string.Format(Strings.HomeThisWeek, view.Weeks[^1].Clips);
        TopTags = view.TopTags;
        ShowLoaded();
    }

    private void ShowLoaded()
    {
        IsLoaded = true;
        OnPropertyChanged(nameof(HasLastSession));
        OnPropertyChanged(nameof(HasRecentlyKept));
        OnPropertyChanged(nameof(HasWeeks));
        OnPropertyChanged(nameof(HasTopTags));
        OnPropertyChanged(nameof(NoLastSession));
        OnPropertyChanged(nameof(NoRecentlyKept));
        OnPropertyChanged(nameof(NoWeeks));
        OnPropertyChanged(nameof(NoTopTags));
        OnPropertyChanged(nameof(LastSessionTotal));
    }

    private static string Duration(TimeSpan time) => time.TotalHours >= 1
        ? string.Format(Strings.StatsHoursFormat, (int)time.TotalHours, time.Minutes)
        : string.Format(Strings.StatsMinutesFormat, Math.Max(1, (int)Math.Ceiling(time.TotalMinutes)));

    [RelayCommand]
    private void OpenClip(KeptClip clip) => OpenClipRequested?.Invoke(this, clip.Id);

    [RelayCommand]
    private void ShowLastSession()
    {
        if (LastSession is { } last)
            ShowSessionRequested?.Invoke(this, last.Id);
    }

    [RelayCommand]
    private void ShowTag(TagCount tag) => ShowTagRequested?.Invoke(this, tag.Tag);

    [RelayCommand]
    private void ShowExplorer() => ShowExplorerRequested?.Invoke(this, EventArgs.Empty);
}
