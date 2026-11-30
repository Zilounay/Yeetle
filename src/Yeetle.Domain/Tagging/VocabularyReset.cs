namespace Yeetle.Domain.Tagging;

// A box or tag of a reset, in the file's order, parents first. ExistingId is the library node it
// reuses (brought back if it was deleted); null makes a new one. Parent is the index of its parent
// in the plan's Nodes, or null at the top. Order is its place among its siblings in the file.
public sealed record ResetNode(
    long? ExistingId, NodeKind Kind, int? Parent, string Name, BoxRule Rule, bool Required, int Order, string Path);

// Retire lists the library's boxes and tags (not deleted yet) that the file does not have.
public sealed record VocabularyResetPlan(IReadOnlyList<ResetNode> Nodes, IReadOnlyList<long> Retire)
{
    public int NewTagCount => Nodes.Count(n => n.Kind == NodeKind.Tag && n.ExistingId is null);

    public int RetiredCount => Retire.Count;
}

// "Reset tags..." in the Tag Manager (#69 review): the vocabulary is made to match a tags file.
// Unlike VocabularyMerge, which only adds, a reset also deletes (retires) what the file does not
// have, brings back deleted boxes and tags that it has, and gives every one the file's name,
// order and rules. Ids are kept wherever a node is found again, so clips keep their tags; hotkeys
// and colours of the nodes kept stay as they are.
//
// A node is found again by its remembered path first (so a tag renamed in the Tag Manager gets the
// file's name back), then by name (ignoring case) under the same parent, live ones before deleted.
public static class VocabularyReset
{
    public static VocabularyResetPlan Plan(VocabularyTemplate template, IReadOnlyCollection<VocabularyNode> nodes,
        IReadOnlyDictionary<string, long> knownPaths)
    {
        var planner = new Planner(nodes, knownPaths);
        planner.Boxes(template.Boxes, parentIndex: null, parentId: null, []);
        var reused = planner.Nodes.Select(n => n.ExistingId).OfType<long>().ToHashSet();
        var retire = nodes.Where(n => !n.Retired && !reused.Contains(n.Id)).Select(n => n.Id).ToList();
        return new VocabularyResetPlan(planner.Nodes, retire);
    }

    private sealed class Planner(IReadOnlyCollection<VocabularyNode> nodes, IReadOnlyDictionary<string, long> knownPaths)
    {
        private readonly Dictionary<long, VocabularyNode> _byId = nodes.ToDictionary(n => n.Id);
        private readonly ILookup<long?, VocabularyNode> _children = nodes.ToLookup(n => n.ParentId);
        private readonly Dictionary<string, long> _known = new(knownPaths, StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<long> _taken = [];

        public List<ResetNode> Nodes { get; } = [];

        public void Boxes(IReadOnlyList<TemplateBox> boxes, int? parentIndex, long? parentId, IReadOnlyList<string> path)
        {
            for (var order = 0; order < boxes.Count; order++)
            {
                var box = boxes[order];
                List<string> boxPath = [.. path, box.Name];
                var (index, id) = Add(NodeKind.Box, parentIndex, parentId, box.Name, box.Rule, box.Required, order, boxPath);
                for (var tagOrder = 0; tagOrder < box.Tags.Count; tagOrder++)
                {
                    var tag = box.Tags[tagOrder];
                    List<string> tagPath = [.. boxPath, tag.Name];
                    var (tagIndex, tagId) = Add(NodeKind.Tag, index, id, tag.Name, BoxRule.PickMany, false, tagOrder, tagPath);
                    Boxes(tag.Boxes, tagIndex, tagId, tagPath);
                }
            }
        }

        private (int Index, long? Id) Add(NodeKind kind, int? parentIndex, long? parentId, string name, BoxRule rule,
            bool required, int order, IReadOnlyList<string> path)
        {
            var key = VocabularyMerge.PathOf(path);
            var existing = Find(kind, parentIndex, parentId, name, key);
            if (existing is { } id)
                _taken.Add(id);
            Nodes.Add(new ResetNode(existing, kind, parentIndex, name, rule, required, order, key));
            return (Nodes.Count - 1, existing);
        }

        private long? Find(NodeKind kind, int? parentIndex, long? parentId, string name, string key)
        {
            if (_known.TryGetValue(key, out var known) && _byId.TryGetValue(known, out var node) && node.Kind == kind
                && !_taken.Contains(known))
                return known;
            // A parent made new by this reset has nothing below it yet.
            if (parentIndex is not null && parentId is null)
                return null;
            return _children[parentId]
                .Where(n => n.Kind == kind && !_taken.Contains(n.Id)
                            && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n.Retired)
                .ThenBy(n => n.Id)
                .Select(n => (long?)n.Id)
                .FirstOrDefault();
        }
    }
}
