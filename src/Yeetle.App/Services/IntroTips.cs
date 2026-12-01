using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.Application.Onboarding;
using Yeetle.Application.Settings;

namespace Yeetle.App.Services;

// The intro tips (#108, #109): which one shows, its text and the control it is about. One for the
// app, like Loc, since every window draws the spotlight of the same tip (Controls/SpotlightLayer).
// Progress is saved in settings.json at once, so a restart resumes at the same tip.
public sealed partial class IntroTips : ObservableObject
{
    // The control a tip is about, set on it with Spotlight.Target in the views.
    public const string KeepTarget = "keep";
    public const string YeetTarget = "yeet";
    public const string TagsTarget = "tags";
    public const string TimelineTarget = "timeline";
    public const string StopTarget = "stop";
    public const string CommitTarget = "commit";
    public const string HomeTarget = "home";
    public const string FiltersTarget = "filters";
    public const string SessionsTarget = "sessions";

    private SettingsService? _settings;
    private IntroSequence _sequence = new([], skipped: true);
    private IntroPlace _place;
    private IntroContext _context = new();

    public static IntroTips Instance { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(Target), nameof(HasGotIt))]
    private IntroTip? _current;

    [ObservableProperty]
    private string _text = string.Empty;

    // "Skip the intro?" is being asked in the bubble.
    [ObservableProperty]
    private bool _isConfirmingSkip;

    public bool IsShown => Current is not null;

    public string? Target => Current is { } tip ? TargetOf(tip) : null;

    public bool HasGotIt => Current is { } tip && IntroSequence.IsGotIt(tip);

    // At start, once the settings are loaded. Until then no tip shows.
    public void Attach(SettingsService settings)
    {
        // Off for now (OnboardingSwitch): the sequence stays skipped, so no tip ever shows.
        if (!OnboardingSwitch.Enabled)
            return;
        _settings = settings;
        var onboarding = settings.Values.Onboarding;
        _sequence = new IntroSequence(onboarding.TipsSeen.Select(Parse).OfType<IntroTip>(), onboarding.IntroSkipped);
        Loc.Instance.Changed += (_, _) => Refresh();
        settings.Changed += (_, _) => Refresh();
    }

    public void SetPlace(IntroPlace place)
    {
        if (_place == place)
            return;
        _place = place;
        IsConfirmingSkip = false;
        Refresh();
    }

    public void SetContext(IntroContext context)
    {
        _context = context with { StickyTags = _settings?.Values.Review.StickyTags ?? true };
        Refresh();
    }

    // The user did what a tip is about.
    public void Done(IntroTip tip)
    {
        if (_sequence.Done(tip))
            Save();
        Refresh();
    }

    // "Replay the intro" in Settings.
    public void Replay()
    {
        if (!OnboardingSwitch.Enabled)
            return;
        _sequence.Replay();
        Save();
        Refresh();
    }

    [RelayCommand]
    private void GotIt()
    {
        if (Current is { } tip)
            Done(tip);
    }

    [RelayCommand]
    private void AskSkip() => IsConfirmingSkip = true;

    [RelayCommand]
    private void CancelSkip() => IsConfirmingSkip = false;

    [RelayCommand]
    private void Skip()
    {
        IsConfirmingSkip = false;
        _sequence.Skip();
        Save();
        Refresh();
    }

    private void Refresh()
    {
        var tip = _sequence.Current(_place, _context);
        Text = tip is { } shown ? TextOf(shown) : string.Empty;
        Current = tip;
    }

    private void Save()
    {
        var seen = _sequence.Seen.Select(t => t.ToString()).ToList();
        var skipped = _sequence.Skipped;
        _ = _settings?.ChangeAsync(s =>
        {
            s.Onboarding.TipsSeen = seen;
            s.Onboarding.IntroSkipped = skipped;
        });
    }

    private static IntroTip? Parse(string name) => Enum.TryParse<IntroTip>(name, out var tip) ? tip : null;

    private static string TargetOf(IntroTip tip) => tip switch
    {
        IntroTip.Keep => KeepTarget,
        IntroTip.Yeet => YeetTarget,
        IntroTip.Tag or IntroTip.CarriedTags => TagsTarget,
        IntroTip.Timeline => TimelineTarget,
        IntroTip.Stop => StopTarget,
        IntroTip.Commit => CommitTarget,
        IntroTip.Home => HomeTarget,
        IntroTip.ExplorerFilters => FiltersTarget,
        _ => SessionsTarget,
    };

    // The keys come from the user's settings (#20), not from the defaults.
    private string TextOf(IntroTip tip) => tip switch
    {
        IntroTip.Keep => string.Format(Strings.IntroKeep, KeyOf(HotkeyActions.Keep)),
        IntroTip.Yeet => string.Format(Strings.IntroYeet, KeyOf(HotkeyActions.Yeet)),
        IntroTip.Tag => Strings.IntroTag,
        IntroTip.CarriedTags => Strings.IntroCarriedTags,
        IntroTip.Timeline => Strings.IntroTimeline,
        IntroTip.Stop => Strings.IntroStop,
        IntroTip.Commit => Strings.IntroCommit,
        IntroTip.Home => Strings.IntroHome,
        IntroTip.ExplorerFilters => Strings.IntroFilters,
        _ => Strings.IntroSessions,
    };

    private string KeyOf(string action) =>
        _settings?.Values.Hotkeys.GetValueOrDefault(action)?.FirstOrDefault() ?? string.Empty;
}
