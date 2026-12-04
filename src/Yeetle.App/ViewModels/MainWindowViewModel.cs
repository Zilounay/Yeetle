using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Input;
using Yeetle.App.Services;
using Yeetle.Application.Files;
using Yeetle.Application.Library;
using Yeetle.Application.Onboarding;
using Yeetle.Application.Settings;
using Yeetle.Application.Statistics;
using Yeetle.Application.Updates;

namespace Yeetle.App.ViewModels;

public enum Page
{
    Session,
    Explorer,
    // A clip opened from the Explorer.
    Editor,
}

public sealed partial class MainWindowViewModel : ViewModelBase, IHotkeyTarget
{
    private readonly ScanScheduler _scans;
    private readonly IDialogs _dialogs;
    private readonly FileOperations _files;
    private readonly ClipDurations _durations;
    private readonly UpdateChecker _updates;
    private readonly LoadedSettings _settings;
    private readonly SettingsService _settingsService;
    // The update found at startup is still to be asked about (spec §12).
    private bool _updateToAsk;
    // The last scan's report, so its summary can be written again in another language.
    private ScanReport? _lastScan;
    // First-scan questions, asked one at a time (spec §4). A folder is in _queued from the moment
    // a scan reports it until its question closes, so a second scan does not ask again meanwhile.
    private readonly Queue<PendingFirstScan> _questions = new();
    private readonly HashSet<long> _queued = [];
    // Folders already answered: a scan report from before the answer may still list them.
    private readonly HashSet<long> _answered = [];
    private bool _isAsking;
    private readonly Func<SetupViewModel> _createSetup;
    private readonly UsageStatistics _statistics;
    private readonly IYeetleServer _server;

    // The first-start slideshow (#107), laid over the whole screen while it runs; null otherwise.
    [ObservableProperty]
    private SetupViewModel? _setup;

    private readonly SourceFolders _folders;

    // How often the Live badge looks at OBS: reading its log takes a few milliseconds.
    private static readonly TimeSpan LiveCheckInterval = TimeSpan.FromSeconds(5);
    private readonly ILiveCheck _live;
    private readonly DispatcherTimer _liveTimer;
    private bool _checkingLive;
    private bool _wasCapturing;
    private readonly IObsActivity _activity;
    private readonly IFolderWatcher _watcher;
    private readonly DispatcherTimer _gamesTimer;

    // Clips are waiting after OBS stopped (#125): the window offers to review them, once per evening.
    public event EventHandler<int>? ReviewReady;

    private async Task OfferReviewAsync()
    {
        await Session.RefreshHomeAsync();
        if (!Session.IsActive && Session.NewCount > 0)
            ReviewReady?.Invoke(this, Session.NewCount);
    }

    // Watches the source folders, so clips come in while Yeetle sits in the background (#125).
    private async Task WatchFoldersAsync() =>
        _watcher.Watch(await _folders.ListAsync(), _settings.Values.Library.VideoExtensions);

    // The user is live streaming (#141): the badge shows, and scanning waits unless allowed.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveText), nameof(LiveTip))]
    private bool _isLive;

    public string LiveText => _settings.Values.Library.ScanWhileLive ? Resources.Strings.LiveScanning : Resources.Strings.LiveScanPaused;

    public string LiveTip => _settings.Values.Library.ScanWhileLive ? Resources.Strings.LiveScanningTip : Resources.Strings.LiveScanPausedTip;

    private async Task CheckLiveAsync()
    {
        if (_checkingLive)
            return;
        _checkingLive = true;
        try
        {
            var (live, capturing) = await Task.Run(() => (_live.IsLive(), _activity.IsCapturing()));
            var ended = IsLive && !live;
            var stopped = _wasCapturing && !capturing;
            IsLive = live;
            _wasCapturing = capturing;
            // The stream is over: what came in meanwhile is scanned now.
            if (ended || stopped)
                await _scans.RequestAsync(ScanTrigger.Rescan);
            // OBS stopped streaming, recording or its replay buffer (#126): the evening's clips are in.
            if (stopped)
                await OfferReviewAsync();
        }
        finally
        {
            _checkingLive = false;
        }
    }

