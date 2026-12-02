using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Tagging;

namespace Yeetle.Infrastructure.Tagging;

// Tags files in JSON (spec §6), with // notes and trailing commas allowed so people can edit them
// by hand. The format is described in Starter/tags-file-header.txt, written at the top of the
// user's file.
public sealed class JsonTagFiles(AppPaths paths) : ITagFiles
{
    // The embedded starter files (see the .csproj): general.json and one file per game.
    private const string StarterPrefix = "Yeetle.Infrastructure.Starter.";
    private const string GeneralFile = "general.json";
    private const string HeaderFile = "tags-file-header.txt";
    private const string JsonExtension = ".json";

    // A written file keeps lists of plain tags to about this many characters per line.
    private const int LineWidth = 110;
    private const int IndentWidth = 2;

    // Names keep their accents and apostrophes as typed (Bel'Veth), not \u escapes.
    private static readonly JsonSerializerOptions QuoteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private const string BoxesKey = "boxes";
    private const string BoxKey = "box";
    private const string PickKey = "pick";
    private const string RequiredKey = "required";
    private const string TagsKey = "tags";
    private const string TagKey = "tag";
    // How a game is recognized for pre-tagging (#127): { "detect": { "programs": [...], "names": [...] } }.
    private const string DetectKey = "detect";
    private const string ProgramsKey = "programs";
    private const string NamesKey = "names";
    private const string PickOne = "one";
    private const string PickMany = "many";

    // How an entry's place is written in a message: Game › Counter-Strike 2 › Map.
    private const string PlaceSeparator = " › ";

    private static readonly JsonDocumentOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string UserFilePath => paths.Tags;

    public string DefaultCopyPath => paths.DefaultTags;

    public VocabularyTemplate LoadGeneral() => Parse(Resource(StarterPrefix + GeneralFile));

