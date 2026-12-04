using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Application.Shell;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Files;
using Yeetle.Domain.Tagging;

namespace Yeetle.App.ViewModels;

// A tag chip in a box card. Clicking a tag with boxes under it selects it and opens them below
// the card; clicking it again closes them (#81). On hover a small red badge deletes it (#69 review).
public sealed partial class TagNodeViewModel(Tag tag, string? colour, string? hotkey, bool hasBoxes, bool isMatch,
    ICommand select, ICommand delete) : ViewModelBase
{
    [ObservableProperty]
    private bool _isSelected;

    // On the path to the selection: its boxes are open below the card.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandGlyph))]
    private bool _isOpen;

    public TagId Id { get; } = tag.Id;
    public string Name { get; } = tag.Name;
    public IBrush? ColourBrush { get; } = TagColours.Brush(colour);
    public bool HasColour => ColourBrush is not null;
    public string? Hotkey { get; } = hotkey is null ? null : HotkeyLabels.Short(hotkey);
    public bool HasHotkey => Hotkey is not null;
    public bool HasBoxes { get; } = hasBoxes;
    // Found by the search, as opposed to shown for being above or below what was found.
    public bool IsMatch { get; } = isMatch;
    public string ExpandGlyph => IsOpen ? "▾" : "▸";
    public ICommand Select { get; } = select;
    public ICommand Delete { get; } = delete;
}

// The "+" chip ending a box's tags: it sits where the next tag will (#69 review).
public sealed class AddTagSlot(ICommand add)
{
    public ICommand Add { get; } = add;
}

// A box: its name, its Exclusive and Required checkboxes, and its tags.
public sealed partial class BoxCardViewModel : ViewModelBase
{
    private readonly Action<BoxCardViewModel> _rulesChanged;

    [ObservableProperty]
    private bool _isPickOne;

    [ObservableProperty]
    private bool _isRequired;

    [ObservableProperty]
    private bool _isSelected;

    // The boxes under this card's open tags, shown below its chips (#81): under the selected one, or
    // under every tag the search shows.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenBoxes))]
    private IReadOnlyList<BoxCardViewModel> _openBoxes = [];

    public BoxCardViewModel(Box box, string title, string signature, IReadOnlyList<TagNodeViewModel> tags, ICommand select,
        ICommand addTag, Action<BoxCardViewModel> rulesChanged)
    {
        Id = box.Id;
        Title = title;
        Signature = signature;
        IsNamed = box.IsNamed;
        Tags = tags;
        Items = [.. tags, new AddTagSlot(addTag)];
        Select = select;
        _isPickOne = box.Rule == BoxRule.PickOne;
        _isRequired = box.Required;
        _rulesChanged = rulesChanged;
    }

    public BoxId Id { get; }
    public string Title { get; }
    // Everything the card shows; a card whose signature did not change is kept on screen as it is.
    public string Signature { get; }
    public bool IsNamed { get; }
    public IReadOnlyList<TagNodeViewModel> Tags { get; }
    // The chips, then the "+" one.
    public IReadOnlyList<object> Items { get; }
    public bool HasOpenBoxes => OpenBoxes.Count > 0;
    public ICommand Select { get; }

    partial void OnIsPickOneChanged(bool value) => _rulesChanged(this);

    partial void OnIsRequiredChanged(bool value) => _rulesChanged(this);
}

// The cards are shown as one virtualized list of rows (#78): only the rows on screen are made, so a
// search showing every tag stays instant. A card is its top row (title and chips), the rows of the
// cards nested in it, then its bottom row. Each row also draws the sides of the cards around it, so
// the nesting looks as if each card held the ones below it.
public abstract class CardRow(BoxCardViewModel card, IReadOnlyList<CardShell> around, Thickness margin)
{
    public BoxCardViewModel Card { get; } = card;
    // The cards this one is nested in, outermost first: their sides run along the row.
    public IReadOnlyList<CardShell> Around { get; } = around;
    // Where this card's own edges sit in the row.
    public Thickness Margin { get; } = margin;
}

