using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Files;
using Yeetle.Application.Library;
using Yeetle.Application.Onboarding;
using Yeetle.Application.Playback;
using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Application.Statistics;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Sessions;

namespace Yeetle.App.ViewModels;

// The review loop (spec §5): the home state with its Start button, then one clip at a time with
// Keep / Yeet / Skip / Back / Undo, the clip strip and the counter, until the session is saved
// or discarded.
public sealed partial class SessionViewModel : ViewModelBase
{
    // The strip shows this many clips on each side of the centre one.
    private const int StripSide = 2;

    private readonly SessionService _sessions;
    private readonly ClipNavigator _navigator;
    private readonly PlayerViewModel _player;
    private readonly IDialogs _dialogs;
    private readonly TagManager _tagManager;
    private readonly FileOperations _files;
    private readonly SourceFolders _folders;
    private readonly UsageStatistics _statistics;
    private ActiveSession? _session;
    private int _stripCentre;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome))]
    [NotifyCanExecuteChangedFor(nameof(KeepCommand), nameof(YeetCommand), nameof(SkipCommand), nameof(BackCommand),
        nameof(UndoCommand), nameof(StopCommand), nameof(PauseCommand), nameof(StartCommand), nameof(GoToClipCommand))]
    private bool _isActive;

    [ObservableProperty]
    private string _homeText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(HasNewClips), nameof(ShowsReadyDetail))]
    private int _newCount;

    public bool HasNewClips => NewCount > 0;

    // The home card's line under the count (#96): only when it counts new clips, not a paused session.
    public bool ShowsReadyDetail => HasNewClips && Paused is null;

    [ObservableProperty]
    private string _counter = string.Empty;

    // The counter's bar: one segment per decision, each as long as its share of the session (#62).
    [ObservableProperty]
    private int _keptCount;

    [ObservableProperty]
    private int _yeetedCount;

    [ObservableProperty]
    private int _skippedCount;

    [ObservableProperty]
    private int _clipCount;

    [ObservableProperty]
    private string _progressTip = string.Empty;

    // The counts beside the progress bar, each in its colour (#69).
    [ObservableProperty]
    private string _keptText = string.Empty;

    [ObservableProperty]
    private string _yeetedText = string.Empty;

    [ObservableProperty]
    private string _skippedText = string.Empty;

    // One cell per clip of the session, for the timeline under the top bar (#68).
    [ObservableProperty]
    private IReadOnlyList<TimelineCell> _timeline = [];

    [ObservableProperty]
    private string _clipName = string.Empty;

    [ObservableProperty]
    private string _clipDate = string.Empty;

    [ObservableProperty]
    private string _notice = string.Empty;

    public SessionViewModel(SessionService sessions, ClipNavigator navigator, PlayerViewModel player, IDialogs dialogs,
        TagPanelViewModel tags, MarkersPanelViewModel markers, TagManager tagManager, FileOperations files,
        SourceFolders folders, UsageStatistics statistics, HomeViewModel home)
    {
        Home = home;
        _statistics = statistics;
        _folders = folders;
        Markers = markers;
        _files = files;
        _tagManager = tagManager;
        _tagManager.Changed += (_, _) => _ = ReloadTagsAsync();
        _sessions = sessions;
        _navigator = navigator;
        _player = player;
        _dialogs = dialogs;
        Tags = tags;
        // Keep and Yeet move the intro on, by button or by key (#109).
        Decided += (_, decision) =>
        {
            if (decision == Decision.Kept)
                IntroTips.Instance.Done(IntroTip.Keep);
            else if (decision == Decision.Yeeted)
                IntroTips.Instance.Done(IntroTip.Yeet);
        };
        Actions = new Dictionary<string, ICommand>
        {
            [HotkeyActions.Keep] = KeepCommand,
            [HotkeyActions.Yeet] = YeetCommand,
            [HotkeyActions.NextClip] = SkipCommand,
            [HotkeyActions.PreviousClip] = BackCommand,
            [HotkeyActions.Undo] = UndoCommand,
            [HotkeyActions.StopSession] = StopCommand,
            [HotkeyActions.TypeTag] = tags.OpenTypeTagCommand,
            [HotkeyActions.AddMarker] = markers.AddCommand,
        };
    }

    public TagPanelViewModel Tags { get; }

    public MarkersPanelViewModel Markers { get; }

    public bool IsHome => !IsActive;

    public ObservableCollection<ClipCardViewModel> Strip { get; } = [];

    // What each session hotkey action does, by its name in the settings file.
    public IReadOnlyDictionary<string, ICommand> Actions { get; }

    // Raised when the review screen should look again (decisions, tags, position).
    public event EventHandler? Changed;

    // A clip was just kept, yeeted or skipped (New), so the screen can flash its colour (#69).
    public event EventHandler<Decision>? Decided;

    public ActiveSession? Session => _session;

    // The home dashboard's cards under "Ready to review" (#96).
    public HomeViewModel Home { get; }

    // After a language switch (#20): the home text, or the counter, timeline and tag boxes.
    public void Relocalize()
    {
        if (_session is { } session)
        {
            Tags.Relocalize();
            OnSessionChanged(session, EventArgs.Empty);
        }
        else
        {
            OnPropertyChanged(nameof(StartText));
            Home.Relocalize();
            _ = RefreshHomeAsync();
        }
    }

    // The home page: the session paused, if one is (the journal of a session never ended), or how
    // many clips wait for a new one.
    public async Task RefreshHomeAsync()
    {
        if (IsActive)
            return;
        // The other cards fill in on their own, so the count of new clips is never kept waiting.
        _ = Home.RefreshAsync();
        var paused = _sessions.FindUnfinishedAsync();
        var folders = _folders.ListAsync();
        NewCount = await _sessions.CountNewAsync();
        Paused = await paused;
        HasSources = (await folders).Count > 0;
        if (IsActive)
            return;
        HomeText = Paused is { } session
            ? string.Format(Strings.HomePaused, session.Decided, session.Snapshot.Clips.Count)
            : !HasSources ? Strings.HomeNoSources
            : NewCount > 0 ? string.Format(Strings.HomeNewClips, NewCount) : Strings.HomeNoNewClips;
        IsHomeLoaded = true;
    }

    // Until the first count arrives, a placeholder shows in place of the home text (#78).
    [ObservableProperty]
    private bool _isHomeLoaded;

    // A session paused (#69 review): Pause, closing the app or a crash leave it in the journal, and
    // Start picks it up where it was left.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaused), nameof(StartText), nameof(NeedsSources), nameof(ShowsReadyDetail))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private UnfinishedSession? _paused;

    public bool IsPaused => Paused is not null;

    // No source folder yet (#131): the home asks for one, and its button opens the Source folders
    // window, the same as the button in Settings. True until the first count says otherwise, so a
    // library with folders never flashes "Add source(s)…" at start.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsSources))]
    private bool _hasSources = true;

    public bool NeedsSources => !HasSources && !IsPaused;

    public string StartText => IsPaused ? Strings.ResumeSession : Strings.StartSession;

    // Raised when a session is paused or has ended, so the window can show the library.
    public event EventHandler? Left;

    // Closing the window mid-session pauses it: only Stop, or the last clip, ends a session. The
    // window waits until the journal is written. Never refuses.
    public async Task<bool> ConfirmCloseAsync()
    {
        if (_session is not null)
        {
            await _sessions.FlushJournalAsync();
            await _statistics.SessionPausedAsync();
            await LeaveAsync();
        }
        return true;
    }

    // Before restarting into an update (#22): the same as closing.
    public Task<bool> ConfirmUpdateAsync() => ConfirmCloseAsync();

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        Notice = string.Empty;
        var resumed = IsPaused;
        var session = Paused is { } paused ? await _sessions.ResumeAsync(paused) : await _sessions.StartAsync();
        Paused = null;
        if (session is not null)
        {
            _statistics.SessionOpened(resumed);
            Begin(session);
        }
        else
            await RefreshHomeAsync();
    }

    private bool CanStart() => !IsActive && (NewCount > 0 || IsPaused);

    // The home's button while there is no source folder (#131): a shortcut to Settings' Source
    // folders window. Adding a folder starts a scan, whose end refreshes the home again.
    [RelayCommand]
    private async Task AddSourcesAsync()
    {
        await _dialogs.ShowSourceFoldersAsync();
        await RefreshHomeAsync();
    }

    // Leaves the session as it is, to come back to it later; everything is in the journal already.
    [RelayCommand(CanExecute = nameof(IsActive))]
    private async Task PauseAsync()
    {
        if (_session is null)
            return;
        await _sessions.FlushJournalAsync();
        await _statistics.SessionPausedAsync();
        await LeaveAsync();
        Left?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    private async Task KeepAsync()
    {
        if (_session?.Current is null)
            return;
        // A refused Keep (empty required box) changes nothing; the tag panel shows why, and the
        // next Keep goes through (spec §5).
        if (_session.Keep() == KeepOutcome.Kept)
        {
            Decided?.Invoke(this, Decision.Kept);
            await AfterMoveAsync();
        }
        else
            Tags.ShowRequiredWarning();
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    private async Task YeetAsync()
    {
        if (_session?.Current is null)
            return;
        _session.Yeet();
        Decided?.Invoke(this, Decision.Yeeted);
        await AfterMoveAsync();
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    private async Task SkipAsync()
    {
        if (_session?.Current is null)
            return;
        _session.Skip();
        Decided?.Invoke(this, Decision.New);
        await AfterMoveAsync();
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    private void Back() => _session?.Back();

    [RelayCommand(CanExecute = nameof(IsActive))]
    private void Undo() => _session?.Undo();

    [RelayCommand(CanExecute = nameof(IsActive))]
    private async Task StopAsync()
    {
        if (_session is { } session)
            await AskEndAsync(session);
    }

    // A click in the timeline: back (or forward again) to a clip already reached (#68).
    [RelayCommand(CanExecute = nameof(IsActive))]
    private void GoToClip(int index) => _session?.GoTo(index);

    // Moves the strip without changing the clip, back to the session's first clip at most.
    [RelayCommand]
    private void StripEarlier() => MoveStrip(-1);

    [RelayCommand]
    private void StripLater() => MoveStrip(1);

    private void Begin(ActiveSession session)
    {
        _session = session;
        _introShown = -1;
        session.Changed += OnSessionChanged;
        Tags.Attach(session);
        Markers.Attach(session);
        _navigator.Load(session.Reviews.Select(r => session.Clip(r.Clip).FullPath).ToList(), session.Position);
        IsActive = true;
        OnSessionChanged(session, EventArgs.Empty);
    }

    // Tag Manager changes apply to the running session at once (spec §5).
    private async Task ReloadTagsAsync()
    {
        if (_session is null)
            return;
        var catalog = await _tagManager.LoadAsync();
        if (_session is not { } session)
            return;
        session.UseCatalog(catalog);
        Tags.Attach(session);
    }

    private async Task AfterMoveAsync()
    {
        if (_session is { IsAtEnd: true } session)
            await AskEndAsync(session);
    }

    // Reached by Stop or by passing the last clip: the read-only summary, then Commit or Discard
    // (spec §5). Going back carries on reviewing.
    private async Task AskEndAsync(ActiveSession session)
    {
        IsSummaryOpen = true;
        OnPropertyChanged(nameof(IsSummaryOpen));
        SummaryChoice? choice;
        try
        {
            choice = await _dialogs.ShowSessionSummaryAsync(SessionSummary.From(session));
        }
        finally
        {
            IsSummaryOpen = false;
            OnPropertyChanged(nameof(IsSummaryOpen));
        }
        if (choice == SummaryChoice.Commit)
            IntroTips.Instance.Done(IntroTip.Commit);
        if (choice is { } ending)
        {
            var reviews = session.Reviews;
            var ended = await EndAsync(ending == SummaryChoice.Commit ? Ending.Save : Ending.Discard);
            if (ended && ending == SummaryChoice.Commit)
                await OfferFileOperationsAsync(reviews);
            if (ended)
                Left?.Invoke(this, EventArgs.Empty);
        }
        else if (session.IsAtEnd)
        {
            session.Back();
        }
    }

    private async Task<bool> EndAsync(Ending ending)
    {
        if (_session is not { } session)
            return true;
        var saved = ending == Ending.Save
            ? await SaveAsync(session.Id, session.Reviews)
            : await DiscardAsync(session.Id);
        if (!saved)
            return false;
        if (ending == Ending.Save)
            _ = _statistics.SessionCommittedAsync(session.Reviews, session.Catalog);
        else
            _statistics.SessionDiscarded();
        await LeaveAsync();
        return true;
    }

    // The screen lets go of the session, saved, discarded or paused.
    private async Task LeaveAsync()
    {
        if (_session is not { } session)
            return;
        session.Changed -= OnSessionChanged;
        _session = null;
        Tags.Attach(null);
        Markers.Attach(null);
        IsActive = false;
        Strip.Clear();
        Timeline = [];
        Counter = ClipName = ClipDate = string.Empty;
        // The player lets go of the session's files, which may be deleted or renamed next.
        await _player.ReleaseFilesAsync();
        await RefreshHomeAsync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // After a commit, two separate opt-in prompts (spec §5): delete the yeeted files, then rename
    // the kept ones by their tags.
    private async Task OfferFileOperationsAsync(IReadOnlyList<ClipReview> reviews)
    {
        try
        {
            var yeeted = reviews.Where(r => r.Decision == Decision.Yeeted).Select(r => r.Clip).ToList();
            if (yeeted.Count > 0 && await _files.PlanDeleteAsync(yeeted) is { Items.Count: > 0 } plan
                                 && await _dialogs.ConfirmDeleteAsync(plan, fromSession: true))
            {
                var outcomes = await _files.DeleteAsync(plan);
                if (outcomes.Any(o => !o.Succeeded))
                    await _dialogs.ShowFileResultsAsync(Strings.DeleteResultsTitle, outcomes, canRestoreNames: false);
                Notice = string.Format(Strings.FilesDeleted, outcomes.Count(o => o.Succeeded));
            }
            var kept = reviews.Where(r => r.Decision == Decision.Kept).Select(r => r.Clip).ToList();
            if (kept.Count > 0 && await _files.PlanRenameAsync(kept) is { ToRename.Count: > 0 } preview
                               && await _dialogs.ConfirmRenameAsync(preview, fromSession: true))
            {
                var outcomes = await _files.RenameAsync(preview);
                var renamed = outcomes.Where(o => o.Succeeded).Select(o => o.Clip).ToList();
                Notice = string.Format(Strings.FilesRenamed, renamed.Count);
                // The original names are stored, so the rename can be undone right here (spec §9).
                if (await _dialogs.ShowFileResultsAsync(Strings.RenameResultsTitle, outcomes, canRestoreNames: renamed.Count > 0,
                        preview.FirstRenamedPath(outcomes)))
                {
                    var restored = await _files.RestoreNamesAsync(renamed);
                    await _dialogs.ShowFileResultsAsync(Strings.RestoreResultsTitle, restored, canRestoreNames: false);
                    Notice = string.Format(Strings.NamesRestored, restored.Count(o => o.Succeeded));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or System.Data.Common.DbException)
        {
            Notice = string.Format(Strings.FileOperationsFailed, e.Message);
        }
    }

    private async Task<bool> SaveAsync(long sessionId, IReadOnlyList<ClipReview> reviews)
    {
        try
        {
            await _sessions.CommitAsync(sessionId, reviews);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or System.Data.Common.DbException)
        {
            Notice = string.Format(Strings.SessionSaveFailed, e.Message);
            return false;
        }
        Notice = string.Format(Strings.SessionSaved,
            reviews.Count(r => r.Decision == Decision.Kept), reviews.Count(r => r.Decision == Decision.Yeeted));
        return true;
    }

    private async Task<bool> DiscardAsync(long sessionId)
    {
        await _sessions.DiscardAsync(sessionId);
        Notice = Strings.SessionDiscarded;
        return true;
    }

    // The summary is open: the intro shows its Commit tip there (#109).
    public bool IsSummaryOpen { get; private set; }

    // The clip the intro tips last saw, and how many tags it had, to tell a tag added from a new clip (#109).
    private int _introShown = -1;
    private int _introTags;

    private void FollowIntro(ActiveSession session, int shown, int total)
    {
        var tags = session.Reviews[shown].Tags.Count;
        if (shown != _introShown)
        {
            _introShown = shown;
            IntroTips.Instance.SetContext(new IntroContext(total, ArrivedWithTags: shown > 0 && tags > 0));
        }
        else if (tags > _introTags)
        {
            IntroTips.Instance.Done(IntroTip.Tag);
        }
        _introTags = tags;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (_session is not { } session)
            return;
        var total = session.Reviews.Count;
        var shown = Math.Min(session.Position, total - 1);
        _navigator.Show(shown);
        Counter = string.Format(Strings.ClipCounterFormat, shown + 1, total);
        ClipCount = total;
        KeptCount = session.Reviews.Count(r => r.Decision == Decision.Kept);
        YeetedCount = session.Reviews.Count(r => r.Decision == Decision.Yeeted);
        // Seen and left undecided; the clip on screen is not skipped yet.
        SkippedCount = session.Reviews.Where((r, i) => i != shown && r.Visited && r.Decision == Decision.New).Count();
        ProgressTip = string.Format(Strings.ProgressTip, KeptCount, YeetedCount, SkippedCount);
        KeptText = string.Format(Strings.CountKept, KeptCount);
        YeetedText = string.Format(Strings.CountYeeted, YeetedCount);
        SkippedText = string.Format(Strings.CountSkipped, SkippedCount);
        FollowIntro(session, shown, total);
        var clip = session.Clip(session.Reviews[shown].Clip);
        ClipName = clip.FileName;
        ClipDate = string.Format(Strings.ClipDateFormat, clip.RecordedAt);
        _stripCentre = shown;
        FillStrip();
        Timeline = session.Reviews.Select((review, i) =>
        {
            var state = ClipCardViewModel.BadgeFor(review, isCurrent: i == shown);
            var tip = string.Format(Strings.TimelineTip, i + 1, session.Clip(review.Clip).FileName, ClipCardViewModel.TextFor(state));
            return new TimelineCell(state, tip, session.CanGoTo(i));
        }).ToList();
        Tags.ClearRequiredWarning();
        Tags.Refresh();
        Markers.Refresh();
        UndoCommand.NotifyCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void MoveStrip(int step)
    {
        if (_session is not { } session)
            return;
        _stripCentre = Math.Clamp(_stripCentre + step, 0, session.Reviews.Count - 1);
        FillStrip();
    }

    private void FillStrip()
    {
        Strip.Clear();
        if (_session is not { } session)
            return;
        var first = Math.Max(0, _stripCentre - StripSide);
        var last = Math.Min(session.Reviews.Count - 1, _stripCentre + StripSide);
        for (var i = first; i <= last; i++)
        {
            var review = session.Reviews[i];
            var clip = session.Clip(review.Clip);
            Strip.Add(new ClipCardViewModel(i + 1, clip.FileName, clip.RecordedAt,
                ClipCardViewModel.BadgeFor(review, isCurrent: i == session.Position)));
        }
    }

    private enum Ending
    {
        Save,
        Discard,
    }
}
