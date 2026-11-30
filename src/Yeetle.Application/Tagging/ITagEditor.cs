using Yeetle.Domain.Tagging;

namespace Yeetle.Application.Tagging;

public enum HotkeyChange
{
    Set,
    // Another tag already has this key.
    Taken,
}

// A box or tag as it is now, so a change to it can be undone. Rule is null for a tag.
public sealed record NodeState(string Name, BoxRule? Rule, bool Required, string? Colour, string? Hotkey, string? FileName);

// What a delete retired: each node with the hotkey it had, so undo can bring them back.
public sealed record RetiredNodes(IReadOnlyList<RetiredNode> Nodes);

public sealed record RetiredNode(long Id, string? Hotkey);

// Changes to the vocabulary (spec §6). Blocking calls: TagManager runs them in the background.
public interface ITagEditor
{
    // A box with an empty name under a tag holds that tag's tags directly.
    BoxId AddBox(TagId? parent, string name, BoxRule rule);

    TagId AddTag(BoxId box, string name);

    // A box or tag by its id, retired or not.
    NodeState Read(long id);

    void RenameBox(BoxId box, string name);

    void RenameTag(TagId tag, string name);

    void SetBoxRule(BoxId box, BoxRule rule, bool required);

    // A colour such as "#E5534B", or null for none.
    void SetColour(TagId tag, string? colour);

    // Null removes the key.
    HotkeyChange SetHotkey(TagId tag, string? hotkey);

    // What the tag writes in renamed filenames; null writes its name (#69 review).
    void SetFileName(TagId tag, string? fileName);

    // Moves the box or tag among its siblings; the order is the one used in filenames.
    void MoveBox(BoxId box, int step);

    void MoveTag(TagId tag, int step);

    // Clips carrying the tag or anything below it.
    int CountClipsBelowTag(TagId tag);

    int CountClipsInBox(BoxId box);

    // Deletes it with everything below it from the vocabulary. They are retired, not removed:
    // clips that carry them keep them under their old names (spec §6).
    RetiredNodes DeleteTag(TagId tag);

    RetiredNodes DeleteBox(BoxId box);

    // Undoes a delete: the nodes come back, with their hotkeys where no other tag took them since.
    void Restore(RetiredNodes nodes);
}