public sealed class CardTopRow(BoxCardViewModel card, IReadOnlyList<CardShell> around, Thickness margin)
    : CardRow(card, around, margin);

public sealed class CardBottomRow(BoxCardViewModel card, IReadOnlyList<CardShell> around, Thickness margin)
    : CardRow(card, around, margin);

// One side of a card around a row: its background and its left and right edges.
public sealed record CardShell(BoxCardViewModel Card, Thickness Margin);

// The "+ New top-level box" button ending the list.
public sealed class AddBoxRow(ICommand add)
{
    public ICommand Add { get; } = add;
}

public sealed record ColourChoice(string? Colour, IBrush? Brush, string Tip);

// The Tag Manager (spec §6, layout from #9): the vocabulary as nested box cards on the left; on the
// right the search, then the selected tag or box. Every change is saved at once, names as they are
// typed, and Ctrl+Z takes back the last changes.
public sealed partial class TagManagerViewModel : ViewModelBase, IDisposable
{
    private const string PathSeparator = " › ";
    private const string SignatureSeparator = "\u001F";

    // A name or filename being typed is saved once the typing pauses this long.
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(400);

    // A nested card sits inside its parent's edge (1) and padding (18), indented by 28 on the left,
    // as in the card styles of TagManagerWindow.axaml.
    private const double NestedLeft = 1 + 18 + 28;
    private const double NestedRight = 1 + 18;

