using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Clips;

// Where capture apps save recordings (#106), read-only. Windows' real Videos and Documents folders
// come from the known-folder API (Environment.GetFolderPath), so a Videos folder moved to another
// drive is found. Only OBS's own settings are read so far; the other apps are their documented
// defaults (not yet checked on a real install for a changed folder; see issue #106).
public sealed class CaptureAppFolders : IRecordingFolderSources
{
    private const string Obs = "OBS Studio";
    private const string Streamlabs = "Streamlabs";
    private const string ShadowPlay = "NVIDIA ShadowPlay";
    private const string Amd = "AMD ReLive";
    private const string Medal = "Medal";
    private const string XboxGameBar = "Xbox Game Bar";
    private const string Overwolf = "Outplayed / Overwolf";
    private const string XSplit = "XSplit";
    private const string Bandicam = "Bandicam";

    private static string Videos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    private static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public IReadOnlyList<Func<IEnumerable<RecordingFolderCandidate>>> Sources { get; } =
    [
        ObsFolders,
        () => [new(Streamlabs, Path.Combine(Documents, "Streamlabs", "Recordings"), false)],
        // ShadowPlay sorts by game; its default is Videos, kept to the NVIDIA folder here so the whole
        // Videos folder (films, family videos) is never suggested with its subfolders.
        () => [new(ShadowPlay, Path.Combine(Videos, "NVIDIA"), true)],
        () => [new(Amd, Path.Combine(Videos, "Radeon ReLive"), true)],
        () => [new(Medal, Path.Combine(Videos, "Medal"), true), new(Medal, @"C:\Medal", true)],
        () => [new(XboxGameBar, Path.Combine(Videos, "Captures"), false)],
        () => [new(Overwolf, Path.Combine(Videos, "Overwolf"), true)],
        () => [new(XSplit, Path.Combine(Videos, "XSplit"), false)],
        () => [new(Bandicam, Path.Combine(Documents, "Bandicam"), false)],
    ];

    // Every OBS profile's recording folder: Simple output mode uses [SimpleOutput] FilePath,
    // Advanced uses [AdvOut] RecFilePath; unset means the Videos folder.
    private static IEnumerable<RecordingFolderCandidate> ObsFolders()
    {
        var profiles = Path.Combine(AppData, "obs-studio", "basic", "profiles");
        if (!Directory.Exists(profiles))
            yield break;
        foreach (var ini in Directory.EnumerateFiles(profiles, "basic.ini", SearchOption.AllDirectories))
        {
            var path = ObsRecordingPath(File.ReadAllText(ini));
            yield return new RecordingFolderCandidate(Obs, string.IsNullOrWhiteSpace(path) ? Videos : path, false);
        }
    }

    // The recording folder of one OBS profile's basic.ini; null when it has none.
    public static string? ObsRecordingPath(string ini)
    {
        var sections = IniSections(ini);
        var advanced = sections.TryGetValue("Output", out var output)
            && output.TryGetValue("Mode", out var mode)
            && string.Equals(mode, "Advanced", StringComparison.OrdinalIgnoreCase);
        var (section, key) = advanced ? ("AdvOut", "RecFilePath") : ("SimpleOutput", "FilePath");
        return sections.TryGetValue(section, out var values) && values.TryGetValue(key, out var path) ? path : null;
    }

    private static Dictionary<string, Dictionary<string, string>> IniSections(string ini)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in ini.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections[line[1..^1]] = current;
            }
            else if (line.IndexOf('=') is var equals and > 0)
            {
                current[line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }
        }
        return sections;
    }
}
