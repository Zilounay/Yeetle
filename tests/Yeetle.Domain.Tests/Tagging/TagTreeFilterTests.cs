using Yeetle.Domain.Tagging;
using static Yeetle.Domain.Tests.Tagging.SampleVocabulary;

namespace Yeetle.Domain.Tests.Tagging;

public class TagTreeFilterTests
{
    private readonly TagVocabulary _vocabulary = Create();

    [Fact]
    public void Empty_text_shows_everything() => Assert.Null(TagTreeFilter.For(_vocabulary, " "));

    [Fact]
    public void A_parent_found_keeps_everything_below_it()
    {
        var match = TagTreeFilter.For(_vocabulary, "counter")!;

        Assert.Equal([Cs2], match.Matches);
        Assert.Equal(new HashSet<TagId> { Cs2, Dust2, Mirage, Ancient, M4, Awp }, match.Tags);
        Assert.Equal(new HashSet<BoxId> { Game, Map, Weapon }, match.Boxes);
    }

    [Fact]
    public void A_child_found_shows_its_parents_but_not_its_siblings()
    {
        var match = TagTreeFilter.For(_vocabulary, "pudge")!;

        Assert.Equal(new HashSet<TagId> { Pudge, Dota2 }, match.Tags);
        Assert.Equal(new HashSet<BoxId> { Game, Hero }, match.Boxes);
    }

    [Fact]
    public void Tags_held_directly_count_as_below()
    {
        var match = TagTreeFilter.For(_vocabulary, "funny")!;

        Assert.Equal(new HashSet<TagId> { Funny, Unexpected }, match.Tags);
        Assert.Equal(new HashSet<BoxId> { Moments, UnderFunny }, match.Boxes);
    }

    [Fact]
    public void Nothing_found_shows_nothing()
    {
        var match = TagTreeFilter.For(_vocabulary, "zzz")!;

        Assert.Empty(match.Tags);
        Assert.Empty(match.Boxes);
    }
}