    private readonly TagManager _tags;
    private readonly IDialogs _dialogs;
    private readonly IShell _shell;
    private readonly LibraryLinks _links;
    private readonly SettingsService _settings;
    private readonly HotkeyMap _actionKeys;
    private readonly DispatcherTimer _nameTimer;
    private readonly DispatcherTimer _fileNameTimer;
    private TagCatalog _catalog = TagCatalog.Empty;
    // The cards of the last build, by box: those that did not change are shown again as they are.
    private Dictionary<BoxId, BoxCardViewModel> _cards = [];
    private TagTreeMatch? _search;
    private AddBoxRow? _addBoxRow;
    // The node whose texts are in the name and filename fields; they are only filled again when the
    // selection moves, so a save while typing never changes what is being typed.
    private long? _shownNode;
    private bool _filling;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingName), nameof(PendingNameHint))]
    private string _pendingName = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private bool _isEmpty;

    // Until the first load, placeholders show in place of the cards (#78).
    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTagSelected), nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand), nameof(MoveUpCommand), nameof(MoveDownCommand),
        nameof(FindClipsCommand))]
    private TagId? _selectedTag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBoxSelected), nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private BoxId? _selectedBox;

    [ObservableProperty]
    private string _editName = string.Empty;

    [ObservableProperty]
    private string _selectedPath = string.Empty;

    [ObservableProperty]
    private string _selectedHotkey = string.Empty;

    [ObservableProperty]
    private bool _isCapturingHotkey;

    [ObservableProperty]
    private string _findClipsTip = string.Empty;

    // "Rename files to": what the tag writes in renamed filenames (#69 review).
    [ObservableProperty]
    private string _fileNameText = string.Empty;

    [ObservableProperty]
    private string _fileNameDefault = string.Empty;

    [ObservableProperty]
    private bool _canRename;

    [ObservableProperty]
    private string _tagFileMessage = string.Empty;

    // "Add a game" (#104): the shipped games not chosen yet. Picking one adds it, then the box empties.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGamesToAdd))]
    private IReadOnlyList<StarterGame> _gamesToAdd = [];

    public bool HasGamesToAdd => GamesToAdd.Count > 0;

    [ObservableProperty]
    private StarterGame? _gameToAdd;

    // The search over tag names (#69 review).
    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _hasNoMatch;

    public TagManagerViewModel(TagManager tags, IDialogs dialogs, IShell shell, LoadedSettings settings, LibraryLinks links,
        SettingsService settingsService)
    {
        _settings = settingsService;
        _tags = tags;
        _dialogs = dialogs;
        _shell = shell;
        _links = links;
        var actions = settings.Values.Hotkeys;
        _actionKeys = new HotkeyMap(actions, actions.Keys.ToHashSet());
        Colours = TagColours.Palette.Select(c => new ColourChoice(c, TagColours.Brush(c), c))
            .Prepend(new ColourChoice(null, null, Strings.NoColour)).ToList();
        _nameTimer = new DispatcherTimer { Interval = TypingPause };
        _nameTimer.Tick += (_, _) =>
        {
            _nameTimer.Stop();
            _ = CommitNameAsync();
        };
        _fileNameTimer = new DispatcherTimer { Interval = TypingPause };
        _fileNameTimer.Tick += (_, _) =>
        {
            _fileNameTimer.Stop();
            _ = CommitFileNameAsync();
        };
        _links.AvailabilityChanged += OnLinksChanged;
        Loc.Instance.Changed += OnLanguageChanged;
    }

    public ObservableCollection<BoxCardViewModel> Boxes { get; } = [];

    // The cards as the rows of one virtualized list (#78), then the "+ New top-level box" row.
    public ObservableCollection<object> Rows { get; } = [];

    // The row of the card holding the selection, for the view to scroll to.
    public int SelectedRowIndex
    {
        get
        {
            for (var i = 0; i < Rows.Count; i++)
            {
                if (Rows[i] is CardTopRow row && (row.Card.Id == SelectedBox || row.Card.Tags.Any(t => t.Id == SelectedTag)))
                    return i;
            }
            return -1;
        }
    }

    public IReadOnlyList<ColourChoice> Colours { get; }

    public bool HasTagSelected => SelectedTag is not null;

    public bool HasBoxSelected => SelectedBox is not null;

    public bool HasSelection => HasTagSelected || HasBoxSelected;

    public bool HasPendingName => PendingName.Length > 0;

    public string PendingNameHint => string.Format(Strings.PendingTagHint, PendingName);

    // Asks the view to put the cursor in the name field, after a box or tag was created.
    public event EventHandler? NameFocusRequested;

    // Stops following the language and the main window once the window is closed.
    public void Dispose()
    {
        Loc.Instance.Changed -= OnLanguageChanged;
        _links.AvailabilityChanged -= OnLinksChanged;
        _nameTimer.Stop();
        _fileNameTimer.Stop();
    }

    // Box titles and texts are made again in the new language (#20).
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        _cards.Clear();
        _shownNode = null;
        _ = LoadAsync();
    }

    private void OnLinksChanged(object? sender, EventArgs e) => FindClipsCommand.NotifyCanExecuteChanged();

    public async Task LoadAsync()
    {
        // The tag above the selected box: it stays selected if the box goes (an undo, a reset), so
        // the cards around it stay open.
        var boxParent = SelectedBox is { } before ? _catalog.Vocabulary.Box(before).ParentTag : null;
        _catalog = await _tags.LoadAsync();
        _ = RefreshGamesToAddAsync();
        var vocabulary = _catalog.Vocabulary;
        if (SelectedTag is { } tag && !vocabulary.InManagerOrder.Contains(tag))
            SelectedTag = null;
        var boxes = vocabulary.BoxesUnder(null).Concat(vocabulary.InManagerOrder.SelectMany(t => vocabulary.BoxesUnder(t))).Select(b => b.Id);
        if (SelectedBox is { } selectedBox && !boxes.Contains(selectedBox))
        {
            SelectedBox = null;
            if (boxParent is { } parent && vocabulary.InManagerOrder.Contains(parent))
                SelectedTag = parent;
        }
        Rebuild();
        IsLoaded = true;
    }

    // Brings the cards on screen to the vocabulary, the search and the selection. Cards that did not
    // change stay as they are, so nothing on screen folds or jumps (#69 review, #78).
    private void Rebuild()
    {
        var vocabulary = _catalog.Vocabulary;
        _search = TagTreeFilter.For(vocabulary, SearchText);
        var previous = _cards;
        _cards = [];
        Sync(Boxes, vocabulary.BoxesUnder(null).Where(Shows).Select(b => Card(b, previous)).ToList());
        IsEmpty = !vocabulary.BoxesUnder(null).Any() && _search is null;
        HasNoMatch = _search is { Tags.Count: 0 };
        OpenCards(Boxes, previous);
        SyncRows();
        ShowSelection();
    }

    // Called by the view for the key pressed while waiting for a hotkey. Esc cancels.
    public async Task CaptureHotkeyAsync(KeyPress press)
    {
        if (SelectedTag is not { } tag)
            return;
        if (press.Position == PhysicalKey.Escape)
        {
            IsCapturingHotkey = false;
            return;
        }
        if (HotkeyNames.FromKey(press.Modifiers, press.Position) is not { } text)
            return;
        IsCapturingHotkey = false;
        // One key, one action (spec §14): keys of the settings file come first.
        if (_actionKeys.Find(press) is { } action)
        {
            Message = string.Format(Strings.HotkeyTakenByAction, HotkeyLabels.Short(text), action);
            return;
        }
        var other = _catalog.Hotkeys.FirstOrDefault(h =>
            h.Key != tag && Hotkey.Parse(h.Value) is { } used && used.Matches(press));
        if (other.Value is not null)
        {
            Message = string.Format(Strings.HotkeyTakenByTag, HotkeyLabels.Short(text), _catalog.Vocabulary.Tag(other.Key).Name);
            return;
        }
        if (await _tags.SetHotkeyAsync(tag, text) == HotkeyChange.Taken)
        {
            Message = string.Format(Strings.HotkeyTaken, HotkeyLabels.Short(text));
            return;
        }
        Message = string.Empty;
        await LoadAsync();
    }

    // True when the key is the Undo one (Ctrl+Z by default), which the window then gives here.
    public bool IsUndoKey(KeyPress press) => _actionKeys.Find(press) == HotkeyActions.Undo;

    // Ctrl+Z: the last change back, up to TagManager.UndoLimit of them (#69 review). A name being
    // typed is saved first, so it is a change like any other.
    [RelayCommand]
    private async Task UndoAsync()
    {
        await CommitNameAsync();
        await CommitFileNameAsync();
        if (await _tags.UndoAsync())
        {
            Message = string.Empty;
            TagFileMessage = Strings.TagChangeUndone;
        }
        else
        {
            TagFileMessage = string.Format(Strings.NothingToUndo, TagManager.UndoLimit);
        }
        // The fields show the names as they are back to.
        _shownNode = null;
        await LoadAsync();
    }

    partial void OnEditNameChanged(string value)
    {
        if (_filling)
            return;
        _nameTimer.Stop();
        _nameTimer.Start();
    }

    partial void OnFileNameTextChanged(string value)
    {
        if (_filling)
            return;
        _fileNameTimer.Stop();
        _fileNameTimer.Start();
    }

    // Searched at each key, from the first letter: only the cards on screen are laid out (#78).
    partial void OnSearchTextChanged(string value)
    {
        if (IsLoaded)
            Rebuild();
    }

    // Saved as it is typed, and also on Enter or when the field is left. An empty name changes
    // nothing; the field gets the name back when the selection moves.
    public async Task CommitNameAsync()
    {
        _nameTimer.Stop();
        var name = EditName.Trim();
        var vocabulary = _catalog.Vocabulary;
        if (SelectedTag is { } tag && name.Length > 0 && name != vocabulary.Tag(tag).Name)
            await _tags.RenameTagAsync(tag, name);
        else if (SelectedBox is { } box && CanRename && name.Length > 0 && name != vocabulary.Box(box).Name)
            await _tags.RenameBoxAsync(box, name);
        else
            return;
        await LoadAsync();
    }

    // What the tag writes in filenames. Its own name's form, or nothing, means no text of its own.
    public async Task CommitFileNameAsync()
    {
        _fileNameTimer.Stop();
        if (SelectedTag is not { } tag)
            return;
        var name = _catalog.Vocabulary.Tag(tag).Name;
        var typed = FileNameText.Trim();
        string? wanted = typed.Length == 0 || typed == FileNameBuilder.ForFileName(name) ? null : typed;
        if (wanted == _catalog.FileNames.GetValueOrDefault(tag))
            return;
        await _tags.SetFileNameAsync(tag, wanted);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddTopLevelBoxAsync()
    {
        var box = await _tags.AddBoxAsync(null, Strings.NewBoxName, BoxRule.PickMany);
        await SelectAndRenameAsync(box: box);
    }

    // The "+" chip of a box card. Text typed in the session's tag box and not found becomes its name.
    private async Task AddTagAsync(BoxId box)
    {
        var name = HasPendingName ? PendingName : Strings.NewTagName;
        PendingName = string.Empty;
        var tag = await _tags.AddTagAsync(box, name);
        await SelectAndRenameAsync(tag: tag);
    }

    [RelayCommand]
    private async Task AddBoxUnderSelectedAsync()
    {
        if (SelectedTag is not { } tag)
            return;
        var box = await _tags.AddBoxAsync(tag, Strings.NewBoxName, BoxRule.PickMany);
        await SelectAndRenameAsync(box: box);
    }

    // Tags held by a tag directly sit in its unnamed pick-many box (spec §6).
    [RelayCommand]
    private async Task AddTagUnderSelectedAsync()
    {
        if (SelectedTag is not { } tag)
            return;
        var box = _catalog.Vocabulary.BoxesUnder(tag).FirstOrDefault(b => !b.IsNamed)?.Id
                  ?? await _tags.AddBoxAsync(tag, string.Empty, BoxRule.PickMany);
        await AddTagAsync(box);
    }

    [RelayCommand]
    private void CancelPendingName() => PendingName = string.Empty;

    // A game deleted here comes back in the list; one added leaves it.
    private async Task RefreshGamesToAddAsync() =>
        GamesToAdd = await _tags.GamesToAddAsync(_settings.Values.StarterTags.Games ?? []);

    partial void OnGameToAddChanged(StarterGame? value)
    {
        if (value is not null)
            _ = AddGameAsync(value);
    }

    private async Task AddGameAsync(StarterGame game)
    {
        var import = await _tags.AddGameAsync(game.Id, _settings.Values.StarterTags.Games ?? []);
        await _settings.ChangeAsync(s => s.StarterTags.Games = [.. import.ChosenGames]);
        TagFileMessage = import.Result.Problem is { } problem ? string.Format(Strings.TagFileProblem, problem)
            : string.Format(Strings.GameAdded, game.Name, import.Result.AddedTags);
        GameToAdd = null;
        await LoadAsync();
    }

    // Windows opens it with the app it uses for .json files.
    [RelayCommand]
    private void OpenTagFile() => _shell.OpenWithDefaultApp(_tags.TagFilePath);

    // "Add tags...": adds what is new in the file picked; nothing is removed or renamed (spec §6).
    [RelayCommand]
    private async Task ImportTagFileAsync()
    {
        if (await _dialogs.PickTagFileAsync(Strings.PickTagFileTitle, _tags.TagFolderPath) is not { } path)
            return;
        var result = await _tags.ImportTagFileAsync(path);
        TagFileMessage = result.Problem is { } problem ? string.Format(Strings.TagFileProblem, problem)
            : result.AddedTags > 0 ? string.Format(Strings.TagFileAdded, result.AddedTags)
            : Strings.TagFileNothingNew;
        await LoadAsync();
    }

    // "Reset tags...": the vocabulary becomes the file picked, after a warning and a backup.
    [RelayCommand]
    private async Task ResetTagsAsync()
    {
        if (await _dialogs.PickTagFileAsync(Strings.PickTagFileTitle, _tags.TagFolderPath) is not { } path)
            return;
        var answer = await _dialogs.ChooseAsync(Strings.ResetTagsTitle, string.Format(Strings.ResetTagsMessage, Path.GetFileName(path)),
            [(Strings.ResetTagsConfirm, true)]);
        if (answer != true)
            return;
        var result = await _tags.ResetFromFileAsync(path);
        TagFileMessage = result.Problem is { } problem ? string.Format(Strings.TagFileProblem, problem)
            : string.Format(Strings.TagFileReset, result.AddedTags, result.RetiredBoxesAndTags);
        SelectedTag = null;
        SelectedBox = null;
        _cards.Clear();
        await LoadAsync();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task MoveUpAsync() => MoveAsync(-1);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task MoveDownAsync() => MoveAsync(1);

    [RelayCommand]
    private async Task SetColourAsync(ColourChoice choice)
    {
        if (SelectedTag is not { } tag)
            return;
        await _tags.SetColourAsync(tag, choice.Colour);
        await LoadAsync();
    }

    [RelayCommand]
    private void StartHotkeyCapture()
    {
        Message = string.Empty;
        IsCapturingHotkey = SelectedTag is not null;
    }

    [RelayCommand]
    private async Task ClearHotkeyAsync()
    {
        if (SelectedTag is not { } tag)
            return;
        IsCapturingHotkey = false;
        await _tags.SetHotkeyAsync(tag, null);
        await LoadAsync();
    }

    // The library, filtered on the selected tag (#69 review); not while a session runs.
    [RelayCommand(CanExecute = nameof(CanFindClips))]
    private void FindClips()
    {
        if (SelectedTag is { } tag)
            _links.FindClips(tag);
    }

    private bool CanFindClips() => HasTagSelected && _links.CanFindClips;

    // A backup is taken before deleting (spec §10), and Ctrl+Z brings it back.
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteSelectedAsync()
    {
        if (SelectedTag is { } tag)
            await DeleteTagAsync(tag);
        else if (SelectedBox is { } box)
        {
            var count = await _tags.CountClipsInBoxAsync(box);
            var title = BoxTitle(_catalog.Vocabulary.Box(box));
            if (!await ConfirmAsync(string.Format(Strings.DeleteTagMessage, title, count)))
                return;
            await _tags.DeleteBoxAsync(box);
            TagFileMessage = string.Format(Strings.TagDeletedUndoHint, title);
            await LoadAsync();
        }
    }

    // The red badge of a chip, or Delete with a tag selected. A tag with others below it asks first,
    // since all of them go; a tag alone goes at once (#69 review).
    private async Task DeleteTagAsync(TagId tag)
    {
        var vocabulary = _catalog.Vocabulary;
        if (vocabulary.DescendantsOf(tag).Any() || vocabulary.BoxesUnder(tag).Any())
        {
            var count = await _tags.CountClipsBelowTagAsync(tag);
            if (!await ConfirmAsync(string.Format(Strings.DeleteWithChildrenMessage, vocabulary.Tag(tag).Name, count)))
                return;
        }
        await _tags.DeleteTagAsync(tag);
        TagFileMessage = string.Format(Strings.TagDeletedUndoHint, vocabulary.Tag(tag).Name);
        await LoadAsync();
    }

    private async Task<bool> ConfirmAsync(string message)
    {
        var answer = await _dialogs.ChooseAsync(Strings.DeleteTagTitle, message, [(Strings.Delete, true)]);
        return answer == true;
    }

    private async Task MoveAsync(int step)
    {
        if (SelectedTag is { } tag)
            await _tags.MoveTagAsync(tag, step);
        else if (SelectedBox is { } box)
            await _tags.MoveBoxAsync(box, step);
        await LoadAsync();
    }

    private async Task SelectAndRenameAsync(TagId? tag = null, BoxId? box = null)
    {
        SelectedTag = tag;
        SelectedBox = box;
        // What was just made shows, even when the search would leave it out.
        SearchText = string.Empty;
        await LoadAsync();
        NameFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    // Clicking the selected tag or box again unselects it, which closes the boxes under it (#81).
    private async Task SelectAsync(TagId? tag, BoxId? box)
    {
        if ((tag is not null && tag == SelectedTag) || (box is not null && box == SelectedBox))
            (tag, box) = (null, null);
        // A name being typed is saved before the selection moves on.
        await CommitNameAsync();
        await CommitFileNameAsync();
        IsCapturingHotkey = false;
        Message = string.Empty;
        SelectedTag = tag;
        SelectedBox = box;
        OpenCards(Boxes, _cards);
        SyncRows();
        ShowSelection();
    }

    private void ShowSelection()
    {
        foreach (var card in AllCards())
        {
            card.IsSelected = card.Id == SelectedBox;
            foreach (var node in card.Tags)
                node.IsSelected = node.Id == SelectedTag;
        }
        var vocabulary = _catalog.Vocabulary;
        var shown = SelectedTag?.Value ?? SelectedBox?.Value;
        var refill = shown != _shownNode;
        _shownNode = shown;
        _filling = true;
        try
        {
            if (SelectedTag is { } tag)
            {
                var name = vocabulary.Tag(tag).Name;
                if (refill)
                {
                    EditName = name;
                    FileNameText = _catalog.FileNameOf(tag);
                }
                CanRename = true;
                SelectedPath = string.Join(PathSeparator, vocabulary.PathOf(tag));
                SelectedHotkey = _catalog.Hotkeys.TryGetValue(tag, out var key) ? HotkeyLabels.Short(key) : Strings.NoHotkey;
                FindClipsTip = string.Format(Strings.FindClipsTip, _catalog.Usage.GetValueOrDefault(tag));
                FileNameDefault = FileNameBuilder.ForFileName(name);
            }
            else if (SelectedBox is { } box)
            {
                var selected = vocabulary.Box(box);
                if (refill)
                    EditName = selected.Name;
                CanRename = selected.IsNamed;
                SelectedPath = BoxTitle(selected);
                SelectedHotkey = FindClipsTip = FileNameText = FileNameDefault = string.Empty;
            }
            else
            {
                EditName = SelectedPath = SelectedHotkey = FindClipsTip = FileNameText = FileNameDefault = string.Empty;
                CanRename = false;
            }
        }
        finally
        {
            _filling = false;
        }
        FindClipsCommand.NotifyCanExecuteChanged();
    }

    // The selected tag and the tags above it, or the tags above the selected box: their boxes are open.
    private HashSet<TagId> PathToSelection()
    {
        var vocabulary = _catalog.Vocabulary;
        var start = SelectedTag ?? (SelectedBox is { } box ? vocabulary.Box(box).ParentTag : null);
        return start is { } tag ? vocabulary.AncestorsOf(tag).Prepend(tag).ToHashSet() : [];
    }

    // Opens the boxes under the tags on the path to the selection, one level at a time (#81); while
    // searching, under every tag shown. Cards already open stay as they are, so a click only creates
    // what was not on screen yet.
    private void OpenCards(IEnumerable<BoxCardViewModel> cards, Dictionary<BoxId, BoxCardViewModel> previous)
    {
        var vocabulary = _catalog.Vocabulary;
        var path = _search is null ? PathToSelection() : null;
        foreach (var card in cards)
        {
            var open = card.Tags.Where(t => t.HasBoxes && (path?.Contains(t.Id) ?? vocabulary.BoxesUnder(t.Id).Any(Shows))).ToList();
            foreach (var node in card.Tags)
                node.IsOpen = open.Contains(node);
            // Without a search only one tag of a card is on the path.
            var wanted = open.SelectMany(t => vocabulary.BoxesUnder(t.Id).Where(Shows))
                .Select(b => Card(b, previous)).ToList();
            if (!wanted.SequenceEqual(card.OpenBoxes))
                card.OpenBoxes = wanted;
            OpenCards(card.OpenBoxes, previous);
        }
    }

    // Lays the open cards out as rows, keeping the rows that did not change so their controls stay.
    private void SyncRows()
    {
        var previous = Rows.OfType<CardRow>().ToDictionary(r => (r.Card, r is CardTopRow));
        var wanted = new List<object>();
        AddRows(Boxes, []);
        _addBoxRow ??= new AddBoxRow(AddTopLevelBoxCommand);
        wanted.Add(_addBoxRow);
        Sync(Rows, wanted);
        return;

        void AddRows(IEnumerable<BoxCardViewModel> cards, IReadOnlyList<BoxCardViewModel> around)
        {
            var depth = around.Count;
            var shells = around.Select((card, level) => new CardShell(card, Inset(level))).ToList();
            foreach (var card in cards)
            {
                wanted.Add(Reuse(card, top: true, around) ?? new CardTopRow(card, shells, Inset(depth)));
                AddRows(card.OpenBoxes, [.. around, card]);
                wanted.Add(Reuse(card, top: false, around) ?? new CardBottomRow(card, shells, Inset(depth)));
            }
        }

        // A row is kept when it shows the same card inside the same cards.
        CardRow? Reuse(BoxCardViewModel card, bool top, IReadOnlyList<BoxCardViewModel> around) =>
            previous.TryGetValue((card, top), out var row) && row.Around.Select(s => s.Card).SequenceEqual(around) ? row : null;

        static Thickness Inset(int level) => new(level * NestedLeft, 0, level * NestedRight, 0);
    }

    private bool Shows(Box box) => _search is not { } search || search.Boxes.Contains(box.Id);

    // Only the box and its chips: the boxes under its tags are made when they open (#81). The card
    // of the last build is used again when it shows the same.
    private BoxCardViewModel Card(Box box, Dictionary<BoxId, BoxCardViewModel> previous)
    {
        var vocabulary = _catalog.Vocabulary;
        var tags = vocabulary.TagsIn(box.Id).Where(t => _search is not { } search || search.Tags.Contains(t.Id)).ToList();
        var title = _search is not null && box.ParentTag is { } parent && box.IsNamed
            ? vocabulary.Tag(parent).Name + PathSeparator + box.Name
            : BoxTitle(box);
        var signature = string.Join(SignatureSeparator, tags.Select(t => string.Join(SignatureSeparator, t.Id.Value, t.Name,
                _catalog.Colours.GetValueOrDefault(t.Id), _catalog.Hotkeys.GetValueOrDefault(t.Id),
                vocabulary.BoxesUnder(t.Id).Any(), _search?.Matches.Contains(t.Id))))
            + SignatureSeparator + title + SignatureSeparator + box.Rule + SignatureSeparator + box.Required;
        if (previous.TryGetValue(box.Id, out var kept) && kept.Signature == signature)
        {
            _cards[box.Id] = kept;
            return kept;
        }
        var nodes = tags.Select(tag => new TagNodeViewModel(tag,
            _catalog.Colours.GetValueOrDefault(tag.Id), _catalog.Hotkeys.GetValueOrDefault(tag.Id),
            vocabulary.BoxesUnder(tag.Id).Any(), _search?.Matches.Contains(tag.Id) ?? false,
            new AsyncRelayCommand(() => SelectAsync(tag.Id, null)), new AsyncRelayCommand(() => DeleteTagAsync(tag.Id)))).ToList();
        var card = new BoxCardViewModel(box, title, signature, nodes, new AsyncRelayCommand(() => SelectAsync(null, box.Id)),
            new AsyncRelayCommand(() => AddTagAsync(box.Id)), changed => _ = SaveRulesAsync(changed));
        _cards[box.Id] = card;
        return card;
    }

    private async Task SaveRulesAsync(BoxCardViewModel card)
    {
        await _tags.SetBoxRuleAsync(card.Id, card.IsPickOne ? BoxRule.PickOne : BoxRule.PickMany, card.IsRequired);
        await LoadAsync();
    }

    private string BoxTitle(Box box) => box.IsNamed
        ? box.Name
        : string.Format(Strings.DirectlyUnderTag, box.ParentTag is { } parent ? _catalog.Vocabulary.Tag(parent).Name : string.Empty);

    private IEnumerable<BoxCardViewModel> AllCards()
    {
        var pending = new Stack<BoxCardViewModel>(Boxes);
        while (pending.TryPop(out var card))
        {
            yield return card;
            foreach (var child in card.OpenBoxes)
                pending.Push(child);
        }
    }

    // Brings the collection to the wanted list with as few changes as possible, so the cards that
    // stay are not made again on screen.
    private static void Sync<T>(ObservableCollection<T> items, IReadOnlyList<T> wanted) where T : class
    {
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(items[i]))
                items.RemoveAt(i);
        }
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = items.IndexOf(wanted[i]);
            if (at == i)
                continue;
            if (at >= 0)
                items.Move(at, i);
            else
                items.Insert(i, wanted[i]);
        }
    }
}
