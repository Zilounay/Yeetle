using Yeetle.Domain.Tagging;

namespace Yeetle.Domain.Library;

// One bar of the home's "Clips reviewed per week" card (#96): the week's Monday and its count.
public sealed record WeekCount(DateOnly Monday, int Clips);

// One row of the home's "Most used tags" card (#96).
public sealed record TagCount(TagId Tag, string Name, int Clips);

// The arithmetic behind the home dashboard (#96, decided in #63).
public static class HomeFigures
{
    // Eight weeks fit the card and show a trend without old weeks drowning it.
    public const int Weeks = 8;

    // How long reviewing clips this long takes at the default speed.
    public static TimeSpan ReviewTime(TimeSpan duration, double speed) => speed > 0 ? duration / speed : duration;

    // The clips decided in each of the last weeks, oldest first, the current week last. Weeks start on
    // Monday; a week without clips counts 0.
    public static IReadOnlyList<WeekCount> PerWeek(IEnumerable<DateTime> reviewedAt, DateOnly today, int weeks = Weeks)
    {
        var thisMonday = MondayOf(today);
        var first = thisMonday.AddDays(-7 * (weeks - 1));
        var counts = reviewedAt.Select(at => MondayOf(DateOnly.FromDateTime(at)))
            .Where(monday => monday >= first && monday <= thisMonday)
            .GroupBy(monday => monday)
            .ToDictionary(g => g.Key, g => g.Count());
        return Enumerable.Range(0, weeks).Select(i => first.AddDays(7 * i))
            .Select(monday => new WeekCount(monday, counts.GetValueOrDefault(monday)))
            .ToList();
    }

    // The tags on the most kept clips, most first, then by name. Tags no longer in the vocabulary
    // (deleted in the Tag Manager) are left out.
    public static IReadOnlyList<TagCount> TopTags(IReadOnlyDictionary<TagId, int> keptPerTag, TagVocabulary vocabulary, int take)
    {
        var live = vocabulary.InManagerOrder.ToHashSet();
        return keptPerTag.Where(p => p.Value > 0 && live.Contains(p.Key))
            .Select(p => new TagCount(p.Key, vocabulary.Tag(p.Key).Name, p.Value))
            .OrderByDescending(t => t.Clips)
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(take)
            .ToList();
    }

    private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}
