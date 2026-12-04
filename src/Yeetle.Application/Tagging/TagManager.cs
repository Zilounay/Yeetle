using Yeetle.Application.Data;
using Yeetle.Application.Diagnostics;
using Yeetle.Application.Sessions;
using Yeetle.Domain.Tagging;

namespace Yeetle.Application.Tagging;

// Edits the vocabulary from the Tag Manager (spec §6). Changes apply at once and for good, also
// during a session (spec §5); Changed tells the session screen to load the tags again. The last
// changes can be undone, newest first (Ctrl+Z, #69 review).
public sealed class TagManager(ITagStore store, ITagEditor editor, TagFileImport tagFiles, IBackups backups, ILog log)
{
    // How many changes Ctrl+Z can take back.
    public const int UndoLimit = 10;

    // Newest first. Only touched on the caller's thread, between edits.
    private readonly LinkedList<UndoStep> _undo = new();

    // Raised on the caller's thread after every change.
    public event EventHandler? Changed;

    public Task<TagCatalog> LoadAsync() => Task.Run(store.LoadCatalog);

    // The user's own tags file (spec §6), for opening it in a text editor.
    public string TagFilePath => tagFiles.UserFilePath;

    // Where the tags files are, for the file picker.
    public string TagFolderPath => tagFiles.FolderPath;

    public bool CanUndo => _undo.Count > 0;

    // "Add tags...": what the picked file has and the vocabulary does not. Not undoable.
    public Task<TagImportResult> ImportTagFileAsync(string path) => FileEditAsync(() => tagFiles.ImportFile(path));

    // "Reset tags...": the vocabulary becomes what the file has, after a backup. Not undoable.
    public Task<TagImportResult> ResetFromFileAsync(string path) => FileEditAsync(() =>
    {
        backups.Create(BackupPool.Safety);
        return tagFiles.ResetFromFile(path);
    });

    public async Task<BoxId> AddBoxAsync(TagId? parent, string name, BoxRule rule)
    {
        var box = await EditAsync(() => editor.AddBox(parent, name, rule));
        Push(null, () => editor.DeleteBox(box));
        return box;
    }

    public async Task<TagId> AddTagAsync(BoxId box, string name)
    {
        var tag = await EditAsync(() => editor.AddTag(box, name));
        Push(null, () => editor.DeleteTag(tag));
        return tag;
    }

    // Typing a name renames on the fly: a run of renames of one node is undone in one step.
    public Task RenameBoxAsync(BoxId box, string name) =>
        ChangeAsync(box.Value, NameKey(box.Value), () => editor.RenameBox(box, name), before => editor.RenameBox(box, before.Name));

    public Task RenameTagAsync(TagId tag, string name) =>
        ChangeAsync(tag.Value, NameKey(tag.Value), () => editor.RenameTag(tag, name), before => editor.RenameTag(tag, before.Name));

    public Task SetBoxRuleAsync(BoxId box, BoxRule rule, bool required) => ChangeAsync(box.Value, null,
        () => editor.SetBoxRule(box, rule, required),
        before => editor.SetBoxRule(box, before.Rule ?? BoxRule.PickMany, before.Required));

    public Task SetColourAsync(TagId tag, string? colour) =>
        ChangeAsync(tag.Value, null, () => editor.SetColour(tag, colour), before => editor.SetColour(tag, before.Colour));

    // The same for a run of keystrokes in "Rename files to".
    public Task SetFileNameAsync(TagId tag, string? fileName) => ChangeAsync(tag.Value, $"file:{tag.Value}",
        () => editor.SetFileName(tag, fileName), before => editor.SetFileName(tag, before.FileName));

    public async Task<HotkeyChange> SetHotkeyAsync(TagId tag, string? hotkey)
    {
        var (change, before) = await EditAsync(() =>
        {
            var state = editor.Read(tag.Value);
            return (editor.SetHotkey(tag, hotkey), state);
        });
        if (change == HotkeyChange.Set)
            Push(null, () => editor.SetHotkey(tag, before.Hotkey));
        return change;
    }

