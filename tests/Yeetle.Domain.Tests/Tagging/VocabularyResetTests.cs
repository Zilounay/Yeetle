using Yeetle.Domain.Tagging;

namespace Yeetle.Domain.Tests.Tagging;

public class VocabularyResetTests
{
    // Game (pick one, required) > Counter-Strike 2 > Map (pick one) > Dust2, Mirage
    private static readonly VocabularyTemplate Template = new(
    [
        new TemplateBox("Game", BoxRule.PickOne, true,
        [
            new TemplateTag("Counter-Strike 2",
            [
                new TemplateBox("Map", BoxRule.PickOne, false, [new TemplateTag("Dust2"), new TemplateTag("Mirage")]),
            ]),
        ]),
    ]);

    private static readonly IReadOnlyDictionary<string, long> NoPaths = new Dictionary<string, long>();

    private static VocabularyNode Box(long id, long? parent, string name, bool retired = false) =>
        new(id, NodeKind.Box, parent, name, retired);

    private static VocabularyNode Tag(long id, long parent, string name, bool retired = false) =>
        new(id, NodeKind.Tag, parent, name, retired);

    [Fact]
    public void An_empty_library_gets_the_whole_file_in_order()
    {
        var plan = VocabularyReset.Plan(Template, [], NoPaths);

        Assert.Equal(["Game", "Counter-Strike 2", "Map", "Dust2", "Mirage"], plan.Nodes.Select(n => n.Name));
        Assert.All(plan.Nodes, n => Assert.Null(n.ExistingId));
        Assert.Equal([null, 0, 1, 2, 2], plan.Nodes.Select(n => n.Parent));
        Assert.Equal([0, 0, 0, 0, 1], plan.Nodes.Select(n => n.Order));
        Assert.Equal(3, plan.NewTagCount);
        Assert.Empty(plan.Retire);
    }

    [Fact]
    public void What_the_file_lacks_is_retired_and_matching_nodes_keep_their_ids()
    {
        VocabularyNode[] library =
        [
            Box(1, null, "game"), Tag(2, 1, "Counter-Strike 2"), Box(3, 2, "Map"), Tag(4, 3, "Dust2"),
            Tag(5, 3, "Nuke"), Box(6, null, "People"), Tag(7, 6, "ZiL"),
        ];

        var plan = VocabularyReset.Plan(Template, library, NoPaths);

        Assert.Equal([1, 2, 3, 4, null], plan.Nodes.Select(n => n.ExistingId));
        Assert.Equal("Game", plan.Nodes[0].Name);
        Assert.Equal([5, 6, 7], plan.Retire.Order());
    }

    [Fact]
    public void A_deleted_node_in_the_file_comes_back()
    {
        VocabularyNode[] library = [Box(1, null, "Game"), Tag(2, 1, "Counter-Strike 2", retired: true)];

        var plan = VocabularyReset.Plan(Template, library, NoPaths);

        Assert.Equal(2, plan.Nodes[1].ExistingId);
        Assert.Empty(plan.Retire);
    }

    [Fact]
    public void A_tag_renamed_since_the_file_brought_it_gets_the_file_name_back()
    {
        VocabularyNode[] library = [Box(1, null, "Game"), Tag(2, 1, "CS")];
        var paths = new Dictionary<string, long> { [VocabularyMerge.PathOf(["Game", "Counter-Strike 2"])] = 2 };

        var plan = VocabularyReset.Plan(Template, library, paths);

        Assert.Equal((2L, "Counter-Strike 2"), (plan.Nodes[1].ExistingId!.Value, plan.Nodes[1].Name));
        Assert.Empty(plan.Retire);
    }

    [Fact]
    public void A_live_node_is_preferred_to_a_deleted_one_of_the_same_name()
    {
        VocabularyNode[] library = [Box(1, null, "Game", retired: true), Box(2, null, "Game")];

        var plan = VocabularyReset.Plan(Template, library, NoPaths);

        Assert.Equal(2, plan.Nodes[0].ExistingId);
    }
}
