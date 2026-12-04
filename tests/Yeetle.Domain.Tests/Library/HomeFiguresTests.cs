using Yeetle.Domain.Library;
using Yeetle.Domain.Tagging;
using static Yeetle.Domain.Tests.Tagging.SampleVocabulary;

namespace Yeetle.Domain.Tests.Library;

public class HomeFiguresTests
{
    // A Thursday.
    private static readonly DateOnly Today = new(2026, 12, 3);

    [Fact]
    public void Weeks_start_on_monday_and_end_with_the_current_one()
    {
        var weeks = HomeFigures.PerWeek(
        [
            new DateTime(2026, 11, 30, 9, 0, 0), // Monday of this week
            new DateTime(2026, 12, 3, 23, 0, 0), // today
            new DateTime(2026, 11, 29, 23, 59, 0), // Sunday: last week
        ], Today);

        Assert.Equal(HomeFigures.Weeks, weeks.Count);
        Assert.Equal(new WeekCount(new DateOnly(2026, 11, 30), 2), weeks[^1]);
        Assert.Equal(new WeekCount(new DateOnly(2026, 11, 23), 1), weeks[^2]);
    }

    [Fact]
    public void Weeks_without_clips_count_zero_and_older_ones_are_left_out()
    {
        var weeks = HomeFigures.PerWeek([new DateTime(2026, 1, 5), new DateTime(2026, 10, 12)], Today);

        Assert.Equal(new DateOnly(2026, 10, 12), weeks[0].Monday);
        Assert.Equal(1, weeks[0].Clips);
        Assert.Equal(1, weeks.Sum(w => w.Clips));
    }

    [Fact]
    public void Review_time_divides_the_length_by_the_speed() =>
        Assert.Equal(TimeSpan.FromMinutes(9), HomeFigures.ReviewTime(TimeSpan.FromMinutes(18), 2));

    [Fact]
    public void Top_tags_come_most_kept_first_then_by_name_without_deleted_tags()
    {
        var counts = new Dictionary<TagId, int> { [Mirage] = 3, [Dust2] = 3, [Cs2] = 5, [new TagId(999)] = 9, [Awp] = 0 };

        var top = HomeFigures.TopTags(counts, Create(), take: 2);

        Assert.Equal(["Counter-Strike 2", "Dust2"], top.Select(t => t.Name));
    }
}
