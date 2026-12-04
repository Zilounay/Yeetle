using Dapper;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Tagging;
using Yeetle.Infrastructure.Data;
using Yeetle.Infrastructure.Tagging;
using Yeetle.Infrastructure.Tests.Data;

namespace Yeetle.Infrastructure.Tests.Tagging;

public class TagFilesTests : IDisposable
{
    private readonly TestDataFolder _data = new();
    private readonly SqliteTagStore _tags;
    private readonly TagFileImport _import;

    public TagFilesTests()
    {
        _data.Startup.Prepare();
        _tags = new SqliteTagStore(_data.Connections);
        _import = new TagFileImport(new JsonTagFiles(_data.Paths), new SqliteVocabularyImportStore(_data.Connections), _data.Log);
    }

    public void Dispose() => _data.Dispose();

    [Fact]
    public void A_copy_of_the_default_file_is_written_beside_the_user_file()
    {
        _import.ImportAtStart(null);

        Assert.Contains("\"Arc Raiders\"", File.ReadAllText(_data.Paths.DefaultTags));
        Assert.Equal(_data.Paths.Root, _import.FolderPath);
    }

    [Fact]
    public void A_reset_makes_the_vocabulary_match_the_file_and_keeps_ids()
    {
        var game = _tags.AddBox(null, "Game", BoxRule.PickMany);
        var cs = _tags.AddTag(game, "CS");
        var mine = _tags.AddTag(game, "My game");
        var path = Path.Combine(_data.Paths.Root, "reset.json");
        File.WriteAllText(path, """{ "boxes": [ { "box": "Game", "pick": "one", "tags": [ "Counter-Strike 2", "CS" ] } ] }""");

        var result = _import.ResetFromFile(path);

        var vocabulary = _tags.LoadCatalog().Vocabulary;
        Assert.Equal((1, 1), (result.AddedTags, result.RetiredBoxesAndTags));
        Assert.Equal(["Counter-Strike 2", "CS"], vocabulary.InManagerOrder.Select(t => vocabulary.Tag(t).Name));
        Assert.Contains(cs, vocabulary.InManagerOrder);
        Assert.DoesNotContain(mine, vocabulary.InManagerOrder);
        Assert.Equal(BoxRule.PickOne, vocabulary.Box(game).Rule);
    }

    [Fact]
    public void A_reset_from_a_broken_file_changes_nothing()
    {
        var game = _tags.AddBox(null, "Game", BoxRule.PickMany);
        _tags.AddTag(game, "CS");
        var path = Path.Combine(_data.Paths.Root, "broken.json");
        File.WriteAllText(path, "{ \"boxes\": [ ");

        var result = _import.ResetFromFile(path);

        Assert.NotNull(result.Problem);
        Assert.Single(_tags.LoadCatalog().Vocabulary.InManagerOrder);
    }

    [Fact]
    public void The_starter_files_read_with_the_games_and_their_rules()
    {
        var files = new JsonTagFiles(_data.Paths);
        var games = files.LoadStarterGames();
        var template = StarterTags.Compose(files.LoadGeneral(), games, games.Select(g => g.Id));

        Assert.Equal(["arc-raiders", "battlefield-6", "call-of-duty", "counter-strike-2", "deadlock", "dota-2", "escape-from-tarkov",
            "grand-theft-auto-vi", "league-of-legends", "minecraft", "path-of-exile", "rainbow-six-siege", "rob-run", "rocket-league",
            "rust", "teamfight-tactics", "valorant", "war-thunder", "wardogs", "world-of-warcraft"], games.Select(g => g.Id));
        Assert.Equal(["Game", "Moment", "Context", "People"], template.Boxes.Select(b => b.Name));
        var game = template.Boxes[0];
        Assert.Equal((BoxRule.PickOne, true), (game.Rule, game.Required));
        var csMap = game.Tags.Single(t => t.Name == "Counter-Strike 2").Boxes.Single(b => b.Name == "Map");
        Assert.Equal((BoxRule.PickOne, true), (csMap.Rule, csMap.Required));
        var arcMap = game.Tags.Single(t => t.Name == "Arc Raiders").Boxes.Single(b => b.Name == "Map");
        Assert.False(arcMap.Required);
    }

    [Fact]
    public void A_written_tags_file_reads_back_the_same()
    {
        var files = new JsonTagFiles(_data.Paths);
        var games = files.LoadStarterGames();
        var template = StarterTags.Compose(files.LoadGeneral(), games, games.Select(g => g.Id));

        var text = JsonTagFiles.Format(template);
        var read = JsonTagFiles.Parse(text);

        Assert.StartsWith("// Yeetle's tags", text);
        Assert.Equal(Flatten(template), Flatten(read));
        Assert.Equal((BoxRule.PickOne, true), (read.Boxes[0].Rule, read.Boxes[0].Required));
    }

