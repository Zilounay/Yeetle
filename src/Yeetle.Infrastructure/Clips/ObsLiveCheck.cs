using System.Diagnostics;
using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Clips;

// Whether OBS Studio is streaming (#141), from its own log: local and read-only, no network. OBS
// writes "==== Streaming Start ====…" and "==== Streaming Stop ====…" lines in the log of the run
// (%APPDATA%\obs-studio\logs, one file per start, the newest is the current one); the same pattern
// as its "==== Recording Start/Stop" lines, checked on a real install on 2026-12-01.
public sealed class ObsLiveCheck : ILiveCheck
{
    public const string StreamingStart = "==== Streaming Start";
    public const string StreamingStop = "==== Streaming Stop";

    // OBS Studio's process names, 64- and 32-bit.
    private static readonly string[] ProcessNames = ["obs64", "obs32"];

    private static string LogFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "logs");

    // The last log read: it is read again only when it grew. Scans and the Live badge ask from
    // different threads.
    private readonly object _gate = new();
    private string? _lastPath;
    private long _lastLength = -1;
    private bool _lastLive;

    public bool IsLive()
    {
        if (!IsObsRunning())
            return false;
        var log = new DirectoryInfo(LogFolder) is { Exists: true } folder
            ? folder.EnumerateFiles("*.txt").MaxBy(f => f.LastWriteTimeUtc)
            : null;
        if (log is null)
            return false;
        lock (_gate)
        {
            if (log.FullName == _lastPath && log.Length == _lastLength)
                return _lastLive;
            // OBS keeps its log open for writing.
            try
            {
                using var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                _lastLive = IsStreaming(reader.ReadToEnd());
                (_lastPath, _lastLength) = (log.FullName, log.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Unreadable for a moment: not live, asked again next time.
                return false;
            }
            return _lastLive;
        }
    }

    // A stream started after the last one stopped.
    public static bool IsStreaming(string log) =>
        log.LastIndexOf(StreamingStart, StringComparison.Ordinal) > log.LastIndexOf(StreamingStop, StringComparison.Ordinal);

    private static bool IsObsRunning() => ProcessNames.Any(name =>
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
            process.Dispose();
        return processes.Length > 0;
    });
}
