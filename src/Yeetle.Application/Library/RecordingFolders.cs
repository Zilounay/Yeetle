using Yeetle.Application.Diagnostics;
using Yeetle.Application.Settings;

namespace Yeetle.Application.Library;

// A place where a capture app saves its recordings (#106): from its settings or its default.
public sealed record RecordingFolderCandidate(string App, string Path, bool IncludeSubfolders);

// Where capture apps keep their recordings, read-only (#106). Each source is asked on its own and
// may throw: a failing one is logged and skipped.
public interface IRecordingFolderSources
{
    IReadOnlyList<Func<IEnumerable<RecordingFolderCandidate>>> Sources { get; }
}

// A folder worth suggesting: it exists and holds videos the scanner takes.
public sealed record FoundRecordingFolder(string Path, IReadOnlyList<string> Apps, bool IncludeSubfolders,
    int VideoCount, DateTime Newest)
{
    // The folders right inside it, when it is scanned with them: capture apps make one per game, which
    // stays when its clips are gone.
    public IReadOnlyList<string> Subfolders { get; init; } = [];
}

// Suggests the folders capture apps record to (#106), for the first-start setup (#107). Never
// writes anything, never blocks: each source and folder is read off the UI thread, within a time limit.
public sealed class RecordingFolderFinder(IRecordingFolderSources sources, IClipFiles files, LibrarySettings library, ILog log)
{
    // A source or a folder that takes longer than this is skipped, so the setup never waits on it.
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(5);

    public async Task<IReadOnlyList<FoundRecordingFolder>> FindAsync()
    {
        var candidates = new List<RecordingFolderCandidate>();
        foreach (var source in sources.Sources)
            candidates.AddRange(await WithinLimitAsync(() => source().ToList(), [], "a capture app's settings"));
        var found = new List<FoundRecordingFolder>();
        foreach (var folder in Merge(candidates))
        {
            var videos = await WithinLimitAsync(() => files.FolderExists(folder.Path)
                ? files.List(folder.Path, folder.IncludeSubfolders, library.VideoExtensions)
                : [], [], folder.Path);
            if (videos.Count > 0)
                found.Add(new FoundRecordingFolder(folder.Path, folder.Apps, folder.IncludeSubfolders, videos.Count,
                    videos.Max(v => v.ModifiedAt))
                {
                    Subfolders = folder.IncludeSubfolders
                        ? await WithinLimitAsync(() => files.Subfolders(folder.Path), [], folder.Path)
                        : [],
                });
        }
        return found;
    }

    // One suggestion per folder: the same folder from several apps names them all, and a folder
    // inside one already scanned with its subfolders is part of it. Paths are compared without case
    // or trailing separators, and forward slashes count as backslashes.
    public static IReadOnlyList<(string Path, IReadOnlyList<string> Apps, bool IncludeSubfolders)> Merge(
        IEnumerable<RecordingFolderCandidate> candidates)
    {
        var merged = new List<(string Path, List<string> Apps, bool IncludeSubfolders)>();
        foreach (var candidate in candidates)
        {
            var path = Normalize(candidate.Path);
            if (path.Length == 0)
                continue;
            var index = merged.FindIndex(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                var same = merged[index];
                if (!same.Apps.Contains(candidate.App))
                    same.Apps.Add(candidate.App);
                merged[index] = same with { IncludeSubfolders = same.IncludeSubfolders || candidate.IncludeSubfolders };
            }
            else
            {
                merged.Add((path, [candidate.App], candidate.IncludeSubfolders));
            }
        }
        // Folders inside one scanned with its subfolders join it.
        var result = new List<(string Path, List<string> Apps, bool IncludeSubfolders)>();
        foreach (var folder in merged.OrderBy(m => m.Path.Length))
        {
            var outer = result.FindIndex(r => r.IncludeSubfolders && IsInside(folder.Path, r.Path));
            if (outer < 0)
            {
                result.Add(folder);
                continue;
            }
            foreach (var app in folder.Apps.Where(a => !result[outer].Apps.Contains(a)))
                result[outer].Apps.Add(app);
        }
        return result.Select(r => (r.Path, (IReadOnlyList<string>)r.Apps, r.IncludeSubfolders)).ToList();
    }

    private static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        var full = path.Trim().Replace('/', System.IO.Path.DirectorySeparatorChar);
        return System.IO.Path.TrimEndingDirectorySeparator(full);
    }

    private static bool IsInside(string inner, string outer) =>
        inner.StartsWith(outer + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private async Task<T> WithinLimitAsync<T>(Func<T> work, T fallback, string what)
    {
        var task = Task.Run(work);
        try
        {
            if (await Task.WhenAny(task, Task.Delay(TimeLimit)) == task)
                return await task;
            log.Info($"Looking for recordings in {what} took too long; skipped.");
        }
        catch (Exception e)
        {
            log.Info($"Looking for recordings in {what} failed: {e.Message}");
        }
        return fallback;
    }
}