    [Fact]
    public void Only_the_chosen_games_are_imported_and_written_to_the_users_file()
    {
        var start = _import.ImportAtStart(["arc-raiders", "dota-2"]);

        Assert.False(start.Inferred);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        var game = vocabulary.InManagerOrder.Select(t => vocabulary.PathOf(t)).Where(p => p.Count == 1).Select(p => p[0]).ToList();
        Assert.Contains("Arc Raiders", game);
        Assert.Contains("Dota 2", game);
        Assert.DoesNotContain("Valorant", game);
        Assert.Contains(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name == "Win");
        var written = File.ReadAllText(_data.Paths.Tags);
        Assert.Contains("\"Arc Raiders\"", written);
        Assert.DoesNotContain("\"Valorant\"", written);
    }

    [Fact]
    public void An_older_users_file_with_every_game_does_not_bring_back_the_others()
    {
        var files = new JsonTagFiles(_data.Paths);
        var games = files.LoadStarterGames();
        File.WriteAllText(_data.Paths.Tags, JsonTagFiles.Format(StarterTags.Compose(files.LoadGeneral(), games, games.Select(g => g.Id))));

        _import.ImportAtStart(["counter-strike-2"]);

        var vocabulary = _tags.LoadCatalog().Vocabulary;
        Assert.Contains(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name == "AK-47");
        Assert.DoesNotContain(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name is "Valorant" or "Arc Raiders");
    }

    [Fact]
    public void A_library_from_before_the_choice_infers_its_games_and_gets_no_others()
    {
        var game = _tags.AddBox(null, "Game", BoxRule.PickOne);
        _tags.AddTag(game, "Arc Raiders");
        var retired = _tags.AddTag(game, "Valorant");
        _tags.DeleteTag(retired);
        _tags.AddTag(game, "My own game");
        var before = NodeCount();

        var start = _import.ImportAtStart(null);

        Assert.True(start.Inferred);
        Assert.Equal(["arc-raiders"], start.ChosenGames);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        Assert.DoesNotContain(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name == "Dota 2");
        Assert.True(NodeCount() > before);
    }

    [Fact]
    public void A_game_chosen_later_is_added()
    {
        _import.ImportAtStart(["arc-raiders"]);

        var result = _import.ImportAtStart(["arc-raiders", "valorant"]).Result;

        Assert.True(result.AddedTags > 0);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        Assert.Contains(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name == "Vandal");
    }

    [Fact]
    public void Add_a_game_lists_the_games_not_chosen_and_imports_one()
    {
        _import.ImportAtStart(["arc-raiders"]);

        var toAdd = _import.GamesToAdd(["arc-raiders"]);
        Assert.DoesNotContain(toAdd, g => g.Id == "arc-raiders");
        Assert.Contains(toAdd, g => g.Id == "valorant");

        var added = _import.AddGame("valorant", ["arc-raiders"]);

        Assert.Equal(["arc-raiders", "valorant"], added.ChosenGames);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        Assert.Contains(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name == "Vandal");
    }

    [Fact]
    public void A_deleted_game_leaves_the_choice_and_comes_back_whole_when_added_again()
    {
        _import.ImportAtStart(["arc-raiders", "valorant"]);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        _tags.DeleteTag(vocabulary.InManagerOrder.Single(t => vocabulary.Tag(t).Name == "Valorant"));

        var start = _import.ImportAtStart(["arc-raiders", "valorant"]);
        Assert.Equal(["arc-raiders"], start.ChosenGames);
        Assert.Contains(_import.GamesToAdd(start.ChosenGames), g => g.Id == "valorant");

        _import.AddGame("valorant", start.ChosenGames);

        vocabulary = _tags.LoadCatalog().Vocabulary;
        Assert.Contains(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name == "Valorant");
        Assert.Contains(vocabulary.InManagerOrder, t => vocabulary.Tag(t).Name == "Vandal");
    }

    [Fact]
    public void A_renamed_game_stays_chosen()
    {
        _import.ImportAtStart(["valorant"]);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        _tags.RenameTag(vocabulary.InManagerOrder.Single(t => vocabulary.Tag(t).Name == "Valorant"), "Valo");

        Assert.Equal(["valorant"], _import.ImportAtStart(["valorant"]).ChosenGames);
    }

    private static List<string> Flatten(VocabularyTemplate template) =>
        template.Boxes.SelectMany(b => Flatten(b, string.Empty)).ToList();

    private static IEnumerable<string> Flatten(TemplateBox box, string place) =>
        new[] { $"{place}/{box.Name}:{box.Rule}:{box.Required}" }
            .Concat(box.Tags.SelectMany(t => new[] { $"{place}/{box.Name}/{t.Name}" }
                .Concat(t.Boxes.SelectMany(b => Flatten(b, $"{place}/{box.Name}/{t.Name}")))));

