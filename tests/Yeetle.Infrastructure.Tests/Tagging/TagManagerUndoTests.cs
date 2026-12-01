using Yeetle.Application.Tagging;
using Yeetle.Domain.Tagging;
using Yeetle.Infrastructure.Data;
using Yeetle.Infrastructure.Tagging;
using Yeetle.Infrastructure.Tests.Data;

namespace Yeetle.Infrastructure.Tests.Tagging;

// Ctrl+Z in the Tag Manager (#69 review), on a real database.
public class TagManagerUndoTests : IDisposable
{
    private readonly TestDataFolder _data = new();
    private readonly SqliteTagStore _store;
    private readonly TagManager _manager;

    public TagManagerUndoTests()
    {
        _data.Startup.Prepare();
        _store = new SqliteTagStore(_data.Connections);
        var import = new TagFileImport(new JsonTagFiles(_data.Paths), new SqliteVocabularyImportStore(_data.Connections), _data.Log);
        _manager = new TagManager(_store, _store, import, _data.Backups, _data.Log);
    }

    public void Dispose() => _data.Dispose();

    private string NameOf(TagId tag) => _store.LoadCatalog().Vocabulary.Tag(tag).Name;

    [Fact]
    public async Task A_run_of_renames_is_undone_in_one_step()
    {
        var game = await _manager.AddBoxAsync(null, "Game", BoxRule.PickOne);
        var tag = await _manager.AddTagAsync(game, "New tag");

        await _manager.RenameTagAsync(tag, "W");
        await _manager.RenameTagAsync(tag, "Wa");
        await _manager.RenameTagAsync(tag, "Wardogs");
        await _manager.UndoAsync();

        Assert.Equal("New tag", NameOf(tag));
    }

    [Fact]
    public async Task Undo_takes_changes_back_newest_first()
    {
        var game = await _manager.AddBoxAsync(null, "Game", BoxRule.PickMany);
        var tag = await _manager.AddTagAsync(game, "Wardogs");
        await _manager.SetColourAsync(tag, "#E5534B");
        await _manager.SetBoxRuleAsync(game, BoxRule.PickOne, required: true);

        await _manager.UndoAsync();
        var box = _store.LoadCatalog().Vocabulary.Box(game);
        Assert.Equal((BoxRule.PickMany, false), (box.Rule, box.Required));
        Assert.True(_store.LoadCatalog().Colours.ContainsKey(tag));

        await _manager.UndoAsync();
        Assert.False(_store.LoadCatalog().Colours.ContainsKey(tag));

        await _manager.UndoAsync();
        Assert.Empty(_store.LoadCatalog().Vocabulary.InManagerOrder);
    }

    [Fact]
    public async Task A_delete_is_undone()
    {
        var game = await _manager.AddBoxAsync(null, "Game", BoxRule.PickOne);
        var tag = await _manager.AddTagAsync(game, "Wardogs");
        var vehicles = await _manager.AddBoxAsync(tag, "Vehicles", BoxRule.PickMany);
        var lakota = await _manager.AddTagAsync(vehicles, "Lakota");

        await _manager.DeleteTagAsync(tag);
        await _manager.UndoAsync();

        Assert.Equal([tag, lakota], _store.LoadCatalog().Vocabulary.InManagerOrder);
    }

    [Fact]
    public async Task Only_the_last_ten_changes_are_kept()
    {
        var game = await _manager.AddBoxAsync(null, "Game", BoxRule.PickOne);
        var tag = await _manager.AddTagAsync(game, "Tag");
        for (var i = 0; i < TagManager.UndoLimit + 2; i++)
            await _manager.SetColourAsync(tag, i % 2 == 0 ? "#E5534B" : null);

        var undone = 0;
        while (await _manager.UndoAsync())
            undone++;

        Assert.Equal(TagManager.UndoLimit, undone);
        Assert.Contains(tag, _store.LoadCatalog().Vocabulary.InManagerOrder);
    }
}
