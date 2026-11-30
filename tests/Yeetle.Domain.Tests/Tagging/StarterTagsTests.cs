using Yeetle.Domain.Tagging;

namespace Yeetle.Domain.Tests.Tagging;

public class StarterTagsTests
{
    private static readonly StarterGame Arc = Game("arc-raiders", "Arc Raiders");
    private static readonly StarterGame Dota = Game("dota-2", "Dota 2");
    private static readonly VocabularyTemplate General = new([new TemplateBox("Moment", BoxRule.PickMany, false, [new TemplateTag("Win")])]);

    [Fact]
    public void Compose_brings_the_chosen_games_in_one_game_box_then_the_general_boxes()
    {
        var template = StarterTags.Compose(General, [Arc, Dota], ["dota-2", "arc-raiders", "gone-game"]);

        Assert.Equal(["Game", "Moment"], template.Boxes.Select(b => b.Name));
        Assert.Equal(["Arc Raiders", "Dota 2"], template.Boxes[0].Tags.Select(t => t.Name));
    }

    [Fact]
    public void Unchosen_shipped_games_are_taken_out_and_the_users_own_stay()
    {
        var file = new VocabularyTemplate([
            new TemplateBox(StarterTags.GameBox, BoxRule.PickOne, true, [new TemplateTag("Arc Raiders"), new TemplateTag("Dota 2"), new TemplateTag("My game")]),
        ]);

        var kept = StarterTags.WithoutUnchosen(file, [Arc, Dota], ["arc-raiders"]);

        Assert.Equal(["Arc Raiders", "My game"], kept.Boxes[0].Tags.Select(t => t.Name));
    }

    [Fact]
    public void An_older_library_keeps_the_games_it_has_alive()
    {
        var chosen = StarterTags.InferChosen([Arc, Dota], new LibraryGames(false, ["arc raiders", "My game"]));

        Assert.Equal(["arc-raiders"], chosen);
    }

    [Fact]
    public void An_empty_library_gets_every_game_until_the_setup_asks()
    {
        Assert.Equal(["arc-raiders", "dota-2"], StarterTags.InferChosen([Arc, Dota], new LibraryGames(true, [])));
    }

    private static StarterGame Game(string id, string name) =>
        new(id, new VocabularyTemplate([new TemplateBox(StarterTags.GameBox, BoxRule.PickOne, true, [new TemplateTag(name)])]));
}