    [Fact]
    public void First_start_fills_the_library_and_writes_the_users_copy()
    {
        var result = _import.ImportAtStart(null).Result;

        Assert.Null(result.Problem);
        Assert.True(result.AddedTags > 500);
        Assert.Equal(File.ReadAllText(_data.Paths.DefaultTags), File.ReadAllText(_data.Paths.Tags));
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        var ak = vocabulary.InManagerOrder.Single(t => vocabulary.Tag(t).Name == "AK-47");
        Assert.Equal(["Counter-Strike 2", "Weapon", "Rifle", "AK-47"], vocabulary.PathOf(ak));
    }

    [Fact]
    public void Later_starts_add_nothing_and_keep_renames_and_deletions()
    {
        _import.ImportAtStart(null);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        _tags.RenameTag(Find(vocabulary, "Counter-Strike 2"), "CS2");
        _tags.DeleteTag(Find(vocabulary, "Wardogs"));
        var before = NodeCount();

        var result = _import.ImportAtStart(null).Result;

        Assert.Equal(0, result.AddedTags);
        Assert.Equal(before, NodeCount());
        var after = _tags.LoadCatalog().Vocabulary;
        Assert.Contains(after.InManagerOrder, t => after.Tag(t).Name == "CS2");
        Assert.DoesNotContain(after.InManagerOrder, t => after.Tag(t).Name is "Counter-Strike 2" or "Wardogs");
    }

    [Fact]
    public void Tags_added_to_the_users_file_are_imported_under_the_right_parent()
    {
        _import.ImportAtStart(null);
        File.WriteAllText(_data.Paths.Tags, """
            {
              "boxes": [
                { "box": "Game", "tags": [ { "tag": "Counter-Strike 2", "boxes": [ { "box": "Map", "tags": ["Cache"] } ] } ] },
                { "box": "People", "tags": ["ZiL", "Friend A",] },
              ]
            }
            """);

        var result = _import.ImportUserFile();

        Assert.Equal(3, result.AddedTags);
        var vocabulary = _tags.LoadCatalog().Vocabulary;
        Assert.Equal(["Counter-Strike 2", "Map", "Cache"], vocabulary.PathOf(Find(vocabulary, "Cache")));
    }

    [Fact]
    public void A_broken_file_is_reported_with_its_line_and_changes_nothing()
    {
        _import.ImportAtStart(null);
        File.WriteAllText(_data.Paths.Tags, "{\n  \"boxes\": [\n    { \"box\": \"Game\" \"tags\": [] }\n  ]\n}");
        var before = NodeCount();

        var result = _import.ImportUserFile();

        Assert.StartsWith("Line 3", result.Problem);
        Assert.Equal(before, NodeCount());
    }

    [Theory]
    [InlineData("""{ "boxes": [ { "box": "Game", "requierd": true } ] }""", "Game: unknown key \"requierd\"")]
    [InlineData("""{ "boxes": [ { "box": "Game", "pick": "two" } ] }""", "Game: \"pick\" must be")]
    [InlineData("""{ "boxes": [ { "box": "Game", "tags": [ { "tags": [] } ] } ] }""", "Game: An entry has no \"tag\" name.")]
    [InlineData("""{ "boxes": [ { "box": "Game", "tags": [ "  " ] } ] }""", "Game: A name is empty.")]
    [InlineData("""{ "boxes": [ { "box": "Game", "tags": [ { "tag": "CS2", "tags": "AWP" } ] } ] }""", "Game › CS2: \"tags\" must be a list")]
    [InlineData("""[]""", "The file must be")]
    public void Mistakes_say_where_they_are(string text, string problem)
    {
        var e = Assert.Throws<TagFileException>(() => JsonTagFiles.Parse(text));

        Assert.StartsWith(problem, e.Message);
    }

    [Fact]
    public void A_tag_can_hold_tags_directly_and_boxes_of_its_own()
    {
        var template = JsonTagFiles.Parse("""
            // A note.
            { "boxes": [ { "box": "Weapon", "tags": [ { "tag": "Rifle", "tags": ["AK-47"], "boxes": [ { "box": "Scope", "pick": "one" } ] } ] } ] }
            """);

        var rifle = template.Boxes[0].Tags[0];
        Assert.Equal([string.Empty, "Scope"], rifle.Boxes.Select(b => b.Name));
        Assert.Equal("AK-47", rifle.Boxes[0].Tags[0].Name);
        Assert.Equal(BoxRule.PickOne, rifle.Boxes[1].Rule);
    }

    private static TagId Find(TagVocabulary vocabulary, string name) =>
        vocabulary.InManagerOrder.First(t => vocabulary.Tag(t).Name == name);

    private int NodeCount()
    {
        using var connection = _data.Connections.Open();
        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM Nodes;");
    }
}
