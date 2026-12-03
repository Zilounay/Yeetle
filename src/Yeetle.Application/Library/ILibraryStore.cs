using Yeetle.Domain.Clips;

namespace Yeetle.Application.Library;

// Source folders and their clips in the database. Blocking calls: services run them off the UI thread.
public interface ILibraryStore
{
    IReadOnlyList<SourceFolder> Folders();

    SourceFolder AddFolder(string path, bool includeSubfolders, DateTime now);

    // One field each: a window or a scan with an older copy of the folder never undoes another change.
    void SetIncludeSubfolders(long folderId, bool include);

    void SetFolderStatus(long folderId, FolderStatus status);

    void SetFolderOffline(long folderId, bool offline);

    void SetFirstScanDone(long folderId);

    // Only for a folder without clips; one with clips is hidden or stops scanning instead.
    void DeleteFolder(long id);

    int CountClips(long folderId);

    IReadOnlyList<KnownClip> ClipsIn(long folderId);

    void Apply(long folderId, ScanChanges changes, DateTime now);

    // Present clips whose duration was never read, in folders that can be reached.
    IReadOnlyList<ClipFile> ClipsWithoutDuration(int limit);

    void SetDuration(ClipId clip, long durationMs);
}

// Reads source folders on disk; never writes to them (spec §4).
public interface IClipFiles
{
    bool FolderExists(string folder);

    // The names of the folders right inside it, with or without videos.
    IReadOnlyList<string> Subfolders(string folder);

    // Video files only, paths relative to the folder.
    IReadOnlyList<DiskFile> List(string folder, bool includeSubfolders, IReadOnlyCollection<string> extensions);
}

// Whether the user is live streaming right now (#141): scanning pauses then, unless Settings allow
// it, so a stream never shares the disk with Yeetle.
public interface ILiveCheck
{
    bool IsLive();
}

// OBS is streaming, recording or holding a replay buffer (#125, #126): clips may still be coming.
// When it stops and clips are waiting, Yeetle offers to review them.
public interface IObsActivity
{
    bool IsCapturing();
}