    // What the last scan found, e.g. files still recording.
    [ObservableProperty]
    private string _scanSummary = string.Empty;

    // What each page does with the hotkey actions of the settings file.
    private readonly Dictionary<string, ICommand> _sessionActions;
    private readonly Dictionary<string, ICommand> _editorActions;
    private readonly Dictionary<string, ICommand> _explorerActions;

    public MainWindowViewModel(PlayerViewModel player, SessionViewModel session, ExplorerViewModel explorer,
        EditorViewModel editor, ScanScheduler scans, IDialogs dialogs, LoadedSettings settings, FileOperations files,
        ClipDurations durations, ClipLibrary library, UpdateChecker updates, SettingsService settingsService, LibraryLinks links,
        SourceFolders folders, ILiveCheck live, IObsActivity activity, IFolderWatcher watcher, GameActivity games,
        Func<SetupViewModel> createSetup, UsageStatistics statistics, IYeetleServer server)
    {
        _statistics = statistics;
        _server = server;
        files.Done += (_, kind) =>
        {
            if (kind == FileOperationKind.Delete)
                statistics.Count(UsageNames.FilesDeleted);
            else if (kind == FileOperationKind.Rename)
                statistics.Count(UsageNames.FilesRenamed);
        };
        _createSetup = createSetup;
        // Which games run, noted every half minute off the UI thread, for pre-tagging (#127).
        _ = Task.Run(games.Tidy);
        _gamesTimer = new DispatcherTimer { Interval = GameActivity.Interval };
        _gamesTimer.Tick += (_, _) => _ = Task.Run(games.Sample);
        _gamesTimer.Start();
        _activity = activity;
        _watcher = watcher;
        // New videos in a source folder: a scan, once things are quiet (#125).
        watcher.NewFiles += (_, _) => Dispatcher.UIThread.Post(() => _ = scans.RequestAsync(ScanTrigger.Rescan));
        _folders = folders;
        _live = live;
        // Whether the user is live streaming, looked at every few seconds off the UI thread (#141).
        _liveTimer = new DispatcherTimer { Interval = LiveCheckInterval };
        _liveTimer.Tick += (_, _) => _ = CheckLiveAsync();
        _liveTimer.Start();
        _files = files;
        _durations = durations;
        _settings = settings;
        _updates = updates;
        _settingsService = settingsService;
        Player = player;
        Session = session;
        Explorer = explorer;
        Editor = editor;
        _scans = scans;
        _dialogs = dialogs;
        _sessionActions = new Dictionary<string, ICommand>(player.Actions.Concat(session.Actions))
        {
            [HotkeyActions.Rescan] = RescanCommand,
            [HotkeyActions.TheatreMode] = ToggleTheatreCommand,
            [HotkeyActions.Settings] = OpenSettingsCommand,
        };
        _editorActions = new Dictionary<string, ICommand>(player.Actions.Concat(editor.Actions))
        {
            [HotkeyActions.Rescan] = RescanCommand,
            [HotkeyActions.TheatreMode] = ToggleTheatreCommand,
            [HotkeyActions.Settings] = OpenSettingsCommand,
        };
        // In the list, the Keep and Yeet keys (Enter, Del) open and delete, as in Windows Explorer.
        _explorerActions = new Dictionary<string, ICommand>
        {
            [HotkeyActions.Keep] = explorer.OpenCommand,
            [HotkeyActions.Yeet] = explorer.DeleteCommand,
            [HotkeyActions.MarkerWindow] = explorer.ShowMarkersCommand,
            [HotkeyActions.Rescan] = RescanCommand,
            [HotkeyActions.Settings] = OpenSettingsCommand,
        };
        _knownActions = _sessionActions.Keys.Concat(_editorActions.Keys).Concat(_explorerActions.Keys).ToHashSet();
        _hotkeys = new HotkeyMap(settings.Values.Hotkeys, _knownActions);
        // Keys changed in Settings work at once (#20).
        settingsService.Changed += (_, _) =>
        {
            Hotkeys = new HotkeyMap(settings.Values.Hotkeys, _knownActions);
            OnPropertyChanged(nameof(LiveText));
            OnPropertyChanged(nameof(LiveTip));
        };
        var problems = _hotkeys.Problems.Prepend(settings.Problem).OfType<string>().ToList();
        if (problems.Count > 0)
            player.ShowSettingsProblem(settings.Location, problems);
        _scans.Scanned += (_, report) => Dispatcher.UIThread.Post(() => _ = OnScannedAsync(report));
        _durations.Updated += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshExplorerAsync());
        player.PropertyChanged += (_, _) => OnPropertyChanged(nameof(HasInfo));
        session.PropertyChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(HasInfo));
            OnLayoutChanged();
            if (e.PropertyName is nameof(SessionViewModel.IsActive) or nameof(SessionViewModel.NewCount))
            {
                links.CanFindClips = !Session.IsActive;
                OnPropertyChanged(nameof(SessionTabText));
                OnPropertyChanged(nameof(ShowsUpdate));
                ShowExplorerCommand.NotifyCanExecuteChanged();
                // An update found during a session is asked about once it ends.
                if (!Session.IsActive)
                    _ = AskUpdateAsync();
            }
        };
        editor.PropertyChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(HasInfo));
            if (e.PropertyName is nameof(EditorViewModel.IsOpen) or nameof(EditorViewModel.IsFilePresent))
                OnLayoutChanged();
        };
        // Decisions changed or wiped in the Explorer change how many clips wait for a session.
        library.Changed += (_, _) => _ = Session.RefreshHomeAsync();
        explorer.OpenRequested += (_, clip) => _ = OpenClipAsync(clip);
        editor.Closed += (_, _) => _ = ShowExplorerAsync();
        // A paused or ended session goes back to the library (#69 review).
        session.Left += (_, _) => _ = LeaveSessionAsync();
        // "Find clips with this tag" in the Tag Manager (#69 review).
        links.FindClipsRequested += (_, tag) => _ = FindClipsAsync(tag);
        // The home dashboard's cards (#96).
        session.Home.OpenClipRequested += (_, clip) => _ = OpenClipAsync(clip);
        session.Home.ShowTagRequested += (_, tag) => _ = FindClipsAsync(tag);
        session.Home.ShowExplorerRequested += (_, _) => _ = ShowExplorerAsync();
        session.Home.ShowSessionRequested += (_, past) => _ = ShowPastSessionAsync(past);
        _isTheatre = settings.Values.Player.TheatreMode;
        Resources.Loc.Instance.Changed += (_, _) => Relocalize();
    }

    // After a language switch (#20): every page makes its texts again.
    private void Relocalize()
    {
        if (_lastScan is { } report)
            ScanSummary = ScanNotice.Describe(report);
        Player.Relocalize();
        OnPropertyChanged(nameof(LiveText));
        OnPropertyChanged(nameof(LiveTip));
        Session.Relocalize();
        Explorer.Relocalize();
        Editor.Relocalize();
        OnPropertyChanged(string.Empty);
    }

    // Whether the info block over the video has anything to show.
    public bool HasInfo => Session.IsActive || IsEditorPage || Player.Message.Length > 0 || Session.Notice.Length > 0
                           || ScanSummary.Length > 0;

    partial void OnScanSummaryChanged(string value)
    {
        OnPropertyChanged(nameof(HasInfo));
        OnPropertyChanged(nameof(ShowScanSummary));
    }

    // Theatre mode (spec §7): the video takes the window; tags, markers and the strip step aside.
    [ObservableProperty]
    private bool _isTheatre;

    partial void OnIsTheatreChanged(bool value) => OnLayoutChanged();

    // The session screen (home or review), the Explorer list, or a clip opened from it.
    [ObservableProperty]
    private Page _currentPage = Page.Session;

    partial void OnCurrentPageChanged(Page value) => OnLayoutChanged();

    public bool IsSessionPage => CurrentPage == Page.Session;

    public bool IsExplorerPage => CurrentPage == Page.Explorer;

    public bool IsEditorPage => CurrentPage == Page.Editor;

    // The video area: on every page but the list. It must be in the layout from the start, or its
    // native windows are never created and VLC opens a window of its own.
    public bool ShowPlayer => !IsExplorerPage;

    // On the home page the video area is collapsed to nothing, which hides its native windows, and a
    // page of its own shows instead of a black video area with a message over it (#62).
    public bool CollapsePlayer => ShowHome;

    // Tags and markers only for a clip that can play (#79).
    // Theatre mode keeps the clip's tags in sight over the video, with the full panel a hover away (#95).
    public bool ShowTheatreTags => IsTheatre && ShowControls;

    public bool ShowSidePanels => !IsTheatre && ShowControls;

    // The clip strip is hidden for now: it added little (#62). Its code stays for a later return.
    public bool ShowStrip => false;

    public bool ShowHome => IsSessionPage && Session.IsHome;

    public bool ShowSessionNotice => IsSessionPage && Session.Notice.Length > 0;

    public bool ShowScanSummary => ScanSummary.Length > 0;

    // The window over the video: while a session runs or a clip is open.
    public bool ShowOverlay => IsEditorOpen || (IsSessionPage && Session.IsActive);

    // The playback and decision controls: not for a clip whose file is not on disk (#79), which
    // only shows why and Back to library.
    public bool ShowControls => (IsEditorOpen && Editor.IsFilePresent) || (IsSessionPage && Session.IsActive);

    // The editor page shows at once; its clip follows a moment later (#78).
    private bool IsEditorOpen => IsEditorPage && Editor.IsOpen;

    // The Tags and Markers panels follow the session or the opened clip.
    public TagPanelViewModel SideTags => IsEditorPage ? Editor.Tags : Session.Tags;

    public MarkersPanelViewModel SideMarkers => IsEditorPage ? Editor.Markers : Session.Markers;

    public string SessionTabText => Session.NewCount > 0 && !Session.IsActive
        ? string.Format(Resources.Strings.TabSessionNew, Session.NewCount)
        : Resources.Strings.TabSession;

    public PlayerViewModel Player { get; }

    public SessionViewModel Session { get; }

    public ExplorerViewModel Explorer { get; }

    public EditorViewModel Editor { get; }

    [ObservableProperty]
    private HotkeyMap _hotkeys;

    private readonly HashSet<string> _knownActions;

    // Actions from the settings file first, as the current page understands them, then the tag
    // hotkeys of a running session or an opened clip.
    public ICommand? FindCommand(KeyPress press)
    {
        // Nothing behind the slideshow answers to keys.
        if (Setup is not null)
            return null;
        var actions = CurrentPage switch
        {
            Page.Explorer => _explorerActions,
            Page.Editor => _editorActions,
            _ => _sessionActions,
        };
        if (Hotkeys.Find(press) is { } action && actions.TryGetValue(action, out var command))
            return command;
        return CurrentPage switch
        {
            Page.Session => Session.Tags.FindTagCommand(press),
            Page.Editor => Editor.Tags.FindTagCommand(press),
            _ => null,
        };
    }

    // File operations cut short by a crash are checked first (spec §9), then a scan runs (spec §4),
    // then the home page shows, with a paused session if there is one (spec §5). The update check runs alongside and
    // never delays any of it (spec §12).
    public async Task StartAsync()
    {
        if (_settings.Values.General.CheckForUpdatesAtStartup)
            _ = CheckForUpdateAsync();
        await _files.RecoverInterruptedAsync();
        if (Setup is { } setup)
        {
            await Session.RefreshHomeAsync();
            await setup.LoadAsync();
            return;
        }
        await _scans.RequestAsync(ScanTrigger.Startup);
        await Session.RefreshHomeAsync();
        await AskStatisticsAsync();
        await AskSupportAsync();
    }

    private async Task LeaveSessionAsync()
    {
        await ShowExplorerPageAsync();
        await AskSupportAsync();
    }

    // Once, when statistics can be sent and the setup did not say it already (#21). Closed without an
    // answer, nothing is sent and the next start asks again.
    private async Task AskStatisticsAsync()
    {
        var values = _settings.Values.Statistics;
        if (!_server.IsSetUp || values.NoticeShown || !values.Send || !CanAskNow)
            return;
        _isAsking = true;
        bool? answer;
        try
        {
            answer = await _dialogs.ChooseAsync(Resources.Strings.StatsNoticeTitle,
                Resources.Strings.StatsNoticeQuestion + Environment.NewLine + Environment.NewLine + Resources.Strings.StatsNoticeLater,
                [(Resources.Strings.StatsNoticeOk, true), (Resources.Strings.StatsNoticeOff, false)]);
        }
        finally
        {
            _isAsking = false;
        }
        if (answer is not { } send)
            return;
        await _statistics.SetSendingAsync(send);
        await _statistics.UploadAsync();
    }

    // At start or after a session, never during one (#21, SupportPrompt).
    private async Task AskSupportAsync()
    {
        if (await _statistics.FindSupportAskAsync() is not { } ask || !CanAskNow)
            return;
        _isAsking = true;
        try
        {
            await _statistics.SupportAskedAsync();
            await _dialogs.ShowSupportAsync(ask.Reason == SupportReason.Clips
                ? string.Format(Resources.Strings.SupportClips, ask.Clips)
                : Resources.Strings.SupportDays, name => _statistics.Count(name));
        }
        finally
        {
            _isAsking = false;
        }
        await AskQueuedAsync();
    }

    // One question at a time, over a window the user sees.
    private bool CanAskNow => !_isAsking && Setup is null && !Session.IsActive && _dialogs.IsMainWindowShown;

    // Before the window opens, so a first start never shows the main screen first.
    public async Task PrepareAsync()
    {
        if (!await NeedsSetupAsync())
            return;
        var setup = _createSetup();
        setup.Finished += (_, _) => _ = LeaveSetupAsync();
        Setup = setup;
    }

    // The main screen shows at once; the scan fills it in (and asks its usual first-scan question).
    private async Task LeaveSetupAsync()
    {
        Setup = null;
        await Session.RefreshHomeAsync();
        await _scans.RequestAsync(ScanTrigger.Rescan);
        await Session.RefreshHomeAsync();
        await AskUpdateAsync();
    }

    // The setup runs at the very first start, and again until finished (#107). A library that had
    // folders before the setup existed never sees it.
    private async Task<bool> NeedsSetupAsync()
    {
        if (!OnboardingSwitch.Setup)
            return false;
        var onboarding = _settings.Values.Onboarding;
        if (onboarding.SetupDone)
            return false;
        if (onboarding.SetupStep > 0 || (await _folders.ListAsync()).Count == 0)
            return true;
        await _settingsService.ChangeAsync(s => s.Onboarding.SetupDone = true);
        return false;
    }

    public void OnActivated() => _ = _scans.RequestAsync(ScanTrigger.Focus);

    // False keeps the window open.
    public Task<bool> ConfirmCloseAsync() => Session.ConfirmCloseAsync();

    // Called when the window is about to close, while its video windows still exist.
    public void OnClosing() => Player.Stop();

    // One-click updates (spec §12): the top bar offers the version found at startup.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(ShowsUpdate), nameof(UpdateText), nameof(UpdateTip))]
    private AvailableUpdate? _update;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateText))]
    [NotifyCanExecuteChangedFor(nameof(InstallUpdateCommand))]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateText))]
    private int _updateProgress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateText), nameof(UpdateTip))]
    private bool _updateFailed;

    public bool HasUpdate => Update is not null;

    // Updates never arrive during a session: the top bar offers one only outside them.
    public bool ShowsUpdate => HasUpdate && !Session.IsActive;

    public string UpdateText => Update is not { } update
        ? string.Empty
        : IsDownloadingUpdate
            ? string.Format(Resources.Strings.UpdateDownloading, UpdateProgress)
            : UpdateFailed
                ? Resources.Strings.UpdateFailed
                : string.Format(Resources.Strings.UpdateAvailable, update.Version);

    public string UpdateTip => Update is not { } update
        ? string.Empty
        : string.Format(UpdateFailed ? Resources.Strings.UpdateFailedTip : Resources.Strings.UpdateTip, update.Version);

    // At startup, a version found is asked about at once (spec §12): Yes updates now, Skip this
    // version never offers it again, Later leaves the top bar button until the next startup.
    private async Task CheckForUpdateAsync()
    {
        Update = await _updates.CheckAtStartupAsync(_settings.Values.General.SkippedUpdateVersion);
        _updateToAsk = Update is not null;
        await AskUpdateAsync();
    }

    // Outside sessions, and after any first-scan question, one dialog at a time.
    private async Task AskUpdateAsync()
    {
        if (!_updateToAsk || _isAsking || Setup is not null || Session.IsActive || Update is not { } update)
            return;
        _updateToAsk = false;
        _isAsking = true;
        UpdateChoice? choice;
        try
        {
            choice = await _dialogs.ChooseAsync(Resources.Strings.UpdatePromptTitle,
                string.Format(Resources.Strings.UpdatePromptMessage, update.CurrentVersion, update.Version),
                [
                    (Resources.Strings.UpdateNow, UpdateChoice.Now),
                    (Resources.Strings.UpdateSkipVersion, UpdateChoice.SkipVersion),
                    (Resources.Strings.UpdateLater, UpdateChoice.Later),
                ]);
        }
        finally
        {
            _isAsking = false;
        }
        if (choice == UpdateChoice.Now)
            await InstallUpdateAsync();
        else if (choice == UpdateChoice.SkipVersion)
        {
            Update = null;
            await _settingsService.ChangeAsync(s => s.General.SkippedUpdateVersion = update.Version);
        }
        // A first-scan question that came meanwhile.
        await AskQueuedAsync();
    }

    // Settings' Check now (#20): a version found also shows the update button.
    public async Task<UpdateCheck> CheckForUpdateNowAsync()
    {
        var check = await _updates.CheckNowAsync();
        if (check.Update is { } update)
            Update = update;
        return check;
    }

    // Offered outside sessions only; the update downloads and Yeetle restarts into it.
    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private async Task InstallUpdateAsync()
    {
        if (Update is not { } update || Session.IsActive)
            return;
        UpdateFailed = false;
        UpdateProgress = 0;
        IsDownloadingUpdate = true;
        var downloaded = await _updates.DownloadAsync(update,
            percent => Dispatcher.UIThread.Post(() => UpdateProgress = percent));
        if (downloaded)
        {
            // A session started during the download is paused first, as when closing.
            await Session.ConfirmUpdateAsync();
            // The player lets go of its files before Yeetle closes.
            Player.Stop();
            _updates.RestartIntoUpdate(update);
            return;
        }
        IsDownloadingUpdate = false;
        UpdateFailed = true;
    }

    private bool CanInstallUpdate() => !IsDownloadingUpdate;

    [RelayCommand]
    private void ToggleTheatre() => IsTheatre = !IsTheatre;

    // Every page switch shows the new page first; closing the clip and loading follow (#78).
    [RelayCommand]
    private async Task ShowSessionAsync()
    {
        var leaving = IsEditorPage ? Editor.LeaveAsync() : Task.CompletedTask;
        CurrentPage = Page.Session;
        await leaving;
        await Session.RefreshHomeAsync();
    }

    // The Explorer is unavailable while a session runs (spec §5).
    [RelayCommand(CanExecute = nameof(CanShowExplorer))]
    private Task ShowExplorerAsync() => ShowExplorerPageAsync();

    private bool CanShowExplorer() => !Session.IsActive;

    // The list on screen stays until the new one is read; a clip just closed is saved first, so the
    // list shows its last changes.
    private async Task ShowExplorerPageAsync()
    {
        CurrentPage = Page.Explorer;
        await Editor.Closing;
        await Explorer.LoadAsync();
    }

    // The library filtered on one tag, in front of the Tag Manager that asked for it.
    private async Task FindClipsAsync(Domain.Tagging.TagId tag)
    {
        if (Session.IsActive)
            return;
        var leaving = IsEditorPage ? Editor.LeaveAsync() : Task.CompletedTask;
        CurrentPage = Page.Explorer;
        _dialogs.ShowMainWindow();
        await leaving;
        await Explorer.ShowTagAsync(tag);
    }

    // A past session from the home's "Last session" card, in the Explorer's Sessions mode.
    private async Task ShowPastSessionAsync(long session)
    {
        if (Session.IsActive)
            return;
        CurrentPage = Page.Explorer;
        await Explorer.ShowSessionAsync(session);
    }

    private async Task OpenClipAsync(Domain.Clips.ClipId clip)
    {
        CurrentPage = Page.Editor;
        if (!await Editor.OpenAsync(clip))
            await ShowExplorerPageAsync();
    }

    private Task RefreshExplorerAsync() => IsExplorerPage ? Explorer.LoadAsync() : Task.CompletedTask;

    private void OnLayoutChanged()
    {
        foreach (var name in new[]
                 {
                     nameof(IsSessionPage), nameof(IsExplorerPage), nameof(IsEditorPage), nameof(ShowPlayer), nameof(CollapsePlayer),
                     nameof(ShowSidePanels), nameof(ShowStrip), nameof(ShowHome), nameof(ShowOverlay), nameof(ShowControls), nameof(ShowTheatreTags),
                     nameof(ShowSessionNotice), nameof(SideTags), nameof(SideMarkers), nameof(HasInfo),
                 })
            OnPropertyChanged(name);
        IntroTips.Instance.SetPlace(IsExplorerPage ? IntroPlace.Explorer
            : Session.IsSummaryOpen ? IntroPlace.Summary
            : IsSessionPage && Session.IsActive ? IntroPlace.Session
            : ShowHome ? IntroPlace.Home
            : IntroPlace.None);
    }

    [RelayCommand]
    private Task RescanAsync() => _scans.RequestAsync(ScanTrigger.Rescan);

    [RelayCommand]
    private Task OpenFoldersAsync() => _dialogs.ShowSourceFoldersAsync();

    [RelayCommand]
    private void OpenTagManager() => _dialogs.ShowTagManager();

    [RelayCommand]
    private void OpenSettings() => _dialogs.ShowSettings();

    private async Task OnScannedAsync(ScanReport report)
    {
        _lastScan = report;
        ScanSummary = ScanNotice.Describe(report);
        // Durations of new clips are read in the background (spec §4).
        _ = _durations.FillMissingAsync();
        _ = WatchFoldersAsync();
        foreach (var pending in report.PendingFirstScans.Where(p => !_answered.Contains(p.Folder.Id) && _queued.Add(p.Folder.Id)))
            _questions.Enqueue(pending);
        await AskQueuedAsync();
        await Session.RefreshHomeAsync();
        await RefreshExplorerAsync();
    }

    // Closing a question without answering asks again on the next scan.
    private async Task AskQueuedAsync()
    {
        // The slideshow comes first; the scan that follows it asks.
        if (_isAsking || Setup is not null)
            return;
        _isAsking = true;
        try
        {
            while (_questions.TryDequeue(out var pending))
            {
                var folderId = pending.Folder.Id;
                try
                {
                    if (await _dialogs.AskFirstScanAsync(pending) is not { } choice)
                        continue;
                    _answered.Add(folderId);
                    await _scans.CompleteFirstScanAsync(folderId, choice);
                }
                finally
                {
                    _queued.Remove(folderId);
                }
            }
        }
        finally
        {
            _isAsking = false;
        }
        await AskUpdateAsync();
    }
}

// The answers to the update question at startup (spec §12).
public enum UpdateChoice
{
    Now,
    SkipVersion,
    Later,
}
