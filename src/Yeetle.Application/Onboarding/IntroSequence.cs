namespace Yeetle.Application.Onboarding;

// The tips of the guided first session (#109), in order. The names are saved in settings.json.
public enum IntroTip
{
    Keep,
    Yeet,
    Tag,
    CarriedTags,
    Timeline,
    Stop,
    Commit,
    Home,
    ExplorerFilters,
    ExplorerSessions,
}

// Where a tip can show: the screen the user is on.
public enum IntroPlace
{
    None,
    Session,
    Summary,
    Home,
    Explorer,
}

// What the session screen shows now, for the tips that depend on it.
public sealed record IntroContext(int ClipCount = 0, bool ArrivedWithTags = false, bool StickyTags = true);

// The order of the intro tips and which one shows (#108, #109). Each tip shows once, on its own
// screen, after every tip of an earlier screen; doing a later thing first counts the earlier tips
// of that screen as done; a tip that cannot apply (a one-clip session has no next clip) is passed.
// Pure: the caller saves Seen and Skipped.
public sealed class IntroSequence(IEnumerable<IntroTip> seen, bool skipped)
{
    private static readonly IReadOnlyList<IntroTip> Order = Enum.GetValues<IntroTip>();

    private readonly HashSet<IntroTip> _seen = [.. seen];

    public IReadOnlySet<IntroTip> Seen => _seen;

    public bool Skipped { get; private set; } = skipped;

    public bool IsOver => Skipped || Order.All(_seen.Contains);

    public static IntroPlace PlaceOf(IntroTip tip) => tip switch
    {
        IntroTip.Commit => IntroPlace.Summary,
        IntroTip.Home => IntroPlace.Home,
        IntroTip.ExplorerFilters or IntroTip.ExplorerSessions => IntroPlace.Explorer,
        _ => IntroPlace.Session,
    };

    // Tips with nothing to do but read: they move on with "Got it".
    public static bool IsGotIt(IntroTip tip) => tip is IntroTip.CarriedTags or IntroTip.Timeline or IntroTip.Stop
        or IntroTip.Home or IntroTip.ExplorerFilters or IntroTip.ExplorerSessions;

    // The tip to show on this screen now, or null. Tips that can never apply here are passed for good.
    public IntroTip? Current(IntroPlace place, IntroContext context)
    {
        if (Skipped)
            return null;
        foreach (var tip in Order)
        {
            if (_seen.Contains(tip))
                continue;
            if (PlaceOf(tip) != place)
                return null;
            switch (Applies(tip, context))
            {
                case Fit.Show:
                    return tip;
                case Fit.Pass:
                    _seen.Add(tip);
                    continue;
                default:
                    return null;
            }
        }
        return null;
    }

    // The user did what the tip is about (or pressed Got it): it and the earlier tips of its screen
    // are done. True when something changed.
    public bool Done(IntroTip tip)
    {
        if (Skipped)
            return false;
        var changed = false;
        foreach (var earlier in Order.TakeWhile(t => t <= tip).Where(t => PlaceOf(t) == PlaceOf(tip)))
            changed |= _seen.Add(earlier);
        return changed;
    }

    public void Skip() => Skipped = true;

    // "Replay the intro" (Settings): every tip again.
    public void Replay()
    {
        _seen.Clear();
        Skipped = false;
    }

    private enum Fit
    {
        Show,
        Wait,
        Pass,
    }

    private static Fit Applies(IntroTip tip, IntroContext context) => tip switch
    {
        // Both need a second clip: passed in a session of one clip.
        IntroTip.CarriedTags when context.ClipCount == 1 || !context.StickyTags => Fit.Pass,
        IntroTip.CarriedTags => context.ArrivedWithTags ? Fit.Show : Fit.Wait,
        IntroTip.Timeline when context.ClipCount == 1 => Fit.Pass,
        _ when PlaceOf(tip) == IntroPlace.Session && context.ClipCount == 0 => Fit.Wait,
        _ => Fit.Show,
    };
}