    // In the order of their names, so a game added later needs nothing but its file.
    public IReadOnlyList<StarterGame> LoadStarterGames() =>
        typeof(JsonTagFiles).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(StarterPrefix, StringComparison.Ordinal) && n.EndsWith(JsonExtension, StringComparison.Ordinal))
            .Select(n => n[StarterPrefix.Length..^JsonExtension.Length])
            .Where(id => id != Path.GetFileNameWithoutExtension(GeneralFile))
            .Select(id => new StarterGame(id, Parse(Resource(StarterPrefix + id + JsonExtension))))
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public VocabularyTemplate LoadUserFile(VocabularyTemplate starter)
    {
        if (!File.Exists(paths.Tags))
        {
            Directory.CreateDirectory(paths.Root);
            File.WriteAllText(paths.Tags, Format(starter));
        }
        return Parse(File.ReadAllText(paths.Tags));
    }

    public VocabularyTemplate Load(string path) => Parse(File.ReadAllText(path));

    // Only written when it differs, so a start does not touch the disk for nothing.
    public void WriteDefaultCopy(VocabularyTemplate starter)
    {
        var text = Format(starter);
        if (File.Exists(paths.DefaultTags) && File.ReadAllText(paths.DefaultTags) == text)
            return;
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.DefaultTags, text);
    }

    // A tags file people can read and edit: the notes on the format first, a box or a tag with
    // boxes per line group, and lists of plain tags on as few lines as fit.
    public static string Format(VocabularyTemplate template)
    {
        var text = new StringBuilder(Resource(StarterPrefix + HeaderFile).TrimEnd()).Append("\n\n{\n");
        text.Append(Indent(1)).Append(Quote(BoxesKey)).Append(": [\n");
        AppendBoxes(text, template.Boxes, 2);
        text.Append(Indent(1)).Append("]\n}\n");
        return text.ToString();
    }

    private static void AppendBoxes(StringBuilder text, IReadOnlyList<TemplateBox> boxes, int depth)
    {
        for (var i = 0; i < boxes.Count; i++)
        {
            var box = boxes[i];
            text.Append(Indent(depth)).Append("{ ").Append(Quote(BoxKey)).Append(": ").Append(Quote(box.Name));
            if (box.Rule == BoxRule.PickOne)
                text.Append(", ").Append(Quote(PickKey)).Append(": ").Append(Quote(PickOne));
            if (box.Required)
                text.Append(", ").Append(Quote(RequiredKey)).Append(": true");
            text.Append(", ").Append(Quote(TagsKey)).Append(": ");
            AppendTags(text, box.Tags, depth);
            text.Append(" }").Append(i < boxes.Count - 1 ? ",\n" : "\n");
        }
    }

    private static void AppendTags(StringBuilder text, IReadOnlyList<TemplateTag> tags, int depth)
    {
        if (tags.All(t => t.Boxes.Count == 0))
        {
            AppendNames(text, tags.Select(t => t.Name).ToList(), depth);
            return;
        }
        text.Append("[\n");
        for (var i = 0; i < tags.Count; i++)
        {
            var tag = tags[i];
            text.Append(Indent(depth + 1));
            if (tag.Boxes.Count == 0)
                text.Append(Quote(tag.Name));
            else
                AppendTagWithBoxes(text, tag, depth + 1);
            text.Append(i < tags.Count - 1 ? ",\n" : "\n");
        }
        text.Append(Indent(depth)).Append(']');
    }

    // { "tag": "Rifle", "tags": [...], "boxes": [...] }: the tag's unnamed box is its "tags".
    private static void AppendTagWithBoxes(StringBuilder text, TemplateTag tag, int depth)
    {
        text.Append("{ ").Append(Quote(TagKey)).Append(": ").Append(Quote(tag.Name));
        var direct = tag.Boxes.FirstOrDefault(b => b.Name.Length == 0);
        if (direct is not null)
        {
            text.Append(", ").Append(Quote(TagsKey)).Append(": ");
            AppendTags(text, direct.Tags, depth);
        }
        var named = tag.Boxes.Where(b => b.Name.Length > 0).ToList();
        if (named.Count > 0)
        {
            text.Append(", ").Append(Quote(BoxesKey)).Append(": [\n");
            AppendBoxes(text, named, depth + 1);
            text.Append(Indent(depth)).Append(']');
        }
        text.Append(" }");
    }

    // ["A", "B", ...], wrapped onto further lines past LineWidth.
    private static void AppendNames(StringBuilder text, IReadOnlyList<string> names, int depth)
    {
        var quoted = names.Select(Quote).ToList();
        var oneLine = $"[{string.Join(", ", quoted)}]";
        if (oneLine.Length <= LineWidth)
        {
            text.Append(oneLine);
            return;
        }
        text.Append("[\n");
        var line = new StringBuilder();
        for (var i = 0; i < quoted.Count; i++)
        {
            var item = quoted[i] + (i < quoted.Count - 1 ? "," : string.Empty);
            if (line.Length > 0 && line.Length + 1 + item.Length > LineWidth)
            {
                text.Append(Indent(depth + 1)).Append(line).Append('\n');
                line.Clear();
            }
            line.Append(line.Length > 0 ? " " : string.Empty).Append(item);
        }
        text.Append(Indent(depth + 1)).Append(line).Append('\n').Append(Indent(depth)).Append(']');
    }

    private static string Indent(int depth) => new(' ', depth * IndentWidth);

    private static string Quote(string value) => JsonSerializer.Serialize(value, QuoteOptions);

    private static string Resource(string name)
    {
        using var stream = typeof(JsonTagFiles).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static VocabularyTemplate Parse(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, Options);
        }
        catch (JsonException e)
        {
            // Line numbers count from 0.
            throw new TagFileException($"Line {e.LineNumber + 1}: {e.Message}", e);
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new TagFileException($"The file must be {{ \"{BoxesKey}\": [ ... ] }}.");
            CheckKeys(root, [BoxesKey], string.Empty);
            return new VocabularyTemplate(Boxes(root, BoxesKey, []));
        }
    }

    private static List<TemplateBox> Boxes(JsonElement owner, string key, IReadOnlyList<string> place) =>
        Items(owner, key, place).Select(e => Box(e, place)).ToList();

    private static TemplateBox Box(JsonElement element, IReadOnlyList<string> place)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw Problem(place, $"A box must be {{ \"{BoxKey}\": \"Name\", \"{TagsKey}\": [ ... ] }}.");
        var name = Name(element, BoxKey, place);
        List<string> boxPlace = [.. place, name];
        CheckKeys(element, [BoxKey, PickKey, RequiredKey, TagsKey], Describe(boxPlace));
        var rule = BoxRule.PickMany;
        if (element.TryGetProperty(PickKey, out var pick))
        {
            rule = (pick.ValueKind == JsonValueKind.String ? pick.GetString() : null) switch
            {
                PickOne => BoxRule.PickOne,
                PickMany => BoxRule.PickMany,
                _ => throw Problem(boxPlace, $"\"{PickKey}\" must be \"{PickOne}\" or \"{PickMany}\"."),
            };
        }
        var required = false;
        if (element.TryGetProperty(RequiredKey, out var flag))
        {
            required = flag.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw Problem(boxPlace, $"\"{RequiredKey}\" must be true or false."),
            };
        }
        return new TemplateBox(name, rule, required, Items(element, TagsKey, boxPlace).Select(e => Tag(e, boxPlace)).ToList());
    }

    private static TemplateTag Tag(JsonElement element, IReadOnlyList<string> place)
    {
        if (element.ValueKind == JsonValueKind.String)
            return new TemplateTag(CheckName(element.GetString(), place));
        if (element.ValueKind != JsonValueKind.Object)
            throw Problem(place, $"A tag must be a name in quotes, or {{ \"{TagKey}\": \"Name\", \"{TagsKey}\": [ ... ] }}.");
        var name = Name(element, TagKey, place);
        List<string> tagPlace = [.. place, name];
        CheckKeys(element, [TagKey, TagsKey, BoxesKey, DetectKey], Describe(tagPlace));
        if (element.TryGetProperty(DetectKey, out var detect))
            Detect(detect, tagPlace);
        var boxes = new List<TemplateBox>();
        if (element.TryGetProperty(TagsKey, out _))
            boxes.Add(TemplateBox.Unnamed(Items(element, TagsKey, tagPlace).Select(e => Tag(e, tagPlace)).ToList()));
        boxes.AddRange(Boxes(element, BoxesKey, tagPlace));
        return new TemplateTag(name, boxes);
    }

    // The programs and other names of a game tag (#127). Checked when the file is read, used only by
    // LoadGameSignatures: a tags file adds no detection to the library.
    private static (List<string> Programs, List<string> Names) Detect(JsonElement detect, IReadOnlyList<string> place)
    {
        if (detect.ValueKind != JsonValueKind.Object)
            throw Problem(place, $"\"{DetectKey}\" must be {{ \"{ProgramsKey}\": [ ... ], \"{NamesKey}\": [ ... ] }}.");
        List<string> detectPlace = [.. place, DetectKey];
        CheckKeys(detect, [ProgramsKey, NamesKey], Describe(detectPlace));
        return (Items(detect, ProgramsKey, detectPlace).Select(p => CheckName(p.ValueKind == JsonValueKind.String ? p.GetString() : null, detectPlace)).ToList(),
            Items(detect, NamesKey, detectPlace).Select(n => CheckName(n.ValueKind == JsonValueKind.String ? n.GetString() : null, detectPlace)).ToList());
    }

    // The games of a file's top Game box that say how to recognize them.
    public static IReadOnlyList<GameSignature> GameSignatures(string text)
    {
        Parse(text);
        using var document = JsonDocument.Parse(text, Options);
        return Items(document.RootElement, BoxesKey, [])
            .Where(b => b.TryGetProperty(BoxKey, out var box) && box.GetString() == StarterTags.GameBox)
            .SelectMany(b => Items(b, TagsKey, []))
            .Where(t => t.ValueKind == JsonValueKind.Object && t.TryGetProperty(DetectKey, out _))
            .Select(t =>
            {
                var name = Name(t, TagKey, []);
                var (programs, names) = Detect(t.GetProperty(DetectKey), [name]);
                return new GameSignature(name, programs, names);
            })
            .ToList();
    }

    // Every way to recognize a game (#127): the starter files, the user's tags file, then the known
    // games (known-games.json), merged by game; the first name wins, so a starter game keeps its tag's
    // spelling. A file that cannot be read adds nothing.
    public IReadOnlyList<GameSignature> LoadGameSignatures() =>
        Merge(StarterAndUserSignatures().Concat(KnownGames()));

    private const string KnownGamesResource = "Yeetle.Infrastructure.KnownGames.json";
    private const string GamesKey = "games";
    private const string NameKey = "name";

    // known-games.json: { "games": [ { "name": "Minecraft", "programs": ["minecraft.exe"] } ] }.
    public static IReadOnlyList<GameSignature> KnownGames(string text)
    {
        using var document = JsonDocument.Parse(text, Options);
        return Items(document.RootElement, GamesKey, [])
            .Select(g => new GameSignature(Name(g, NameKey, []),
                Items(g, ProgramsKey, []).Select(p => CheckName(p.GetString(), [])).ToList(), []))
            .ToList();
    }

    public IReadOnlySet<string> LoadShippedGameNames() =>
        LoadStarterGames().Select(g => g.Name).Concat(KnownGames().Select(g => g.Game)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<GameSignature> KnownGames() => KnownGames(Resource(KnownGamesResource));

    private static IReadOnlyList<GameSignature> Merge(IEnumerable<GameSignature> signatures) =>
        signatures.GroupBy(s => s.Game, StringComparer.OrdinalIgnoreCase)
            .Select(g => new GameSignature(g.First().Game, g.SelectMany(s => s.Programs).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                g.SelectMany(s => s.Names).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();

    private List<GameSignature> StarterAndUserSignatures()
    {
        var texts = typeof(JsonTagFiles).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(StarterPrefix, StringComparison.Ordinal) && n.EndsWith(JsonExtension, StringComparison.Ordinal))
            .Select(Resource)
            .ToList();
        if (File.Exists(paths.Tags))
            texts.Add(File.ReadAllText(paths.Tags));
        var signatures = new List<GameSignature>();
        foreach (var text in texts)
        {
            try
            {
                signatures.AddRange(GameSignatures(text));
            }
            catch (TagFileException)
            {
                // Reported where the file is imported; here it only recognizes nothing.
            }
        }
        return signatures;
    }

    // The array under key, or nothing when the key is absent.
    private static IEnumerable<JsonElement> Items(JsonElement owner, string key, IReadOnlyList<string> place)
    {
        if (!owner.TryGetProperty(key, out var items))
            return [];
        if (items.ValueKind != JsonValueKind.Array)
            throw Problem(place, $"\"{key}\" must be a list: [ ... ].");
        return items.EnumerateArray().ToList();
    }

    private static string Name(JsonElement element, string key, IReadOnlyList<string> place) =>
        element.TryGetProperty(key, out var name) && name.ValueKind == JsonValueKind.String
            ? CheckName(name.GetString(), place)
            : throw Problem(place, $"An entry has no \"{key}\" name.");

    private static string CheckName(string? name, IReadOnlyList<string> place) =>
        string.IsNullOrWhiteSpace(name) ? throw Problem(place, "A name is empty.") : name.Trim();

    // Catches typing mistakes such as "requierd", which would otherwise be ignored without a word.
    private static void CheckKeys(JsonElement element, IReadOnlyList<string> allowed, string place)
    {
        foreach (var property in element.EnumerateObject().Where(p => !allowed.Contains(p.Name)))
        {
            var where = place.Length > 0 ? $"{place}: " : string.Empty;
            throw new TagFileException($"{where}unknown key \"{property.Name}\" (expected {string.Join(", ", allowed.Select(a => $"\"{a}\""))}).");
        }
    }

    private static TagFileException Problem(IReadOnlyList<string> place, string message) =>
        new(place.Count > 0 ? $"{Describe(place)}: {message}" : message);

    private static string Describe(IReadOnlyList<string> place) => string.Join(PlaceSeparator, place);
}
