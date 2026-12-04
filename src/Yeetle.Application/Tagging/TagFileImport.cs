using Yeetle.Application.Diagnostics;
using Yeetle.Domain.Tagging;

namespace Yeetle.Application.Tagging;

// A tags file that cannot be read: bad JSON, or an entry that is not a box or a tag. The message
// says where, for the person editing the file.
public sealed class TagFileException(string message, Exception? inner = null) : Exception(message, inner);

// The tags files (spec §6): the starter tags shipped inside Yeetle (the general boxes and one file
// per game, #104), and the user's own file, which anyone can edit with a text editor.
public interface ITagFiles
{
    string UserFilePath { get; }

    // The copy of the starter tags kept beside the user's own, for "Reset tags..." (#69 review).
    string DefaultCopyPath { get; }

    // Blocking. All throw TagFileException when a file cannot be read as a vocabulary.
    VocabularyTemplate LoadGeneral();

    // The shipped games, in the order they are offered.
    IReadOnlyList<StarterGame> LoadStarterGames();

    // Blocking. The names of every game Yeetle itself knows: the shipped starter games and known games.
    IReadOnlySet<string> LoadShippedGameNames();

    // Blocking. How each game is recognized for pre-tagging (#127): the starter files and the user's file.
    IReadOnlyList<GameSignature> LoadGameSignatures();

    // Written with the starter tags first when it is missing.
    VocabularyTemplate LoadUserFile(VocabularyTemplate starter);

    // Any tags file the user picked.
    VocabularyTemplate Load(string path);

    // Blocking. Writes the starter tags to DefaultCopyPath, so it always matches this Yeetle and the
    // chosen games.
    void WriteDefaultCopy(VocabularyTemplate starter);
}

public interface IVocabularyImportStore
{
    // Blocking. Plans and applies the merge in one transaction (VocabularyMerge), and returns how
    // many tags were added.
    int AddMissing(VocabularyTemplate template);

    // Blocking. Makes the vocabulary match the template in one transaction (VocabularyReset).
    (int Added, int Retired) Reset(VocabularyTemplate template);

    // Blocking. Whether the library has any box or tag, and the live tags of its top Game box (#104).
    LibraryGames Games(string gameBox);

    // Blocking. Of these paths, those imported once whose box or tag was deleted since (#104).
    IReadOnlySet<string> RetiredPaths(IReadOnlyCollection<string> paths);

    // Blocking. Brings back the deleted boxes and tags imported once at these paths: a game added
    // again in the Tag Manager (#104). Hotkeys freed by the delete stay free.
    void Revive(IReadOnlyCollection<string> paths);
}

// AddedTags were added to the library and RetiredBoxesAndTags deleted from it (a reset); Problem is
// set when a file could not be read.
public sealed record TagImportResult(int AddedTags, string? Problem = null, int RetiredBoxesAndTags = 0)
{
    public static TagImportResult operator +(TagImportResult a, TagImportResult b) =>
        new(a.AddedTags + b.AddedTags, a.Problem ?? b.Problem, a.RetiredBoxesAndTags + b.RetiredBoxesAndTags);
}

// What the start's import did, and the starter games it used; Inferred when they were worked out
// from the library and should now be saved in the settings.
public sealed record StartImport(TagImportResult Result, IReadOnlyList<string> ChosenGames, bool Inferred);

// Adds what the tags files have and the library does not (spec §6). Never removes or changes a
// tag, and never brings back one the user renamed or deleted; only a reset, asked for by the user
// in the Tag Manager, makes the vocabulary match a file.
public sealed class TagFileImport(ITagFiles files, IVocabularyImportStore store, ILog log)
{
    public string UserFilePath => files.UserFilePath;

    // Where the tags files are: the file picker of the Tag Manager opens there.
    public string FolderPath => Path.GetDirectoryName(files.UserFilePath) ?? string.Empty;

