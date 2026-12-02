namespace Yeetle.Domain.Tagging;

// How a game can be recognized (#127): its tag's name in the Game box, the names of its program
// files, and other names it goes by ("CS2", "Tarkov").
public sealed record GameSignature(string Game, IReadOnlyList<string> Programs, IReadOnlyList<string> Names);

// A program running on the PC: its file ("PioneerGame.exe") and the name Windows shows for it in
// Task Manager, its description ("ARC Raiders"). Window titles are not used: a browser tab titled
// "Escape from Tarkov wiki" is not the game.
public sealed record RunningApp(string Program, IReadOnlyList<string> DisplayNames)
{
    // The folders of the program's path, e.g. ["C:", "Program Files (x86)", "Steam", "steamapps", "common",
    // "Arc Raiders", "PioneerGame", "Binaries", "Win64"]: games install in a folder named after them.
    public IReadOnlyList<string> Folders { get; init; } = [];
}

// What is known about the moment a clip was recorded. RunningGames are the games seen running then
// (Yeetle notes them while it runs, and looks again for a clip that has just landed); the OBS parts
// come from OBS's log; RelativePath is the clip's path inside its source folder.
public sealed record GameEvidence(
    string RelativePath,
    IReadOnlyCollection<string> RunningGames,
    string? ObsScene,
    IReadOnlyCollection<string> ObsCapturePrograms);

// Finds the game of a clip (#127), or nothing: never a guess. Programs are trusted over names: a game
// can be played on the wrong OBS scene, never in the wrong program (ZiL, 2026-12-02). So the sources go:
// the games running when the clip was recorded, the programs OBS was capturing then, the capture app's
// folder and file names, and last the OBS scene. The first source that names any game decides; when it
// names several, the next sources narrow them down, and if none leaves exactly one, there is no game.
public static class GameDetector
{
    // A name must be this long to be found inside a longer text (a scene "[GS] Arc Raiders", a file
    // "Escape From Tarkov 2026.01.01…"); shorter ones ("CS2")
    // must be the whole text.
    private const int MinPartialLength = 4;

    // A folder name must be at least this long to name a game: shorter ones ("repo", "rust", "peak") are
    // too common in other programs' paths.
    private const int MinFolderLength = 5;

    public static string? Detect(IReadOnlyList<GameSignature> games, GameEvidence evidence)
    {
        var known = games.Select(g => g.Game).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sources = new[]
        {
            evidence.RunningGames.Where(known.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase),
            ByPrograms(games, evidence.ObsCapturePrograms),
            ByPath(games, evidence.RelativePath),
            evidence.ObsScene is { } scene ? ByText(games, [scene]) : [],
        };
        HashSet<string>? candidates = null;
        foreach (var found in sources.Where(s => s.Count > 0))
        {
            if (candidates is null)
                candidates = new HashSet<string>(found, StringComparer.OrdinalIgnoreCase);
            else if (candidates.Overlaps(found))
                candidates.IntersectWith(found);
            if (candidates.Count == 1)
                return games.First(g => string.Equals(g.Game, candidates.Single(), StringComparison.OrdinalIgnoreCase)).Game;
        }
        return null;
    }

    // Folders capture apps make for what is not a game (ShadowPlay files desktop recordings there).
    private static readonly IReadOnlySet<string> NotGames = new HashSet<string> { "desktop" };

    // The game a capture app's folder is named after (Videos\NVIDIA\World Of Warcraft), exactly; null
    // when it is no known game (#107).
    public static string? GameOfFolder(IReadOnlyList<GameSignature> games, string folder)
    {
        var name = Normalize(folder);
        return name.Length == 0 || NotGames.Contains(name) ? null : games.FirstOrDefault(g => NamesOf(g).Contains(name))?.Game;
    }

    // The games among running programs: by program file, or by the name Windows shows for it.
    public static IReadOnlySet<string> GamesIn(IReadOnlyList<GameSignature> games, IReadOnlyCollection<RunningApp> apps)
    {
        var found = ByPrograms(games, apps.Select(a => a.Program).ToList());
        found.UnionWith(ByText(games, apps.SelectMany(a => a.DisplayNames).ToList()));
        found.UnionWith(ByFolders(games, apps.SelectMany(a => a.Folders).ToHashSet()));
        return found;
    }

    // Letters and digits only, lower case: "Counter-Strike 2" and "counterstrike2" are the same.
    public static string Normalize(string text) =>
        string.Concat(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

    private static HashSet<string> ByPrograms(IReadOnlyList<GameSignature> games, IReadOnlyCollection<string> programs)
    {
        var running = programs.Select(ProgramName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return games.Where(g => g.Programs.Any(p => running.Contains(ProgramName(p))))
            .Select(g => g.Game).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // A folder of a running program's path that is exactly a game's name: "steamappsmmonArc Raiders",
    // "Riot Gameseague of legends", "d:gamesscape from Tarkov". Exact only, so a publisher's folder
    // ("Riot Games") or an engine's ("Binaries") never matches, and short names are left out: a folder
    // "repo" or "rust" in a developer's path is not R.E.P.O. or Rust.
    private static HashSet<string> ByFolders(IReadOnlyList<GameSignature> games, IReadOnlySet<string> folders)
    {
        var normalized = folders.Select(Normalize).Where(f => f.Length >= MinFolderLength).ToHashSet();
        return games.Where(g => NamesOf(g).Any(normalized.Contains)).Select(g => g.Game).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // A folder of the path that is the game's name (ShadowPlay, Medal, AMD), or a file name that
    // starts with it (ShadowPlay).
    private static HashSet<string> ByPath(IReadOnlyList<GameSignature> games, string relativePath)
    {
        var parts = relativePath.Split('\\', '/');
        var folders = parts[..^1].Select(Normalize).ToHashSet();
        var file = Normalize(Path.GetFileNameWithoutExtension(parts[^1]));
        return games.Where(g => NamesOf(g).Any(n => folders.Contains(n) || (n.Length >= MinPartialLength && file.StartsWith(n, StringComparison.Ordinal))))
            .Select(g => g.Game).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // A text named after the game: a scene "Arc Raiders" or "[GS] Arc Raiders", a description "ARC Raiders".
    private static HashSet<string> ByText(IReadOnlyList<GameSignature> games, IReadOnlyCollection<string> texts)
    {
        var normalized = texts.Select(Normalize).Where(t => t.Length > 0).ToList();
        return games.Where(g => NamesOf(g).Any(n => normalized.Any(t => t == n || (n.Length >= MinPartialLength && t.Contains(n, StringComparison.Ordinal)))))
            .Select(g => g.Game).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> NamesOf(GameSignature game) =>
        game.Names.Append(game.Game).Select(Normalize).Where(n => n.Length > 0);

    // "C:\Games\cs2.exe", "cs2.exe" and "CS2" are the same program.
    private static string ProgramName(string program) => Path.GetFileNameWithoutExtension(program.Trim());
}
