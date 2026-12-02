using System.Text;
using Microsoft.Win32;
using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Clips;

// Where capture apps save recordings (#106), read-only. Windows' real Videos and Documents folders
// come from the known-folder API (Environment.GetFolderPath), so a Videos folder moved to another
// drive is found. OBS's and NVIDIA's own settings are read; the other apps are their documented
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
    private const string SteelSeries = "SteelSeries Moments";
    private const string Discord = "Discord";

    private const string ShadowPlayKey = @"Software\NVIDIA Corporation\Global\ShadowPlay\NVSPCAPS";
    private const string ShadowPlayPathValue = "DefaultPathW";

    private static string Videos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    private static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public IReadOnlyList<Func<IEnumerable<RecordingFolderCandidate>>> Sources { get; } =
    [
        ObsFolders,
        () => [new(Streamlabs, Path.Combine(Documents, "Streamlabs", "Recordings"), false)],
        ShadowPlayFolders,
        () => [new(Amd, Path.Combine(Videos, "Radeon ReLive"), true)],
        () => [new(Medal, Path.Combine(Videos, "Medal"), true), new(Medal, @"C:\Medal", true)],
        () => [new(XboxGameBar, Path.Combine(Videos, "Captures"), false)],
        () => [new(Overwolf, Path.Combine(Videos, "Overwolf"), true)],
        () => [new(XSplit, Path.Combine(Videos, "XSplit"), false)],
        () => [new(Bandicam, Path.Combine(Documents, "Bandicam"), false)],
        () => [new(SteelSeries, Path.Combine(Videos, "SteelSeries Moments"), true)],
        () => [new(Discord, Path.Combine(Videos, "Discord Clips"), true)],
    ];

    // ShadowPlay sorts by game, so its folder comes with its subfolders. The one set in NVIDIA's app is
    // in the registry; Videos\NVIDIA is its default. The whole Videos folder (films, family videos) is
    // never suggested with its subfolders.
    private static IEnumerable<RecordingFolderCandidate> ShadowPlayFolders()
    {
        yield return new RecordingFolderCandidate(ShadowPlay, Path.Combine(Videos, "NVIDIA"), true);
        if (!OperatingSystem.IsWindows())
            yield break;
        using var key = Registry.CurrentUser.OpenSubKey(ShadowPlayKey);
        if (ShadowPlayPath(key?.GetValue(ShadowPlayPathValue) as byte[]) is { } path)
            yield return new RecordingFolderCandidate(ShadowPlay, path,
                !string.Equals(Path.TrimEndingDirectorySeparator(path), Videos, StringComparison.OrdinalIgnoreCase));
    }

    // NVIDIA stores the folder as raw UTF-16 bytes, ended by a zero.
    public static string? ShadowPlayPath(byte[]? value)
    {
        var path = value is null ? string.Empty : Encoding.Unicode.GetString(value).Split('\0')[0].Trim();
        return path.Length > 0 ? path : null;
    }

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
