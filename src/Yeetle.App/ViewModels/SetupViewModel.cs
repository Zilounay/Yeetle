using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Library;
using Yeetle.Application.Settings;
using Yeetle.Application.Shell;
using Yeetle.Application.Statistics;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Tagging;

namespace Yeetle.App.ViewModels;

// The screens of the first start (#107), in order. Saved as a number in settings.json.
public enum SetupStep
{
    Language,
    Games,
    PreTagging,
    Folders,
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

// A game's square: a click picks it or drops it.
public sealed partial class SetupGameItem(string name, string? starterId) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    // Null for a known game Yeetle ships no tags for.
    public string? StarterId { get; } = starterId;
    public string Name { get; } = name;

    // The user decided on this game: what the folders say no longer changes it.
    public bool IsTouched { get; private set; }

    [RelayCommand]
    private void Toggle()
    {
        IsTouched = true;
        IsChecked = !IsChecked;
    }
}

// One progress dot under the screens: the current one is bright.
public sealed partial class SetupDot : ObservableObject
{
    // A dot of a screen not current is dimmed to this.
    private const double DimOpacity = 0.3;

    [ObservableProperty]
    private double _opacity = DimOpacity;

    public void Show(bool current) => Opacity = current ? 1 : DimOpacity;
}

// The first start (#107, flow from ZiL on 2026-12-03): a slideshow in place of the main screen that
// sets Yeetle up as it goes. Each answer is saved when given, so Back, or closing the app midway,
// finds it again.
public sealed partial class SetupViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private readonly SourceFolders _folders;
    private readonly RecordingFolderFinder _finder;
    private readonly TagFileImport _tagFiles;
    private readonly TagManager _tagManager;
    private readonly IFolderPicker _picker;
    private readonly IStartWithWindows _startWithWindows;
    private readonly GameActivity _activity;
    private readonly IPreTagStore _preTags;
    private readonly UsageStatistics _statistics;
    private readonly IShell _shell;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLanguage), nameof(IsGames), nameof(IsPreTagging), nameof(IsFolders), nameof(CanGoBack),
        nameof(HasNext), nameof(NextText))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    private SetupStep _step;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoFolders))]
    private bool _isSearching = true;

    // The pre-tagging answer; null until given, so neither card stands out the first time.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreTagOn), nameof(IsPreTagOff))]
    private bool? _preTagAnswer;

    public SetupViewModel(SettingsService settings, SourceFolders folders, RecordingFolderFinder finder, TagFileImport tagFiles,
        TagManager tagManager, IFolderPicker picker, IStartWithWindows startWithWindows, GameActivity activity, IPreTagStore preTags,
        IYeetleServer server, UsageStatistics statistics, IShell shell)
    {
        _shell = shell;
        TellsStatistics = server.IsSetUp;
        _statistics = statistics;
        _activity = activity;
        _preTags = preTags;
        _settings = settings;
        _folders = folders;
        _finder = finder;
        _tagFiles = tagFiles;
        _tagManager = tagManager;
        _picker = picker;
        _startWithWindows = startWithWindows;
        var saved = settings.Values.Onboarding.SetupStep;
        _step = Enum.IsDefined(typeof(SetupStep), saved) ? (SetupStep)saved : SetupStep.Language;
        if (_step > SetupStep.PreTagging)
            _preTagAnswer = settings.Values.Library.PreTagClips;
        OnStepChanged(_step);
        Folders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoFolders));
    }

    public ObservableCollection<SetupFolderItem> Folders { get; } = [];

    public ObservableCollection<SetupGameItem> Games { get; } = [];

    public IReadOnlyList<SetupDot> Dots { get; } = Enum.GetValues<SetupStep>().Select(_ => new SetupDot()).ToList();

    // The question about usage statistics shows on the last screen, once there is a server to send them to.
    public bool TellsStatistics { get; }

    // The privacy notice beside the statistics switch, before anything is sent (#164).
    [RelayCommand]
    private void OpenPrivacy() => _shell.OpenLink(YeetleLinks.Privacy);

    // Its answer: the same switch as in Settings › Your stats, on by default (#21).
    public bool ShareStatistics
    {
        get => _settings.Values.Statistics.Send;
        set
        {
            if (value == ShareStatistics)
                return;
            _ = SetShareStatisticsAsync(value);
        }
    }

    private async Task SetShareStatisticsAsync(bool send)
    {
        await _statistics.SetSendingAsync(send);
        OnPropertyChanged(nameof(ShareStatistics));
    }

    public bool HasNoFolders => !IsSearching && Folders.Count == 0;

    public bool IsLanguage => Step == SetupStep.Language;
    public bool IsGames => Step == SetupStep.Games;
    public bool IsPreTagging => Step == SetupStep.PreTagging;
    public bool IsFolders => Step == SetupStep.Folders;

    public bool CanGoBack => Step > SetupStep.Language;

    // The language and pre-tagging screens move on with the answer itself.
    public bool HasNext => IsGames || IsFolders;

    public string NextText => IsFolders ? Strings.SetupFinish : Strings.SetupNext;

    public bool IsEnglish => Loc.Instance.Current == Loc.English;
    public bool IsFrench => Loc.Instance.Current == Loc.French;

    public bool IsPreTagOn => PreTagAnswer == true;
    public bool IsPreTagOff => PreTagAnswer == false;

    // Raised when the slideshow is done or skipped; the main screen takes over.
    public event EventHandler? Finished;

    // Once shown: the games, and the recording folders looked for while the user answers the first screens.
    public async Task LoadAsync()
    {
        var searching = LoadFoldersAsync();
        foreach (var game in await Task.Run(_tagFiles.StarterGames))
            Games.Add(new SetupGameItem(game.Name, game.Id) { IsChecked = _settings.Values.StarterTags.Games?.Contains(game.Id) == true });
        foreach (var game in _settings.Values.Onboarding.OtherGames)
            Games.Add(new SetupGameItem(game, starterId: null) { IsChecked = true });
        var found = await searching;
        // Games already answered stay as they were left.
        if (_settings.Values.StarterTags.Games is null)
            await PickGamesAsync(found.SelectMany(f => f.Subfolders).ToList());
    }

    // The language switches and the next screen shows, in one click.
    [RelayCommand]
    private void UseLanguage(string code)
    {
        Loc.Instance.Use(code);
        OnPropertyChanged(nameof(IsEnglish));
        OnPropertyChanged(nameof(IsFrench));
        OnPropertyChanged(nameof(NextText));
        GoTo(SetupStep.Games);
        _ = _settings.ChangeAsync(s => s.General.Language = code);
    }

    // Yes: pre-tagging, the tray and Start with Windows, so Yeetle is there when a clip is taken. No: none of them.
    [RelayCommand]
    private void AnswerPreTag(bool on)
    {
        PreTagAnswer = on;
        GoTo(SetupStep.Folders);
        _ = _settings.ChangeAsync(s =>
        {
            s.Library.PreTagClips = on;
            s.General.RunInBackground = on;
        });
        _ = Task.Run(() => _startWithWindows.Set(on));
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
    private void Back()
    {
        KeepGames();
        GoTo(Step - 1);
    }

    // No folder is fine: the home page asks for one (#131).
    [RelayCommand]
    private async Task NextAsync()
    {
        if (!IsFolders)
        {
            KeepGames();
            GoTo(Step + 1);
            return;
        }
        foreach (var folder in Folders.Where(f => f.IsChecked).ToList())
            await _folders.AddAsync(folder.Path, folder.IncludeSubfolders);
        // The last screen said what is counted (#21).
        if (TellsStatistics)
            await _settings.ChangeAsync(s => s.Statistics.NoticeShown = true);
        Finish();
    }

    // Everything asked here is also in Settings, so skipping loses nothing.
    [RelayCommand]
    private void Skip()
    {
        KeepGames();
        Finish();
    }

    partial void OnStepChanged(SetupStep value)
    {
        for (var i = 0; i < Dots.Count; i++)
            Dots[i].Show(i == (int)value);
    }

    private void GoTo(SetupStep step)
    {
        Step = step;
        _ = _settings.ChangeAsync(s => s.Onboarding.SetupStep = (int)step);
    }

    private void Finish()
    {
        _ = ImportGamesAsync();
        _ = _settings.ChangeAsync(s => s.Onboarding.SetupDone = true);
        Finished?.Invoke(this, EventArgs.Empty);
    }

    // The games picked are saved when their screen is left; their tags are imported at the end, so a
    // game dropped after Back brings none.
    private void KeepGames()
    {
        if (!IsGames)
            return;
        var picked = Games.Where(g => g.IsChecked).ToList();
        _ = _settings.ChangeAsync(s =>
        {
            s.StarterTags.Games = picked.Select(g => g.StarterId).OfType<string>().ToList();
            s.Onboarding.OtherGames = picked.Where(g => g.StarterId is null).Select(g => g.Name).ToList();
        });
    }

    private async Task ImportGamesAsync()
    {
        var others = _settings.Values.Onboarding.OtherGames.ToList();
        await Task.Run(() => others.ForEach(g => _preTags.GameTag(g)));
        if (_settings.Values.StarterTags.Games is { } games)
            await _tagManager.UseStarterGamesAsync([.. games]);
    }

    // The games the capture apps' folders are named after are picked already; one without starter
    // tags gets a square of its own. A folder that is no known game ("Desktop") is ignored.
    private async Task PickGamesAsync(IReadOnlyList<string> folders)
    {
        var names = await Task.Run(() => folders.Select(f => GameDetector.GameOfFolder(_activity.Games, f)).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        // Already past the games: their answer stands.
        if (_settings.Values.StarterTags.Games is not null)
            return;
        foreach (var name in names)
        {
            if (Games.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } item)
                Games.Add(new SetupGameItem(name, starterId: null) { IsChecked = true });
            else if (!item.IsTouched)
                item.IsChecked = true;
        }
    }

    // Folders already added come first, then what capture apps use.
    private async Task<IReadOnlyList<FoundRecordingFolder>> LoadFoldersAsync()
    {
        foreach (var folder in await _folders.ListAsync())
            Folders.Add(new SetupFolderItem(folder.Path, Strings.SetupAlreadyAdded, folder.IncludeSubfolders));
        var recordings = await _finder.FindAsync();
        foreach (var found in recordings)
        {
            if (Folders.Any(f => string.Equals(f.Path, found.Path, StringComparison.OrdinalIgnoreCase)))
                continue;
            var detail = string.Format(Strings.SetupFolderFound, string.Join(", ", found.Apps), found.VideoCount, found.Newest);
            Folders.Add(new SetupFolderItem(found.Path, detail, found.IncludeSubfolders));
        }
        IsSearching = false;
        return recordings;
    }
}
