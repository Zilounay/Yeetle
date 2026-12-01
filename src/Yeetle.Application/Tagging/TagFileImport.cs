using Yeetle.Application.Diagnostics;
using Yeetle.Domain.Tagging;

namespace Yeetle.Application.Tagging;

// A tags file that cannot be read: bad JSON, or an entry that is not a box or a tag. The message
// says where, for the person editing the file.
public sealed class TagFileException(string message, Exception? inner = null) : Exception(message, inner);

// The tags files (spec §6): the default one shipped inside Yeetle, and the user's own copy, which
// anyone can edit with a text editor.
public interface ITagFiles
{
    string UserFilePath { get; }

    // The copy of the shipped file kept beside the user's own, for "Reset tags..." (#69 review).
    string DefaultCopyPath { get; }

    // Blocking. All throw TagFileException when the file cannot be read as a vocabulary.
    VocabularyTemplate LoadDefault();

    // Written from the default first when it is missing.
    VocabularyTemplate LoadUserFile();

    // Any tags file the user picked.
    VocabularyTemplate Load(string path);

    // Blocking. Writes the shipped file to DefaultCopyPath, so it always matches this Yeetle.
    void WriteDefaultCopy();
}

public interface IVocabularyImportStore
{
    // Blocking. Plans and applies the merge in one transaction (VocabularyMerge), and returns how
    // many tags were added.
    int AddMissing(VocabularyTemplate template);

    // Blocking. Makes the vocabulary match the template in one transaction (VocabularyReset).
    (int Added, int Retired) Reset(VocabularyTemplate template);
}

// AddedTags were added to the library and RetiredBoxesAndTags deleted from it (a reset); Problem is
// set when a file could not be read.
public sealed record TagImportResult(int AddedTags, string? Problem = null, int RetiredBoxesAndTags = 0)
{
    public static TagImportResult operator +(TagImportResult a, TagImportResult b) =>
        new(a.AddedTags + b.AddedTags, a.Problem ?? b.Problem, a.RetiredBoxesAndTags + b.RetiredBoxesAndTags);
}

// Adds what the tags files have and the library does not (spec §6). Never removes or changes a
// tag, and never brings back one the user renamed or deleted; only a reset, asked for by the user
// in the Tag Manager, makes the vocabulary match a file.
public sealed class TagFileImport(ITagFiles files, IVocabularyImportStore store, ILog log)
{
    public string UserFilePath => files.UserFilePath;

    // Where the tags files are: the file picker of the Tag Manager opens there.
    public string FolderPath => Path.GetDirectoryName(files.UserFilePath) ?? string.Empty;

    // Blocking; at every start, before any screen loads the tags. The default file comes first, so
    // a newer Yeetle's additions arrive even when the user's copy is older. A problem is logged and
    // never stops the app.
    public TagImportResult ImportAtStart()
    {
        try
        {
            files.WriteDefaultCopy();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error("The copy of the default tags file could not be written.", e);
        }
        return Import(files.LoadDefault, "default tags file") + ImportUserFile();
    }

    // Blocking.
    public TagImportResult ImportUserFile() => Import(files.LoadUserFile, files.UserFilePath);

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
