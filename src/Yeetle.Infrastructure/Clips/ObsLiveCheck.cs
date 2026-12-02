using System.Diagnostics;
using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Clips;

// What OBS Studio is doing now (#141, #126), from its own log: local and read-only, no network.
// OBS writes "==== Streaming Start ====…" / "==== Streaming Stop ====…" lines in the log of the run
// (%APPDATA%\obs-studio\logs, one file per start, the newest is the current one), and the same for
// "Recording" (seen in a real install on 2026-12-01) and "Replay Buffer".
public sealed class ObsLiveCheck : ILiveCheck, IObsActivity
{
    public const string StreamingStart = "==== Streaming Start";
    public const string StreamingStop = "==== Streaming Stop";
    public const string RecordingStart = "==== Recording Start";
    public const string RecordingStop = "==== Recording Stop";
    public const string ReplayStart = "==== Replay Buffer Start";
    public const string ReplayStop = "==== Replay Buffer Stop";

    // OBS Studio's process names, 64- and 32-bit.
    private static readonly string[] ProcessNames = ["obs64", "obs32"];

    private static string LogFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "logs");

    // The last log read: it is read again only when it grew. Scans and the Live badge ask from
    // different threads.
    private readonly object _gate = new();
    private string? _lastPath;
    private long _lastLength = -1;
    private ObsState _last = ObsState.Idle;

    public bool IsLive() => State().Streaming;

    // Streaming, recording or holding a replay buffer: clips may still be coming (#125).
    public bool IsCapturing() => State() is { Streaming: true } or { Recording: true } or { ReplayBuffer: true };

    // A stream started after the last one stopped.
    public static bool IsStreaming(string log) => IsOn(log, StreamingStart, StreamingStop);

    public static ObsState Read(string log) =>
        new(IsOn(log, StreamingStart, StreamingStop), IsOn(log, RecordingStart, RecordingStop), IsOn(log, ReplayStart, ReplayStop));

    private static bool IsOn(string log, string start, string stop) =>
        log.LastIndexOf(start, StringComparison.Ordinal) > log.LastIndexOf(stop, StringComparison.Ordinal);

    private ObsState State()
    {
        if (!IsObsRunning())
            return ObsState.Idle;
        var log = new DirectoryInfo(LogFolder) is { Exists: true } folder
            ? folder.EnumerateFiles("*.txt").MaxBy(f => f.LastWriteTimeUtc)
            : null;
        if (log is null)
            return ObsState.Idle;
        lock (_gate)
        {
            if (log.FullName == _lastPath && log.Length == _lastLength)
                return _last;
            try
            {
                // OBS keeps its log open for writing.
                using var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                _last = Read(reader.ReadToEnd());
                (_lastPath, _lastLength) = (log.FullName, log.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Unreadable for a moment: idle, asked again next time.
                return ObsState.Idle;
            }
            return _last;
        }
    }

    private static bool IsObsRunning() => ProcessNames.Any(name =>
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
            process.Dispose();
        return processes.Length > 0;
    });
}

public sealed record ObsState(bool Streaming, bool Recording, bool ReplayBuffer)
{
    public static ObsState Idle { get; } = new(false, false, false);
}
