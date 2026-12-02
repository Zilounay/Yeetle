using Yeetle.Domain.Clips;
using Yeetle.Domain.Sessions;
using Yeetle.Domain.Tagging;
using static Yeetle.Domain.Tests.Tagging.SampleVocabulary;

namespace Yeetle.Domain.Tests.Sessions;

public class ReviewSessionTests
{
    private static ReviewSession Start(int clips = 3) =>
        new(new TagRules(Create()), Enumerable.Range(1, clips).Select(i => new ClipId(i)));

    // Dota 2 has no required box below it, so keeping goes through.
    private static void TagAndKeep(ReviewSession session)
    {
        session.SelectTag(Dota2);
        session.Keep();
    }

    [Fact]
    public void Keep_and_yeet_decide_and_move_on()
    {
        var session = Start();

        TagAndKeep(session);
        session.Yeet();

        Assert.Equal([Decision.Kept, Decision.Yeeted, Decision.New], session.Clips.Select(c => c.Decision));
        Assert.Equal(2, session.Position);
    }

    [Fact]
    public void Skip_leaves_the_clip_new_and_back_returns_to_it()
    {
        var session = Start();

        session.Skip();
        session.Back();

        Assert.Equal(Decision.New, session.Current!.Decision);
        Assert.True(session.Clips[1].Visited);
    }

    [Fact]
    public void A_decision_can_be_changed_by_going_back()
    {
        var session = Start();
        TagAndKeep(session);

        session.Back();
        session.Yeet();

        Assert.Equal(Decision.Yeeted, session.Clips[0].Decision);
    }

    [Fact]
    public void Passing_the_last_clip_ends_the_session()
    {
        var session = Start(clips: 1);

        session.Yeet();

        Assert.True(session.IsAtEnd);
        Assert.Null(session.Current);
        Assert.Throws<InvalidOperationException>(session.Yeet);
    }

    [Fact]
    public void Keep_with_an_empty_required_box_warns_once_then_keeps()
    {
        var session = Start();
        session.SelectTag(Cs2); // Map is required and empty

        Assert.Equal(KeepOutcome.RequiredBoxEmpty, session.Keep());
        Assert.Equal(0, session.Position);
        Assert.Equal(KeepOutcome.Kept, session.Keep());
        Assert.Equal(Decision.Kept, session.Clips[0].Decision);
    }

    [Fact]
    public void Changing_tags_after_the_warning_warns_again()
    {
        var session = Start();
        session.SelectTag(Cs2);
        session.Keep();

        session.SelectTag(M4);

        Assert.Equal(KeepOutcome.RequiredBoxEmpty, session.Keep());
    }

    [Fact]
    public void Tags_carry_over_to_an_untagged_next_clip()
    {
        var session = Start();
        session.SelectTag(Pudge);

        session.Keep();

        Assert.Equal([Dota2, Pudge], session.Current!.Tags.OrderBy(t => t.Value));
        Assert.Equal(session.Current.Tags, session.Current.CarriedOver);
    }

    [Fact]
    public void Removing_a_carried_over_tag_takes_one_step()
    {
        var session = Start();
        session.SelectTag(Pudge);
        session.Keep();

        session.DeselectTag(Pudge);

        Assert.Equal([Dota2], session.Current!.Tags);
        Assert.Equal([Dota2], session.Current.CarriedOver);
    }

    // Clips pre-tagged by Yeetle (#127): the second and third carry the given game.
    private static ReviewSession StartPreTagged(TagId second, TagId third) =>
        new(new TagRules(Create()),
        [
            new ClipReview(new ClipId(1), Decision.New, [], [], Visited: false),
            new ClipReview(new ClipId(2), Decision.New, [second], [], Visited: false) { Auto = [second] },
            new ClipReview(new ClipId(3), Decision.New, [third], [], Visited: false) { Auto = [third] },
        ], position: 0);

    [Fact]
    public void A_clip_pre_tagged_with_the_same_game_still_gets_the_carried_over_tags()
    {
        var session = StartPreTagged(Dota2, Dota2);
        session.SelectTag(Pudge);
        session.SelectTag(Funny);

        session.Keep();

        Assert.Equal([Dota2, Pudge, Funny], session.Current!.Tags.OrderBy(t => t.Value));
        Assert.Equal([Dota2], session.Current.Auto);
        Assert.DoesNotContain(Dota2, session.Current.CarriedOver);
    }

    [Fact]
    public void Nothing_carries_over_to_a_clip_pre_tagged_with_another_game()
    {
        var session = StartPreTagged(Dota2, Cs2);
        session.Skip();
        session.SelectTag(Pudge);

        session.Keep();

        Assert.Equal([Cs2], session.Current!.Tags);
    }

    [Fact]
    public void Removing_a_pre_applied_tag_drops_its_mark()
    {
        var session = StartPreTagged(Dota2, Cs2);
        session.Skip();

        session.DeselectTag(Dota2);

        Assert.Empty(session.Current!.Tags);
        Assert.Empty(session.Current.Auto);
    }

    [Fact]
    public void Tags_do_not_carry_over_to_a_clip_already_seen()
    {
        var session = Start();
        session.Skip();
        session.Back();
        session.SelectTag(Dota2);

        session.Skip();

        Assert.Empty(session.Current!.Tags);
    }

