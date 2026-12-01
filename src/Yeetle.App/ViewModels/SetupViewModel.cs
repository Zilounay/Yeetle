using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Library;
using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Tagging;

namespace Yeetle.App.ViewModels;

// The steps of the first-start setup (#107), in order. Saved as a number in settings.json.
public enum SetupStep
{
    Welcome,
    Folders,
    Games,
    Tags,
    Clips,
    Start,
}

// How the setup ended: the window closed midway, or the user is ready (with clips to review or not).
public enum SetupOutcome
{
    Closed,
    StartSession,
    Home,
}

// A folder offered in "Where are your clips?": found from a capture app (#106) or added by hand.
public sealed partial class SetupFolderItem(string path, string detail, bool includeSubfolders) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked = true;

    public string Path { get; } = path;
    public string Detail { get; } = detail;
    public bool IncludeSubfolders { get; } = includeSubfolders;
}

public sealed partial class SetupGameItem(StarterGame game) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    public string Id { get; } = game.Id;
    public string Name { get; } = game.Name;

    // The game's own boxes, for the tags preview: "Map, Weapon, ARC".
    public IReadOnlyList<string> Boxes { get; } = game.Template.Boxes
        .Where(b => b.Name == StarterTags.GameBox)
        .SelectMany(b => b.Tags)
        .SelectMany(t => t.Boxes)
        .Select(b => b.Name)
        .Where(n => n.Length > 0)
        .ToList();
}

// One progress dot under the steps: the current one is bright.
public sealed partial class SetupDot : ObservableObject
{
    // A dot of a step not current is dimmed to this.
    private const double DimOpacity = 0.3;

    [ObservableProperty]
    private double _opacity = DimOpacity;

    public void Show(bool current) => Opacity = current ? 1 : DimOpacity;
}

// The first-start setup (#107): one window, a few steps, each asking for one thing. Progress is
// saved, so closing it midway reopens it at the same step; folders already added stay added.
public sealed partial class SetupViewModel : ViewModelBase
{
    // How many games the tags preview names before "and N more".
    private const int PreviewBoxes = 4;

