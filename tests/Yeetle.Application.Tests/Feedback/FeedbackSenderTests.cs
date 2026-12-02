using Yeetle.Application.Feedback;

namespace Yeetle.Application.Tests.Feedback;

// The Report form without a server: GitHub's own form, filled in (#119).
public class FeedbackSenderTests
{
    private static FeedbackReport Report(string message) => new(FeedbackKind.Bug, "Sound & video", message, "0.0.2", "10.0");

    [Fact]
    public void The_form_is_filled_in_and_escaped()
    {
        var result = FeedbackSender.InBrowser(Report("It's broken?"));

        Assert.StartsWith("https://github.com/Zilounay/Yeetle/issues/new?title=%5BBug%5D%20Sound%20%26%20video&body=It%27s%20broken%3F", result.BrowserUrl);
        Assert.False(result.NeedsPaste);
    }

    [Fact]
    public void A_message_too_long_for_a_link_is_left_to_paste()
    {
        var result = FeedbackSender.InBrowser(Report(new string('é', 1000)));

        Assert.True(result.NeedsPaste);
        Assert.True(result.BrowserUrl!.Length < 2000);
    }
}
