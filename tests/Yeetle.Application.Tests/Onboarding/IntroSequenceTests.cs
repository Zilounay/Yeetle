using Yeetle.Application.Onboarding;

namespace Yeetle.Application.Tests.Onboarding;

// The order of the intro tips (#108, #109).
public class IntroSequenceTests
{
    private static readonly IntroContext Session = new(ClipCount: 5);

    [Fact]
    public void The_tips_start_with_Keep_in_a_session_and_nowhere_else()
    {
        var intro = new IntroSequence([], skipped: false);

        Assert.Equal(IntroTip.Keep, intro.Current(IntroPlace.Session, Session));
        Assert.Null(intro.Current(IntroPlace.Explorer, new IntroContext()));
        Assert.Null(intro.Current(IntroPlace.Home, new IntroContext()));
    }

    [Fact]
    public void Doing_the_thing_moves_to_the_next_tip()
    {
        var intro = new IntroSequence([], skipped: false);

        intro.Done(IntroTip.Keep);

        Assert.Equal(IntroTip.Yeet, intro.Current(IntroPlace.Session, Session));
    }

    [Fact]
    public void Doing_a_later_thing_first_counts_the_earlier_tips_of_that_screen()
    {
        var intro = new IntroSequence([], skipped: false);

        intro.Done(IntroTip.Yeet);

        Assert.Contains(IntroTip.Keep, intro.Seen);
        Assert.Equal(IntroTip.Tag, intro.Current(IntroPlace.Session, Session));
    }

    [Fact]
    public void Carried_tags_wait_for_the_next_clip_with_tags()
    {
        var intro = new IntroSequence([IntroTip.Keep, IntroTip.Yeet, IntroTip.Tag], skipped: false);

        Assert.Null(intro.Current(IntroPlace.Session, Session));
        Assert.Equal(IntroTip.CarriedTags, intro.Current(IntroPlace.Session, Session with { ArrivedWithTags = true }));
    }

    [Fact]
    public void A_session_of_one_clip_passes_the_tips_that_need_a_second()
    {
        var intro = new IntroSequence([IntroTip.Keep, IntroTip.Yeet, IntroTip.Tag], skipped: false);

        Assert.Equal(IntroTip.Stop, intro.Current(IntroPlace.Session, new IntroContext(ClipCount: 1)));
        Assert.Contains(IntroTip.Timeline, intro.Seen);
    }

    [Fact]
    public void A_later_screen_waits_for_the_earlier_ones()
    {
        var intro = new IntroSequence([IntroTip.Keep, IntroTip.Yeet, IntroTip.Tag, IntroTip.CarriedTags, IntroTip.Timeline,
            IntroTip.Stop], skipped: false);

        Assert.Null(intro.Current(IntroPlace.Home, new IntroContext()));
        Assert.Equal(IntroTip.Commit, intro.Current(IntroPlace.Summary, new IntroContext()));
        intro.Done(IntroTip.Commit);
        Assert.Equal(IntroTip.Home, intro.Current(IntroPlace.Home, new IntroContext()));
    }

    [Fact]
    public void Skipping_ends_every_tip_and_replay_starts_them_again()
    {
        var intro = new IntroSequence([IntroTip.Keep], skipped: false);

        intro.Skip();
        Assert.Null(intro.Current(IntroPlace.Session, Session));
        Assert.True(intro.IsOver);

        intro.Replay();
        Assert.Equal(IntroTip.Keep, intro.Current(IntroPlace.Session, Session));
    }

    [Fact]
    public void Seen_tips_from_a_previous_run_are_not_shown_again()
    {
        var intro = new IntroSequence(Enum.GetValues<IntroTip>().Where(t => t != IntroTip.ExplorerSessions), skipped: false);

        Assert.Equal(IntroTip.ExplorerSessions, intro.Current(IntroPlace.Explorer, new IntroContext()));
        intro.Done(IntroTip.ExplorerSessions);
        Assert.True(intro.IsOver);
    }
}