    [Fact]
    public void Undo_goes_back_one_change_at_a_time()
    {
        var session = Start();
        session.SelectTag(Dota2);
        session.SelectTag(Pudge);
        session.Keep();

        Assert.True(session.Undo());
        Assert.Equal(0, session.Position);
        Assert.Equal(Decision.New, session.Current!.Decision);
        Assert.Contains(Pudge, session.Current.Tags);

        Assert.True(session.Undo());
        Assert.DoesNotContain(Pudge, session.Current!.Tags);

        Assert.True(session.Undo());
        Assert.Empty(session.Current!.Tags);
        Assert.False(session.Undo());
    }

    [Fact]
    public void A_restored_session_continues_where_it_stopped()
    {
        var before = Start();
        TagAndKeep(before);

        var restored = new ReviewSession(new TagRules(Create()), before.Clips, before.Position);

        Assert.Equal(before.Clips, restored.Clips);
        Assert.Equal(1, restored.Position);
        Assert.False(restored.CanUndo);
    }

    [Fact]
    public void A_tag_deleted_mid_session_leaves_every_clip_and_the_undo_history()
    {
        var session = Start();
        session.SelectTag(Zil);
        session.SelectTag(Dota2);
        var withoutZil = new TagVocabulary(
            Create().InManagerOrder.Select(t => Create().BoxOf(t)).Distinct(),
            Create().InManagerOrder.Where(t => t != Zil).Select(t => Create().Tag(t)));

        session.UseVocabulary(withoutZil);

        Assert.Equal([Dota2], session.Current!.Tags);
        session.Undo();
        Assert.Empty(session.Current!.Tags);
    }

    [Fact]
    public void Markers_are_numbered_kept_in_order_and_undoable()
    {
        var session = Start();
        string Name(int n) => $"Marker {n}";

        session.AddMarker(TimeSpan.FromSeconds(30), Name);
        session.AddMarker(TimeSpan.FromSeconds(10), Name);
        session.RenameMarker(1, "Smoke kill");
        session.MoveMarker(2, TimeSpan.FromSeconds(-3));

        Assert.Equal([new Marker(2, TimeSpan.Zero, "Marker 2"), new Marker(1, TimeSpan.FromSeconds(30), "Smoke kill")],
            session.Current!.Markers);
        session.DeleteMarker(2);
        Assert.Equal(2, session.AddMarker(TimeSpan.FromSeconds(5), Name).Number);
        session.Undo();
        session.Undo();
        Assert.Equal(2, session.Current!.Markers.Count);
    }

    [Fact]
    public void Markers_stay_on_their_clip()
    {
        var session = Start();
        session.SelectTag(Dota2);
        session.AddMarker(TimeSpan.FromSeconds(1), n => n.ToString());

        session.Keep();

        Assert.Empty(session.Current!.Markers);
        Assert.Single(session.Clips[0].Markers);
    }

    [Fact]
    public void Undoing_a_keep_also_undoes_the_carried_over_tags()
    {
        var session = Start();
        TagAndKeep(session);

        session.Undo();

        Assert.Empty(session.Clips[1].Tags);
        Assert.False(session.Clips[1].Visited);
    }

    [Fact]
    public void Go_to_jumps_back_to_any_clip_already_reached()
    {
        var session = Start(clips: 4);
        TagAndKeep(session);
        session.Yeet();
        session.Skip();

        session.GoTo(0);

        Assert.Equal(0, session.Position);
        Assert.Equal(Decision.Kept, session.Current!.Decision);
        session.GoTo(3);
        Assert.Equal(3, session.Position);
    }

    [Fact]
    public void Go_to_ignores_clips_not_reached_yet()
    {
        var session = Start(clips: 4);
        session.Skip();

        Assert.False(session.CanGoTo(2));
        session.GoTo(2);
        session.GoTo(-1);
        session.GoTo(4);

        Assert.Equal(1, session.Position);
    }

    [Fact]
    public void Going_to_a_clip_leaves_tags_and_decisions_as_they_are()
    {
        var session = Start();
        TagAndKeep(session);
        var before = session.Clips;

        session.GoTo(0);
        session.GoTo(1);

        Assert.Equal(before, session.Clips);
    }

    [Fact]
    public void Each_decision_and_skip_records_when_it_happened()
    {
        var now = new DateTime(2026, 11, 27, 21, 0, 0);
        var session = new ReviewSession(new TagRules(Create()), Enumerable.Range(1, 3).Select(i => new ClipId(i)))
        {
            Clock = () => now,
        };

        TagAndKeep(session);
        now = now.AddMinutes(1);
        session.Skip();

        Assert.Equal([new DateTime(2026, 11, 27, 21, 0, 0), new DateTime(2026, 11, 27, 21, 1, 0), (DateTime?)null],
            session.Clips.Select(c => c.ReviewedAt));
    }

    [Fact]
    public void With_sticky_tags_off_the_next_clip_starts_without_tags()
    {
        var sticky = true;
        var session = new ReviewSession(new TagRules(Create()), Enumerable.Range(1, 3).Select(i => new ClipId(i)))
        {
            CarryTags = () => sticky,
        };

        TagAndKeep(session);
        Assert.Contains(Dota2, session.Current!.Tags);
        sticky = false;
        TagAndKeep(session);

        Assert.Empty(session.Current!.Tags);
    }
}
