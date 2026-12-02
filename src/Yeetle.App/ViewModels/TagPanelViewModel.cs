using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Tagging;

namespace Yeetle.App.ViewModels;

// A chip stays on screen from one change to the next: only its state is updated (#78).
public sealed partial class ChipViewModel(Chip chip, string? colour, ICommand toggle) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected = chip.IsSelected;

    [ObservableProperty]
    private bool _isCarriedOver = chip.IsCarriedOver;

    public IBrush? ColourBrush { get; } = TagColours.Brush(colour);
    public bool HasColour => ColourBrush is not null;
    public TagId Tag { get; } = chip.Tag;
    public string Name { get; } = chip.Name;
    public string? Hotkey { get; } = chip.Hotkey is { } key ? HotkeyLabels.Short(key) : null;
    public bool HasHotkey => Hotkey is not null;
    public ICommand Toggle { get; } = toggle;

    public void Update(Chip state)
    {
        IsSelected = state.IsSelected;
        IsCarriedOver = state.IsCarriedOver;
    }
}

public sealed partial class ChipGroupViewModel(BoxId box, string title, bool showRequiredWarning, IReadOnlyList<ChipViewModel> chips)
    : ObservableObject
{
    [ObservableProperty]
    private bool _showRequiredWarning = showRequiredWarning;

    public BoxId Box { get; } = box;
    public string Title { get; } = title;
    public IReadOnlyList<ChipViewModel> Chips { get; } = chips;

    // True when this group shows the same tags, in the same order, as the fresh one.
    public bool Matches(ChipGroup group) =>
        group.Box.Id == Box && group.Chips.Select(c => c.Tag).SequenceEqual(Chips.Select(c => c.Tag));
}

public sealed record TagSuggestion(TagId Tag, string Path);

// The Tags panel of the session screen (spec §5, §6, layout from #9): one group per visible box,
// tag hotkeys, and the T type-to-tag box.
public sealed partial class TagPanelViewModel : ViewModelBase
{
    private const string PathSeparator = " › ";
    private const string RuleSeparator = " · ";

    private readonly LoadedSettings _settings;
    private readonly IDialogs _dialogs;
    private readonly List<(Hotkey Key, TagId Tag)> _tagKeys = [];
    private IClipEditing? _session;
    // The catalog the groups on screen were made from.
    private TagCatalog? _groupsCatalog;

    [ObservableProperty]
    private bool _isTyping;

    [ObservableProperty]
    private string _typedText = string.Empty;

    [ObservableProperty]
    private TagSuggestion? _selectedSuggestion;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private bool _hasCarriedOver;

    // Yeetle pre-tagged the clip (#127): its tags look carried over, with their own hint.
    [ObservableProperty]
    private bool _hasAuto;

    [ObservableProperty]
    private bool _isEmpty;

    // The tags on the clip, in box order: shown over the video in theatre mode (#95).
    [ObservableProperty]
    private IReadOnlyList<ChipViewModel> _selectedChips = [];

    // The clip's decision, shown as the first chip in its colour when it is Kept or Yeeted: a clip
    // opened from the Explorer, or one gone back to in a session (#69 review).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDecision), nameof(IsKept), nameof(IsYeeted), nameof(DecisionText))]
    private Decision _decision;

    public bool HasDecision => Decision != Decision.New;
    public bool IsKept => Decision == Decision.Kept;
    public bool IsYeeted => Decision == Decision.Yeeted;
    public string DecisionText => Decision == Decision.Yeeted ? Strings.DecisionYeeted : Strings.BadgeKept;

