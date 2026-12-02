using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Clips;

// FileSystemWatcher on each source folder (#125). Events are batched: NewFiles fires once no new
// video has appeared for a little while, so a burst of clips makes one scan.
public sealed class FolderWatcher : IFolderWatcher, IDisposable
{
    // Quiet time before a scan: a bit more than the scanner's "still being written" window (10 s).
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(15);

    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _timer;
    private readonly object _gate = new();
    private HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase);
    private string _watched = string.Empty;

    public FolderWatcher() => _timer = new Timer(_ => NewFiles?.Invoke(this, EventArgs.Empty));

    public event EventHandler? NewFiles;

    public void Watch(IReadOnlyList<SourceFolder> folders, IReadOnlyCollection<string> extensions)
    {
        var active = folders.Where(f => f.Status != FolderStatus.Hidden && Directory.Exists(f.Path)).ToList();
        // The same folders as before: nothing to redo (called after every scan).
        var key = string.Join('|', active.Select(f => f.Path + f.IncludeSubfolders)) + '|' + string.Join(',', extensions);
        lock (_gate)
        {
            if (key == _watched)
                return;
            _watched = key;
            _extensions = extensions.Select(e => e.StartsWith('.') ? e : '.' + e).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Stop();
            foreach (var folder in active)
            {
                try
                {
                    var watcher = new FileSystemWatcher(folder.Path)
                    {
                        IncludeSubdirectories = folder.IncludeSubfolders,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                    };
                    watcher.Created += OnChanged;
                    watcher.Renamed += OnChanged;
                    watcher.Changed += OnChanged;
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
                {
                    // An unreachable folder is only scanned on start and focus, as before.
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
            Stop();
        _timer.Dispose();
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (_extensions.Contains(Path.GetExtension(e.FullPath)))
            _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
    }

    private void Stop()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _watchers.Clear();
    }
}
