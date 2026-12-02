using System.Globalization;
using System.Text.RegularExpressions;
using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Clips;

// What OBS was doing at a moment (#127), read from its logs in %APPDATA%\obs-studio\logs: one file
// per OBS run, named by its start ("2026-12-01 19-57-07.txt"), each line starting with the time
// ("19:57:11.146: "). Lines used, as seen in real logs (2026-12-01):
//   "Switched to scene 'Arc Raiders'" or "User switched to scene '…'"
//   "[window-capture: 'Game'] update settings:" then "	executable: PioneerGame.exe"
//   "[game-capture: 'Game'] attempting to hook process: PioneerGame.exe"
// Local and read-only; nothing else from the logs is kept.
public sealed partial class ObsLogHistory : IObsHistory
{
    private const string FileNameFormat = "yyyy-MM-dd HH-mm-ss";
    private const string LineTimeFormat = @"hh\:mm\:ss\.fff";
    private const int LineTimeLength = 12;
    private const string LineTimeSeparator = ": ";
    private const string ExecutablePrefix = "\texecutable: ";

    // A clip recorded this long after a log's last line still belongs to that OBS run (OBS writes
    // nothing while a stream runs quietly).
    private static readonly TimeSpan QuietSlack = TimeSpan.FromHours(12);

    // Logs older than this are not read: their clips were imported long ago.
    private static readonly TimeSpan KeptFor = TimeSpan.FromDays(60);

    private readonly string _folder;
    private readonly Dictionary<string, (long Length, Run Run)> _runs = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public ObsLogHistory()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "logs"))
    {
    }

    public ObsLogHistory(string folder) => _folder = folder;

    public ObsMoment? At(DateTime localTime)
    {
        lock (_gate)
        {
            var run = Runs().Where(r => r.Start <= localTime).MaxBy(r => r.Start);
            return run is not null && localTime <= run.End + QuietSlack ? run.At(localTime) : null;
        }
    }

    // One OBS run's scene switches and capture sources, in time order.
    public sealed class Run(DateTime start)
    {
        public DateTime Start { get; } = start;
        public DateTime End { get; set; } = start;
        public List<(DateTime At, string Scene)> Scenes { get; } = [];
        public List<(DateTime At, string Source, string Program)> Captures { get; } = [];

        public ObsMoment At(DateTime time)
        {
            var scene = Scenes.LastOrDefault(s => s.At <= time).Scene;
            var programs = Captures.Where(c => c.At <= time)
                .GroupBy(c => c.Source)
                .Select(g => g.Last().Program)
                .ToList();
            return new ObsMoment(scene, programs);
        }
    }

    // Reads one log. Times past midnight belong to the next day.
    public static Run Parse(DateTime start, IEnumerable<string> lines)
    {
        var run = new Run(start);
        var day = start.Date;
        var previous = start.TimeOfDay;
        string? settingsOf = null;
        foreach (var line in lines)
        {
            if (line.Length < LineTimeLength + LineTimeSeparator.Length
                || !TimeSpan.TryParseExact(line[..LineTimeLength], LineTimeFormat, CultureInfo.InvariantCulture, out var time))
                continue;
            if (time < previous)
                day = day.AddDays(1);
            previous = time;
            var at = day + time;
            run.End = at;
            var text = line[(LineTimeLength + LineTimeSeparator.Length)..];
            if (SceneLine().Match(text) is { Success: true } scene)
            {
                run.Scenes.Add((at, scene.Groups["scene"].Value));
                settingsOf = null;
            }
            else if (CaptureLine().Match(text) is { Success: true } capture)
            {
                var source = capture.Groups["source"].Value;
                if (capture.Groups["hooked"].Success)
                    run.Captures.Add((at, source, capture.Groups["hooked"].Value.Trim()));
                settingsOf = capture.Groups["hooked"].Success ? null : source;
            }
            else if (settingsOf is not null && text.StartsWith(ExecutablePrefix, StringComparison.Ordinal))
            {
                run.Captures.Add((at, settingsOf, text[ExecutablePrefix.Length..].Trim()));
                settingsOf = null;
            }
            else if (!text.StartsWith('\t'))
            {
                settingsOf = null;
            }
        }
        return run;
    }

    // Each log read once, again only when it grew.
    private IEnumerable<Run> Runs()
    {
        var folder = new DirectoryInfo(_folder);
        if (!folder.Exists)
            return [];
        var oldest = DateTime.Now - KeptFor;
        var runs = new List<Run>();
        foreach (var file in folder.EnumerateFiles("*.txt"))
        {
            if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), FileNameFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) || start < oldest)
                continue;
            if (!_runs.TryGetValue(file.FullName, out var known) || known.Length != file.Length)
            {
                try
                {
                    // OBS keeps the current log open for writing.
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    var lines = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r'));
                    known = (file.Length, Parse(start, lines));
                    _runs[file.FullName] = known;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
            }
            runs.Add(known.Run);
        }
        return runs;
    }

    [GeneratedRegex("^(?:User s|S)witched to scene '(?<scene>.*)'$")]
    private static partial Regex SceneLine();

    [GeneratedRegex(@"^\[(?:window|game)-capture: '(?<source>.*?)'\] (?:update settings:|attempting to hook process: (?<hooked>.+))$")]
    private static partial Regex CaptureLine();
}
