namespace Yeetle.Domain.Tagging;

// A game shipped with Yeetle (#104): its own tags file, holding the game's tag under the Game box
// with the game's boxes (Map, Weapon...). Id is the file name, which never changes, so a choice
// saved in the settings keeps pointing at the same game.
public sealed record StarterGame(string Id, VocabularyTemplate Template)
{
    // The game's tag in its Game box.
    public string Name => Template.Boxes.Single(b => b.Name == StarterTags.GameBox).Tags.Single().Name;
}

// The starter tags (spec §6, #104): the general boxes (Moment, Context, People) for everyone, and
// only the games the user chose.
public static class StarterTags
{
    // The box every starter game's tag sits in.
    public const string GameBox = "Game";

    // The general boxes and the chosen games in one template, the Game box first. Unknown ids are
    // ignored: a game Yeetle no longer ships.
    public static VocabularyTemplate Compose(VocabularyTemplate general, IEnumerable<StarterGame> shipped, IEnumerable<string> chosenIds)
    {
        var chosen = chosenIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Combine(shipped.Where(g => chosen.Contains(g.Id)).Select(g => g.Template).Append(general));
    }

    // Top-level boxes with the same name become one box (the first one's rules) holding all their
    // tags, in order.
    public static VocabularyTemplate Combine(IEnumerable<VocabularyTemplate> templates)
    {
        var boxes = new List<TemplateBox>();
        foreach (var box in templates.SelectMany(t => t.Boxes))
        {
            var index = boxes.FindIndex(b => string.Equals(b.Name, box.Name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                boxes.Add(box);
            else
                boxes[index] = boxes[index] with { Tags = [.. boxes[index].Tags, .. box.Tags] };
        }
        return new VocabularyTemplate(boxes);
    }

    // The template without the shipped games the user did not choose, so the user's own tags file,
    // written by an older Yeetle with every game, does not bring them back (#104). Games the user
    // added by hand are not shipped games and stay.
    public static VocabularyTemplate WithoutUnchosen(VocabularyTemplate template, IEnumerable<StarterGame> shipped, IEnumerable<string> chosenIds)
    {
        var chosen = chosenIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unchosenNames = shipped.Where(g => !chosen.Contains(g.Id)).Select(g => g.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new VocabularyTemplate(template.Boxes
            .Select(b => b.Name == GameBox ? b with { Tags = b.Tags.Where(t => !unchosenNames.Contains(t.Name)).ToList() } : b)
            .ToList());
    }

    // The chosen games of a library made before the choice existed (the betas): the shipped games
    // whose tag is in its Game box and not deleted. A library with no tags at all is a first start,
    // which gets every game until the first-start setup asks (#107).
    public static IReadOnlyList<string> InferChosen(IEnumerable<StarterGame> shipped, LibraryGames library)
    {
        var games = shipped.ToList();
        if (library.IsEmpty)
            return games.Select(g => g.Id).ToList();
        var live = library.LiveGameNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return games.Where(g => live.Contains(g.Name)).Select(g => g.Id).ToList();
    }
}

// What a library holds of games: IsEmpty when it has no box or tag at all; LiveGameNames are the
// tags of its top-level Game box that are not deleted.
public sealed record LibraryGames(bool IsEmpty, IReadOnlyList<string> LiveGameNames);
