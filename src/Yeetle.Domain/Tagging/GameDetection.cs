namespace Yeetle.Domain.Tagging;

// How a game can be recognized (#127): its tag's name in the Game box, the names of its programs,
// and other names it goes by in folders, file names and OBS scenes ("CS2", "Tarkov").
public sealed record GameSignature(string Game, IReadOnlyList<string> Programs, IReadOnlyList<string> Names);

// What is known about the moment a clip was recorded. RunningPrograms is only known for a clip
// that has just landed; the OBS parts come from OBS's log; RelativePath is the clip's path inside
// its source folder.
public sealed record GameEvidence(
    string RelativePath,
    IReadOnlyCollection<string> RunningPrograms,
    string? ObsScene,
    IReadOnlyCollection<string> ObsCapturePrograms);

// Finds the game of a clip (#127), or nothing: never a guess. The sources go from the most
// reliable to the least: the game running when the clip landed, the capture app's folder and file
// names, the OBS scene, then the programs OBS capture sources point at (a source may point at a game
// that is not being played). The first source that names any game decides; when it names several,
// the next sources narrow them down, and if none leaves exactly one, there is no game.
public static class GameDetector
{
    // A name must be this long to be found inside a longer text (a scene "[GS] Arc Raiders" or a
    // file "Escape From Tarkov 2026.01.01…"); shorter ones ("CS2") must be the whole text.
    private const int MinPartialLength = 4;

    public static string? Detect(IReadOnlyList<GameSignature> games, GameEvidence evidence)
    {
        var sources = new[]
        {
            ByPrograms(games, evidence.RunningPrograms),
            ByPath(games, evidence.RelativePath),
            evidence.ObsScene is { } scene ? ByText(games, scene) : [],
            ByPrograms(games, evidence.ObsCapturePrograms),
        };
        HashSet<string>? candidates = null;
        foreach (var found in sources.Where(s => s.Count > 0))
        {
            if (candidates is null)
                candidates = [.. found];
            else if (candidates.Overlaps(found))
                candidates.IntersectWith(found);
            if (candidates.Count == 1)
                return candidates.Single();
        }
        return null;
    }

    // Letters and digits only, lower case: "Counter-Strike 2" and "counterstrike2" are the same.
    public static string Normalize(string text) =>
        string.Concat(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

    private static HashSet<string> ByPrograms(IReadOnlyList<GameSignature> games, IReadOnlyCollection<string> programs)
    {
        var running = programs.Select(ProgramName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return games.Where(g => g.Programs.Any(p => running.Contains(ProgramName(p)))).Select(g => g.Game).ToHashSet();
    }

    // A folder of the path that is the game's name (ShadowPlay, Medal, AMD), or a file name that
    // starts with it (ShadowPlay).
    private static HashSet<string> ByPath(IReadOnlyList<GameSignature> games, string relativePath)
    {
        var parts = relativePath.Split('\\', '/');
        var folders = parts[..^1].Select(Normalize).ToHashSet();
        var file = Normalize(Path.GetFileNameWithoutExtension(parts[^1]));
        return games.Where(g => NamesOf(g).Any(n => folders.Contains(n) || (n.Length >= MinPartialLength && file.StartsWith(n, StringComparison.Ordinal))))
            .Select(g => g.Game).ToHashSet();
    }

    // A scene named after the game: "Arc Raiders", "[GS] Arc Raiders", "Tarkov scenes".
    private static HashSet<string> ByText(IReadOnlyList<GameSignature> games, string text)
    {
        var normalized = Normalize(text);
        return games.Where(g => NamesOf(g).Any(n => normalized == n || (n.Length >= MinPartialLength && normalized.Contains(n, StringComparison.Ordinal))))
            .Select(g => g.Game).ToHashSet();
    }

    private static IEnumerable<string> NamesOf(GameSignature game) =>
        game.Names.Append(game.Game).Select(Normalize).Where(n => n.Length > 0);

    // "C:\Games\cs2.exe", "cs2.exe" and "CS2" are the same program.
    private static string ProgramName(string program) => Path.GetFileNameWithoutExtension(program.Trim());
}