    public async Task MoveBoxAsync(BoxId box, int step)
    {
        await EditAsync(() => editor.MoveBox(box, step));
        Push(null, () => editor.MoveBox(box, -step));
    }

    public async Task MoveTagAsync(TagId tag, int step)
    {
        await EditAsync(() => editor.MoveTag(tag, step));
        Push(null, () => editor.MoveTag(tag, -step));
    }

    public Task<int> CountClipsBelowTagAsync(TagId tag) => Task.Run(() => editor.CountClipsBelowTag(tag));

    public Task<int> CountClipsInBoxAsync(BoxId box) => Task.Run(() => editor.CountClipsInBox(box));

    // A backup comes first (spec §10). Undo brings the tag and everything below it back.
    public Task DeleteTagAsync(TagId tag) => DeleteAsync(() => editor.DeleteTag(tag), $"Tag {tag.Value} deleted.");

    public Task DeleteBoxAsync(BoxId box) => DeleteAsync(() => editor.DeleteBox(box), $"Box {box.Value} deleted.");

    // Takes back the newest change still remembered. False when there is none.
    public async Task<bool> UndoAsync()
    {
        if (_undo.First?.Value is not { } step)
            return false;
        _undo.RemoveFirst();
        await EditAsync(step.Undo);
        log.Info("Tag Manager change undone.");
        return true;
    }

    private async Task DeleteAsync(Func<RetiredNodes> delete, string done)
    {
        var retired = await EditAsync(() =>
        {
            backups.Create(BackupPool.Safety);
            return delete();
        });
        Push(null, () => editor.Restore(retired));
        log.Info(done);
    }

    private async Task ChangeAsync(long id, string? mergeKey, Action change, Action<NodeState> undo)
    {
        var before = await EditAsync(() =>
        {
            var state = editor.Read(id);
            change();
            return state;
        });
        // The first of a run of the same change keeps the state from before the run.
        if (mergeKey is not null && _undo.First?.Value.MergeKey == mergeKey)
            return;
        Push(mergeKey, () => undo(before));
    }

    // The setup's chosen games (#107): their starter tags are added, like at a start. Not undoable.
    public Task<TagImportResult> UseStarterGamesAsync(IReadOnlyList<string> games) =>
        FileEditAsync(() => tagFiles.ImportAtStart(games).Result);

    // "Add a game" (#104): the shipped games not chosen yet.
    public Task<IReadOnlyList<StarterGame>> GamesToAddAsync(IReadOnlyList<string> chosen) => Task.Run(() => tagFiles.GamesToAdd(chosen));

    // Imports the game's tags; returns the chosen games with it, to save. Not undoable, as a file import.
    public async Task<StartImport> AddGameAsync(string id, IReadOnlyList<string> chosen)
    {
        var import = await EditAsync(() => tagFiles.AddGame(id, chosen));
        _undo.Clear();
        return import;
    }

    // A file import or reset changes too much to undo step by step; what came before is forgotten.
    private async Task<TagImportResult> FileEditAsync(Func<TagImportResult> edit)
    {
        var result = await EditAsync(edit);
        _undo.Clear();
        return result;
    }

    private void Push(string? mergeKey, Action undo)
    {
        _undo.AddFirst(new UndoStep(mergeKey, undo));
        while (_undo.Count > UndoLimit)
            _undo.RemoveLast();
    }

    private static string NameKey(long id) => $"name:{id}";

    private Task EditAsync(Action edit) => EditAsync(() =>
    {
        edit();
        return true;
    });

    private async Task<T> EditAsync<T>(Func<T> edit)
    {
        var result = await Task.Run(edit);
        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    // MergeKey joins a run of the same change (typing a name) into one step.
    private sealed record UndoStep(string? MergeKey, Action Undo);
}
