using System.Collections.Immutable;

namespace Yeetle.Domain.Tagging;

// How a clip's tags change when one is picked or removed (spec §6).
public sealed class TagRules(TagVocabulary vocabulary)
{
    // Picking a tag also picks its parents. In a pick-one box it replaces the tag already chosen
    // there, along with everything below that tag.
    public ImmutableHashSet<TagId> Select(ImmutableHashSet<TagId> current, TagId tag)
    {
        var result = current;
        foreach (var id in vocabulary.AncestorsOf(tag).Reverse().Append(tag))
        {
            if (result.Contains(id))
                continue;
            var box = vocabulary.BoxOf(id);
            if (box.Rule == BoxRule.PickOne)
            {
                foreach (var other in vocabulary.TagsIn(box.Id).Where(t => result.Contains(t.Id)))
                    result = Deselect(result, other.Id);
            }
            result = result.Add(id);
        }
        return result;
    }

    // Removing a tag removes everything below it.
    public ImmutableHashSet<TagId> Deselect(ImmutableHashSet<TagId> current, TagId tag) =>
        current.Except(vocabulary.DescendantsOf(tag).Prepend(tag));

    // Top-level boxes, plus the boxes under each picked tag, in Tag Manager order: the boxes under a
    // picked tag come right after the box holding it, not at the end, so they show under the click.
    public IEnumerable<Box> VisibleBoxes(IReadOnlySet<TagId> current) => VisibleBoxesUnder(parent: null, current);

    private IEnumerable<Box> VisibleBoxesUnder(TagId? parent, IReadOnlySet<TagId> current)
    {
        foreach (var box in vocabulary.BoxesUnder(parent))
        {
            yield return box;
            foreach (var tag in vocabulary.TagsIn(box.Id).Where(t => current.Contains(t.Id)))
            {
                foreach (var below in VisibleBoxesUnder(tag.Id, current))
                    yield return below;
            }
        }
    }

    // Required only counts while the box is visible, and only warns (spec §5).
    public IEnumerable<Box> MissingRequired(IReadOnlySet<TagId> current) =>
        VisibleBoxes(current).Where(b => b.Required && !vocabulary.TagsIn(b.Id).Any(t => current.Contains(t.Id)));
}