    // Blocking; at every start, before any screen loads the tags. chosenGames are the starter games
    // the user picked (#104); null when the settings have none yet, and then they are inferred once
    // from the library and returned, for the caller to save. The starter tags come first, so a newer
    // Yeetle's additions arrive even when the user's file is older; games not chosen are imported
    // from neither. A problem is logged and never stops the app.
    public StartImport ImportAtStart(IReadOnlyList<string>? chosenGames)
    {
        IReadOnlyList<StarterGame> shipped;
        VocabularyTemplate general;
        try
        {
            shipped = files.LoadStarterGames();
            general = files.LoadGeneral();
        }
        catch (TagFileException e)
        {
            // Only a broken build can get here: the starter files are inside Yeetle.
            log.Error($"The starter tags could not be read: {e.Message}");
            return new StartImport(new TagImportResult(0, e.Message), chosenGames ?? [], false);
        }
        var inferred = chosenGames is null;
        var chosen = chosenGames ?? StarterTags.InferChosen(shipped, store.Games(StarterTags.GameBox));
        if (inferred)
            log.Info($"Starter games inferred from the library: {string.Join(", ", chosen)}.");
        var starter = StarterTags.Compose(general, shipped, chosen);
        try
        {
            files.WriteDefaultCopy(starter);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error("The copy of the starter tags could not be written.", e);
        }
        var result = Import(() => starter, "starter tags")
            + Import(() => StarterTags.WithoutUnchosen(files.LoadUserFile(starter), shipped, chosen), files.UserFilePath);
        return new StartImport(result, StillChosen(chosen, shipped), inferred);
    }

    // Blocking. The games Yeetle ships, for the setup's "What do you play?" (#107): empty when the
    // starter files cannot be read (logged).
    public IReadOnlyList<StarterGame> StarterGames()
    {
        try
        {
            return files.LoadStarterGames();
        }
        catch (TagFileException e)
        {
            log.Error($"The starter tags could not be read: {e.Message}");
            return [];
        }
    }

    // Blocking. "Add a game" (#104): the shipped games not chosen, or chosen and deleted since, by name.
    public IReadOnlyList<StarterGame> GamesToAdd(IReadOnlyList<string> chosen)
    {
        var shipped = StarterGames();
        var kept = StillChosen(chosen, shipped).ToHashSet();
        return shipped.Where(g => !kept.Contains(g.Id)).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // Blocking. Imports a shipped game's tags, bringing back those deleted before, and returns the
    // chosen games with it, for the caller to save.
    public StartImport AddGame(string id, IReadOnlyList<string> chosen)
    {
        var shipped = StarterGames();
        if (shipped.FirstOrDefault(g => g.Id == id) is not { } game)
            return new StartImport(new TagImportResult(0), chosen, false);
        var result = Read(game.Name, () =>
        {
            store.Revive(VocabularyMerge.PathsOf(game.Template).ToList());
            return new TagImportResult(0);
        }) + Import(() => game.Template, game.Name);
        return new StartImport(result, [.. StillChosen(chosen, shipped).Append(id).Distinct()], false);
    }

    // A chosen game whose tag the user deleted leaves the choice, so it is not imported again (#104).
    // A rename keeps it: the tag is found by the path it was imported at.
    private List<string> StillChosen(IReadOnlyList<string> chosen, IReadOnlyList<StarterGame> shipped)
    {
        var byId = shipped.ToDictionary(g => g.Id);
        var retired = store.RetiredPaths(shipped.Select(GamePath).ToList());
        return chosen.Where(id => !byId.TryGetValue(id, out var game) || !retired.Contains(GamePath(game))).ToList();
    }

    private static string GamePath(StarterGame game) => VocabularyMerge.PathOf([StarterTags.GameBox, game.Name]);

    // Blocking. The user's file, as it is: what they wrote there is theirs.
    public TagImportResult ImportUserFile() => Import(() => files.Load(files.UserFilePath), files.UserFilePath);

    // Blocking. "Add tags...": what the picked file has and the library does not.
    public TagImportResult ImportFile(string path) => Import(() => files.Load(path), path);

    // Blocking. "Reset tags...": the vocabulary becomes what the picked file has.
    public TagImportResult ResetFromFile(string path) => Read(path, () =>
    {
        var (added, retired) = store.Reset(files.Load(path));
        log.Info($"Tags reset from {path}: {added} tags added, {retired} boxes and tags deleted.");
        return new TagImportResult(added, RetiredBoxesAndTags: retired);
    });

    private TagImportResult Import(Func<VocabularyTemplate> load, string source) => Read(source, () =>
    {
        var added = store.AddMissing(load());
        if (added > 0)
            log.Info($"{added} tags added from the {source}.");
        return new TagImportResult(added);
    });

    private TagImportResult Read(string source, Func<TagImportResult> work)
    {
        try
        {
            return work();
        }
        catch (TagFileException e)
        {
            log.Error($"Tags file {source} could not be read: {e.Message}");
            return new TagImportResult(0, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error($"Tags file {source} could not be opened.", e);
            return new TagImportResult(0, e.Message);
        }
    }
}
