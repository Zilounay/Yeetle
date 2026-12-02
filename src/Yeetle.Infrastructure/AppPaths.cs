namespace Yeetle.Infrastructure;

// Everything Yeetle writes lives under %LOCALAPPDATA%\Yeetle (spec §10).
public sealed class AppPaths(string root)
{
    // For testing: points Yeetle at a throwaway folder, so a test run never touches the real
    // library, settings or backups.
    public const string DataFolderVariable = "YEETLE_DATA_FOLDER";

    private const string AppFolderName = "Yeetle";

    public static AppPaths Default { get; } = new(
        Environment.GetEnvironmentVariable(DataFolderVariable) is { Length: > 0 } testFolder
            ? Path.GetFullPath(testFolder)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName));

    public string Root { get; } = root;

    public string Database => Path.Combine(Root, "yeetle.db");

    public string Settings => Path.Combine(Root, "settings.json");

    // The user's own tags file (spec §6), written from the default one at first start.
    public string Tags => Path.Combine(Root, "tags.json");

    // A copy of the tags file shipped with Yeetle, written at every start beside the user's own, so
    // "Reset tags..." can pick it (#69 review).
    public string DefaultTags => Path.Combine(Root, "default-tags.json");

    // Usage statistics (spec §10), apart from the library.
    public string Statistics => Path.Combine(Root, "statistics.db");

    public string Backups => Path.Combine(Root, "Backups");

    public string Logs => Path.Combine(Root, "Logs");

    // Holds the path of a backup to restore at the next start (#20).
    public string RestorePending => Path.Combine(Root, "restore-pending.txt");
}