    // Set by a clip opened from the Explorer: a click on the decision chip turns Kept into Yeeted and
    // back. A session has no such click: Keep and Yeet are its buttons.
    public Action? SwitchDecision
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged(nameof(CanSwitchDecision));
        }
    }

    public bool CanSwitchDecision => SwitchDecision is not null;

    [RelayCommand]
    private void ClickDecision() => SwitchDecision?.Invoke();

    // Set when Keep was refused because a visible required box is empty; cleared by any change.
    private bool _showRequiredWarning;

    // Tag keys that clash with an action; shown for as long as the session runs.
    private string _hotkeyProblems = string.Empty;

    public TagPanelViewModel(LoadedSettings settings, IDialogs dialogs)
    {
        _dialogs = dialogs;
        _settings = settings;
    }

    public ObservableCollection<ChipGroupViewModel> Groups { get; } = [];

    public ObservableCollection<TagSuggestion> Suggestions { get; } = [];

    public void Attach(IClipEditing? session)
    {
        _session = session;
        _tagKeys.Clear();
        _hotkeyProblems = string.Empty;
        IsTyping = false;
        if (session is not null)
        {
            // Read now, not once: action keys can change in Settings (#20).
            var actionKeys = _settings.Values.Hotkeys.Values.SelectMany(k => k).Select(Normalize)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var clashes = new List<string>();
            foreach (var (tag, text) in session.Catalog.Hotkeys)
            {
                if (actionKeys.Contains(Normalize(text)) || Hotkey.Parse(text) is not { } key)
                    clashes.Add(string.Format(Strings.TagHotkeyClash, text, session.Catalog.Vocabulary.Tag(tag).Name));
                else
                    _tagKeys.Add((key, tag));
            }
            _hotkeyProblems = string.Join(Environment.NewLine, clashes);
        }
        ShowMessage(string.Empty);
        Refresh();
    }

    public void ShowRequiredWarning()
    {
        _showRequiredWarning = true;
        Refresh();
    }

    // Called after every change in the session. Groups and chips already on screen are kept and
    // only their state changes: rebuilding a few hundred chips on each click froze the window (#78).
    public void Refresh()
    {
        if (_session?.CurrentReview is not { } review)
        {
            Groups.Clear();
            _groupsCatalog = null;
            SelectedChips = [];
            Decision = Decision.New;
            return;
        }
        Decision = review.Decision;
        var catalog = _session.Catalog;
        // Another catalog (Tag Manager changes) may bring other names, colours or hotkeys.
        if (!ReferenceEquals(catalog, _groupsCatalog))
            Groups.Clear();
        _groupsCatalog = catalog;
        var wanted = TagChips.For(catalog, review.Tags, review.CarriedOver.Union(review.Auto)).Select(group =>
        {
            var warning = _showRequiredWarning && group.IsMissingRequired;
            if (Groups.FirstOrDefault(g => g.Matches(group)) is { } kept)
            {
                kept.ShowRequiredWarning = warning;
                foreach (var (chip, state) in kept.Chips.Zip(group.Chips))
                    chip.Update(state);
                return kept;
            }
            var chips = group.Chips.Select(c =>
                new ChipViewModel(c, catalog.Colours.GetValueOrDefault(c.Tag), new RelayCommand(() => Toggle(c.Tag)))).ToList();
            return new ChipGroupViewModel(group.Box.Id, Title(group), warning, chips);
        }).ToList();
        Sync(Groups, wanted);
        SelectedChips = Groups.SelectMany(g => g.Chips).Where(c => c.IsSelected).ToList();
        HasCarriedOver = !review.CarriedOver.IsEmpty;
        HasAuto = !review.Auto.IsEmpty;
        IsEmpty = catalog.Vocabulary.InManagerOrder.Count == 0;
    }

    // Brings the collection to the wanted list with as few changes as possible, so the controls of
    // the items that stay are not created again.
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

    // After a language switch (#20): the box titles are made again.
    public void Relocalize()
    {
        _groupsCatalog = null;
        Refresh();
    }

    public void ClearRequiredWarning() => _showRequiredWarning = false;

    // A tag hotkey toggles that tag on the current clip.
    public ICommand? FindTagCommand(KeyPress press)
    {
        if (_session?.CurrentReview is null)
            return null;
        foreach (var (hotkey, tag) in _tagKeys)
        {
            if (hotkey.Matches(press))
                return new RelayCommand(() => Toggle(tag));
        }
        return null;
    }

    [RelayCommand]
    private void OpenTypeTag()
    {
        if (_session?.CurrentReview is null)
            return;
        TypedText = string.Empty;
        IsTyping = true;
    }

    // Enter: applies the highlighted suggestion, the first one when none is. Without a match the Tag
    // Manager opens with the text ready as a new tag (spec §6).
    [RelayCommand]
    private void ApplyTyped()
    {
        if ((SelectedSuggestion ?? Suggestions.FirstOrDefault()) is { } suggestion)
        {
            if (_session?.CurrentReview is { } review && !review.Tags.Contains(suggestion.Tag))
                _session.SelectTag(suggestion.Tag);
        }
        else if (TypedText.Trim().Length > 0)
        {
            _dialogs.ShowTagManager(TypedText.Trim());
        }
        CloseTyping();
    }

    // Whatever was typed is dropped, with its message.
    [RelayCommand]
    private void CloseTyping()
    {
        IsTyping = false;
        ShowMessage(string.Empty);
    }

    public void MoveSuggestion(int step)
    {
        if (Suggestions.Count == 0)
            return;
        var index = SelectedSuggestion is { } current ? Suggestions.IndexOf(current) : -1;
        SelectedSuggestion = Suggestions[Math.Clamp(index + step, 0, Suggestions.Count - 1)];
    }

    partial void OnTypedTextChanged(string value)
    {
        Suggestions.Clear();
        if (_session is not { } session)
            return;
        var vocabulary = session.Catalog.Vocabulary;
        foreach (var tag in TagSearch.Find(vocabulary, value))
            Suggestions.Add(new TagSuggestion(tag, string.Join(PathSeparator, vocabulary.PathOf(tag))));
        SelectedSuggestion = Suggestions.FirstOrDefault();
        ShowMessage(Suggestions.Count == 0 && value.Trim().Length > 0 ? string.Format(Strings.NoTagMatch, value.Trim()) : string.Empty);
    }

    private void ShowMessage(string typing) =>
        Message = string.Join(Environment.NewLine, new[] { _hotkeyProblems, typing }.Where(m => m.Length > 0));

    private void Toggle(TagId tag)
    {
        if (_session?.CurrentReview is not { } review)
            return;
        if (review.Tags.Contains(tag))
            _session.DeselectTag(tag);
        else
            _session.SelectTag(tag);
    }

    private static string Title(ChipGroup group)
    {
        var rule = group.Box.Rule == BoxRule.PickOne ? Strings.RulePickOne : Strings.RulePickMany;
        var title = string.Join(PathSeparator, group.Path) + RuleSeparator + rule;
        return group.Box.Required ? title + RuleSeparator + Strings.RuleRequired : title;
    }

    // "Ctrl + M" and "Ctrl+M" are the same key.
    private static string Normalize(string key) => string.Concat(key.Where(c => !char.IsWhiteSpace(c)));
}
