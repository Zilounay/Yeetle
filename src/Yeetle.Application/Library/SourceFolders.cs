namespace Yeetle.Application.Library;

// Adding, changing and removing source folders (spec §4). Files are never touched.
public sealed class SourceFolders(ILibraryStore store, TimeProvider clock)
{
    // The folders the user has: a removed (Hidden) folder is not one of them any more.
    public Task<IReadOnlyList<SourceFolder>> ListAsync() =>
        Task.Run(() => (IReadOnlyList<SourceFolder>)store.Folders().Where(f => f.Status != FolderStatus.Hidden).ToList());

    // Null when the folder is already a source folder. A folder removed before comes back as it
    // was, its clips with their decisions, tags and markers (#135).
    public Task<SourceFolder?> AddAsync(string path, bool includeSubfolders) => Task.Run(() =>
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (store.Folders().FirstOrDefault(f => string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase)) is { } known)
        {
            if (known.Status != FolderStatus.Hidden)
                return null;
            var back = known with { Status = FolderStatus.Active };
            store.UpdateFolder(back);
            return back;
        }
        return (SourceFolder?)store.AddFolder(full, includeSubfolders, clock.GetLocalNow().DateTime);
    });

    public Task SetIncludeSubfoldersAsync(SourceFolder folder, bool include) =>
        Task.Run(() => store.UpdateFolder(folder with { IncludeSubfolders = include }));

    // Without a question (#135): a folder without clips is deleted; one with clips is hidden, so its
    // clips leave the library but keep their data in case the folder is added again.
    public Task RemoveAsync(SourceFolder folder) => Task.Run(() =>
    {
        if (store.CountClips(folder.Id) == 0)
            store.DeleteFolder(folder.Id);
        else
            store.UpdateFolder(folder with { Status = FolderStatus.Hidden });
    });
}
