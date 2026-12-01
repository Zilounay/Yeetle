namespace Yeetle.Domain.Tagging;

// What the Tag Manager's search keeps on screen: Matches are the tags whose name contains the
// text; Tags adds everything below them and the tags above them; Boxes holds each of those tags'
// box and the boxes below the matches.
public sealed record TagTreeMatch(IReadOnlySet<TagId> Matches, IReadOnlySet<TagId> Tags, IReadOnlySet<BoxId> Boxes);

// The Tag Manager's search (#69 review). A tag found shows everything below it ("Ward" keeps every
// Wardogs tag), and always shows the tags and boxes above it, so two tags of the same name in two
// games (an M4) are told apart. Matching is TagSearch's: any part of the name, ignoring case.
public static class TagTreeFilter
{
    // Null when the text is empty: everything shows.
    public static TagTreeMatch? For(TagVocabulary vocabulary, string text)
    {
        if (text.Trim().Length == 0)
            return null;
        var matches = TagSearch.Find(vocabulary, text).ToHashSet();
        var tags = new HashSet<TagId>();
        var boxes = new HashSet<BoxId>();
        foreach (var match in matches)
        {
            foreach (var tag in vocabulary.DescendantsOf(match).Prepend(match))
            {
                tags.Add(tag);
                boxes.UnionWith(vocabulary.BoxesUnder(tag).Select(b => b.Id));
            }
            tags.UnionWith(vocabulary.AncestorsOf(match));
        }
        boxes.UnionWith(tags.Select(t => vocabulary.BoxOf(t).Id));
        return new TagTreeMatch(matches, tags, boxes);
    }
}
