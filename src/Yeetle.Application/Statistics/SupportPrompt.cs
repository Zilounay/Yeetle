namespace Yeetle.Application.Statistics;

// Why the support question is asked now.
public enum SupportReason
{
    Days,
    Clips,
}

// When Yeetle asks for support (#21, ZiL 2026-12-03): every 30 days or every 100 clips decided,
// whichever comes first, with more than 5 days between two questions.
public static class SupportPrompt
{
    public const int EveryDays = 30;
    public const int EveryClips = 100;
    private const int MinDaysBetween = 5;

    // lastAsked is null when it was never asked; then the days count from the first use.
    public static SupportReason? Due(DateTime now, DateTime firstUse, DateTime? lastAsked, long clipsSince)
    {
        if (lastAsked is { } last && now - last <= TimeSpan.FromDays(MinDaysBetween))
            return null;
        if (clipsSince >= EveryClips)
            return SupportReason.Clips;
        return now - (lastAsked ?? firstUse) >= TimeSpan.FromDays(EveryDays) ? SupportReason.Days : null;
    }
}
