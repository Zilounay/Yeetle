using Yeetle.Application.Statistics;

namespace Yeetle.Application.Tests.Statistics;

// Every 30 days or every 100 clips, more than 5 days apart (#21).
public class SupportPromptTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 20, 0, 0);

    [Theory]
    [InlineData(29, null, 99, null)]
    [InlineData(30, null, 0, SupportReason.Days)]
    [InlineData(0, null, 100, SupportReason.Clips)]
    [InlineData(90, 5, 500, null)]
    [InlineData(90, 6, 100, SupportReason.Clips)]
    [InlineData(90, 6, 99, null)]
    [InlineData(90, 30, 0, SupportReason.Days)]
    public void Asks_at_the_right_time(int daysSinceFirstUse, int? daysSinceAsked, long clips, SupportReason? reason)
    {
        Assert.Equal(reason, SupportPrompt.Due(Now, Now.AddDays(-daysSinceFirstUse),
            daysSinceAsked is { } days ? Now.AddDays(-days) : null, clips));
    }
}