    private readonly SettingsService _settings;
    private readonly SourceFolders _folders;
    private readonly ScanScheduler _scans;
    private readonly RecordingFolderFinder _finder;
    private readonly TagFileImport _tagFiles;
    private readonly TagManager _tagManager;
    private readonly IFolderPicker _picker;
    private readonly SessionService _sessions;
    private bool _foldersLoaded;
    private Task<ScanReport?>? _scan;
    private IReadOnlyList<PendingFirstScan> _pending = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsFolders), nameof(IsGames), nameof(IsTags), nameof(IsClips),
        nameof(IsStart), nameof(CanGoBack), nameof(StepIndex), nameof(NextText))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(BackCommand))]
    private SetupStep _step;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private string _clipsText = string.Empty;

    [ObservableProperty]
    private bool _hasClipsToAsk;

    [ObservableProperty]
    private bool _reviewAll = true;

    [ObservableProperty]
    private bool _keepAll;

    [ObservableProperty]
    private bool _reviewFrom;

    [ObservableProperty]
    private DateTime? _fromDate;

    [ObservableProperty]
    private string _tagsPreview = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextText))]
    private bool _hasNewClips;

    // Clips not imported yet because OBS is running (spec §4): said on the last step.
    [ObservableProperty]
    private string _recorderNotice = string.Empty;

    public SetupViewModel(SettingsService settings, SourceFolders folders, ScanScheduler scans,
        RecordingFolderFinder finder, TagFileImport tagFiles, TagManager tagManager, IFolderPicker picker,
        SessionService sessions)
    {
        _settings = settings;
        _folders = folders;
        _scans = scans;
        _finder = finder;
        _tagFiles = tagFiles;
        _tagManager = tagManager;
        _picker = picker;
        _sessions = sessions;
        var saved = settings.Values.Onboarding.SetupStep;
        _step = Enum.IsDefined(typeof(SetupStep), saved) ? (SetupStep)saved : SetupStep.Welcome;
        OnStepChanged(_step);
        Loc.Instance.Changed += (_, _) => OnPropertyChanged(nameof(NextText));
        Folders.CollectionChanged += (_, e) =>
        {
            foreach (var item in e.NewItems?.OfType<SetupFolderItem>() ?? [])
                item.PropertyChanged += (_, _) => NextCommand.NotifyCanExecuteChanged();
            NextCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(HasNoFolders));
        };
    }

    public ObservableCollection<SetupFolderItem> Folders { get; } = [];

    public ObservableCollection<SetupGameItem> Games { get; } = [];

    public bool HasNoFolders => !IsSearching && Folders.Count == 0;

    // The dots under the steps: 1 to 6.
    public int StepIndex => (int)Step;
    public IReadOnlyList<SetupDot> Dots { get; } = Enum.GetValues<SetupStep>().Select(_ => new SetupDot()).ToList();

    public string NextText => Step != SetupStep.Start ? Strings.SetupNext
        : HasNewClips ? Strings.SetupStartReviewing
        : Strings.SetupGoHome;

    public bool IsWelcome => Step == SetupStep.Welcome;
    public bool IsFolders => Step == SetupStep.Folders;
    public bool IsGames => Step == SetupStep.Games;
    public bool IsTags => Step == SetupStep.Tags;
    public bool IsClips => Step == SetupStep.Clips;
    public bool IsStart => Step == SetupStep.Start;
    public bool CanGoBack => Step > SetupStep.Welcome && Step < SetupStep.Clips;

    public bool IsEnglish => Loc.Instance.Current == Loc.English;
    public bool IsFrench => Loc.Instance.Current == Loc.French;

    // Raised when the setup is done; the window closes and the main window carries on.
    public event EventHandler<SetupOutcome>? Finished;

    // When the window opens: whatever the step reached needs loaded again (after a restart).
    public async Task LoadAsync()
    {
        foreach (var game in await Task.Run(_tagFiles.StarterGames))
            Games.Add(new SetupGameItem(game) { IsChecked = _settings.Values.StarterTags.Games?.Contains(game.Id) == true });
        await EnterAsync(Step);
    }

    [RelayCommand]
    private void UseLanguage(string code)
    {
        _ = _settings.ChangeAsync(s => s.General.Language = code);
        Loc.Instance.Use(code);
        OnPropertyChanged(nameof(IsEnglish));
        OnPropertyChanged(nameof(IsFrench));
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (await _picker.PickFolderAsync(Strings.PickSourceFolderTitle) is not { } path)
            return;
        if (Folders.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)) is { } known)
            known.IsChecked = true;
        else
            Folders.Add(new SetupFolderItem(path, Strings.SetupAddedByHand, includeSubfolders: false));
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private Task BackAsync() => GoToAsync(Step - 1);

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextAsync()
    {
        IsBusy = true;
        try
        {
            await LeaveAsync(Step);
            if (Step == SetupStep.Start)
            {
                await _settings.ChangeAsync(s => s.Onboarding.SetupDone = true);
                Finished?.Invoke(this, HasNewClips ? SetupOutcome.StartSession : SetupOutcome.Home);
                return;
            }
            var next = Step + 1;
            // No clips found: nothing to ask about them.
            if (next == SetupStep.Clips && !await HasPendingAsync())
                next = SetupStep.Start;
            await GoToAsync(next);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanGoNext() => !IsBusy && (Step != SetupStep.Folders || Folders.Any(f => f.IsChecked));

    partial void OnStepChanged(SetupStep value)
    {
        for (var i = 0; i < Dots.Count; i++)
            Dots[i].Show(i == (int)value);
    }

    partial void OnIsSearchingChanged(bool value) => OnPropertyChanged(nameof(HasNoFolders));

    private async Task GoToAsync(SetupStep step)
    {
        Step = step;
        await _settings.ChangeAsync(s => s.Onboarding.SetupStep = (int)step);
        await EnterAsync(step);
    }

    private async Task EnterAsync(SetupStep step)
    {
        switch (step)
        {
            case SetupStep.Folders when !_foldersLoaded:
                _foldersLoaded = true;
                await LoadFoldersAsync();
                break;
            case SetupStep.Tags:
                TagsPreview = Preview();
                break;
            case SetupStep.Clips:
                if (!await HasPendingAsync())
                    await GoToAsync(SetupStep.Start);
                break;
            case SetupStep.Start:
                HasNewClips = await _sessions.CountNewAsync() > 0;
                break;
        }
    }

    // Folders already added (the setup was closed midway) come first, then what capture apps use.
    private async Task LoadFoldersAsync()
    {
        IsSearching = true;
        foreach (var folder in await _folders.ListAsync())
            Folders.Add(new SetupFolderItem(folder.Path, Strings.SetupAlreadyAdded, folder.IncludeSubfolders));
        foreach (var found in await _finder.FindAsync())
        {
            if (Folders.Any(f => string.Equals(f.Path, found.Path, StringComparison.OrdinalIgnoreCase)))
                continue;
            var detail = string.Format(Strings.SetupFolderFound, string.Join(", ", found.Apps), found.VideoCount, found.Newest);
            Folders.Add(new SetupFolderItem(found.Path, detail, found.IncludeSubfolders));
        }
        IsSearching = false;
    }

    private async Task LeaveAsync(SetupStep step)
    {
        switch (step)
        {
            case SetupStep.Folders:
                // The scan starts as soon as the folders are confirmed and counts while the user picks games.
                foreach (var folder in Folders.Where(f => f.IsChecked))
                    await _folders.AddAsync(folder.Path, folder.IncludeSubfolders);
                _scan = _scans.RequestAsync(ScanTrigger.Rescan);
                break;
            case SetupStep.Games:
                var chosen = Games.Where(g => g.IsChecked).Select(g => g.Id).ToList();
                await _settings.ChangeAsync(s => s.StarterTags.Games = chosen);
                _ = _tagManager.UseStarterGamesAsync(chosen);
                break;
            case SetupStep.Clips when HasClipsToAsk:
                var choice = KeepAll ? new FirstScanChoice(FirstScanKind.KeepAll)
                    : ReviewFrom && FromDate is { } from ? new FirstScanChoice(FirstScanKind.ReviewFrom, from.Date)
                    : new FirstScanChoice(FirstScanKind.ReviewAll);
                foreach (var pending in _pending)
                    await _scans.CompleteFirstScanAsync(pending.Folder.Id, choice);
                break;
        }
    }

    // The folders of the setup that hold clips not imported yet; the question is asked once for all.
    private async Task<bool> HasPendingAsync()
    {
        var report = _scan is null ? null : await _scan;
        report ??= await _scans.RequestAsync(ScanTrigger.Rescan);
        _scan = null;
        _pending = report?.PendingFirstScans ?? [];
        RecorderNotice = report is { StillRecording: > 0 } still && _pending.Count == 0
            ? string.Format(Strings.SetupWaitingForRecorder, still.StillRecording)
            : string.Empty;
        HasClipsToAsk = _pending.Count > 0;
        if (!HasClipsToAsk)
            return false;
        var count = _pending.Sum(p => p.ClipCount);
        var oldest = _pending.Min(p => p.Oldest);
        var newest = _pending.Max(p => p.Newest);
        FromDate = newest.Date;
        ClipsText = string.Format(Strings.SetupClipsFound, count, oldest, newest);
        return true;
    }

    private string Preview()
    {
        var lines = Games.Where(g => g.IsChecked).Select(g => g.Boxes.Count == 0 ? g.Name
            : string.Format(Strings.SetupTagsGameLine, g.Name, string.Join(", ", g.Boxes.Take(PreviewBoxes))
                + (g.Boxes.Count > PreviewBoxes ? Strings.SetupTagsMore : string.Empty)));
        return string.Join(Environment.NewLine, lines.Append(Strings.SetupTagsGeneral));
    }
}
