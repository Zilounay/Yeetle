using System.Collections.Immutable;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Tagging;

namespace Yeetle.Domain.Sessions;

// One clip as it stands in the session. Visited tells a skipped clip (seen, still New) from one
// not reached yet. CarriedOver holds the tags copied from the previous clip (sticky tags).
public sealed record ClipReview(
    ClipId Clip,
    Decision Decision,
    ImmutableHashSet<TagId> Tags,
    ImmutableHashSet<TagId> CarriedOver,
    bool Visited)
{
    // In position order. Markers are never carried over to the next clip.
    public ImmutableList<Marker> Markers { get; init; } = [];

    // When it was last decided or skipped in this session; null while not left yet (#72).
    public DateTime? ReviewedAt { get; init; }

    // Tags pre-applied by Yeetle before the session (#127): shown like carried-over ones, removable
    // in one click, confirmed by Keep.
    public ImmutableHashSet<TagId> Auto { get; init; } = [];
}

public enum KeepOutcome
{
    Kept,
    // A visible required box is empty: nothing changed, and pressing Keep again keeps anyway.
    RequiredBoxEmpty,
}

// A review run over New clips, oldest first (spec §5). Everything stays in memory until the
// session is committed; undo goes back one decision, tag or marker change at a time.
public sealed class ReviewSession
{
    private TagRules _rules;
    private readonly Stack<(ImmutableList<ClipReview> Clips, int Position)> _undo = new();
    private ImmutableList<ClipReview> _clips;
    private bool _requiredWarningShown;

    // The time of each decision or skip, kept with the clip for the sessions history (#72).
    public Func<DateTime> Clock { get; init; } = () => DateTime.Now;

    // Sticky tags (spec §5): read at each move, so turning them off in Settings applies at once (#20).
    public Func<bool> CarryTags { get; init; } = () => true;

    public ReviewSession(TagRules rules, IEnumerable<ClipId> clips)
        : this(rules, clips.Select(c => new ClipReview(c, Decision.New, [], [], Visited: false)), position: 0)
    {
    }

    // Starts from given states: clips that already carry tags, or a session restored from its
    // journal after a crash. The undo history starts empty.
    public ReviewSession(TagRules rules, IEnumerable<ClipReview> clips, int position)
    {
        _rules = rules;
        _clips = clips.ToImmutableList();
        Position = Math.Clamp(position, 0, _clips.Count);
        if (!IsAtEnd)
            _clips = _clips.SetItem(Position, _clips[Position] with { Visited = true });
    }

    public IReadOnlyList<ClipReview> Clips => _clips;

    // Equals Clips.Count once the last clip has been passed, which ends the session.
    public int Position { get; private set; }

    public bool IsAtEnd => Position == _clips.Count;

    public ClipReview? Current => IsAtEnd ? null : _clips[Position];

    public bool CanUndo => _undo.Count > 0;

    public KeepOutcome Keep()
    {
        var current = CurrentOrThrow();
        if (!_requiredWarningShown && _rules.MissingRequired(current.Tags).Any())
        {
            _requiredWarningShown = true;
            return KeepOutcome.RequiredBoxEmpty;
        }
        Decide(Decision.Kept);
        return KeepOutcome.Kept;
    }

    public void Yeet() => Decide(Decision.Yeeted);

    // Moves on without deciding: the clip stays New.
    public void Skip()
    {
        // Not an undo step of its own: Undo still goes back to the last decision or change.
        var current = CurrentOrThrow();
        _clips = _clips.SetItem(Position, current with { ReviewedAt = Clock() });
        MoveNext();
    }

    public void Back()
    {
        if (Position == 0)
            return;
        Position--;
        _requiredWarningShown = false;
    }

    // Jumps to a clip already reached, like pressing Back or Skip several times (#68). A clip not
    // reached yet cannot be jumped to, so sticky tags keep coming from the clip just before.
    public bool CanGoTo(int index) => index >= 0 && index < _clips.Count && _clips[index].Visited;

    public void GoTo(int index)
    {
        if (!CanGoTo(index) || index == Position)
            return;
        Position = index;
        _requiredWarningShown = false;
    }

    public void SelectTag(TagId tag) => ChangeTags(_rules.Select(CurrentOrThrow().Tags, tag));

    public void DeselectTag(TagId tag) => ChangeTags(_rules.Deselect(CurrentOrThrow().Tags, tag));

    // Adds a marker to the current clip, numbered after its highest one; label gets that number.
    public Marker AddMarker(TimeSpan position, Func<int, string> label)
    {
        var (markers, added) = ClipMarkers.Add(CurrentOrThrow().Markers, position, label);
        ChangeMarkers(markers);
        return added;
    }

    public void RenameMarker(int number, string label) =>
        ChangeMarkers(ClipMarkers.Rename(CurrentOrThrow().Markers, number, label));

    public void MoveMarker(int number, TimeSpan position) =>
        ChangeMarkers(ClipMarkers.Move(CurrentOrThrow().Markers, number, position));

    public void DeleteMarker(int number) => ChangeMarkers(ClipMarkers.Delete(CurrentOrThrow().Markers, number));

    // The Tag Manager changed the vocabulary mid-session (spec §5): its rules apply from now on,
    // and deleted tags leave every clip, in the undo history too.
    public void UseVocabulary(TagVocabulary vocabulary)
    {
        _rules = new TagRules(vocabulary);
        var known = vocabulary.InManagerOrder.ToHashSet();
        _clips = WithKnownTags(_clips);
        var history = _undo.Reverse().Select(s => (WithKnownTags(s.Clips), s.Position)).ToList();
        _undo.Clear();
        foreach (var state in history)
            _undo.Push(state);

        ImmutableList<ClipReview> WithKnownTags(ImmutableList<ClipReview> clips) => clips.ConvertAll(c => c with
        {
            Tags = c.Tags.Intersect(known),
            CarriedOver = c.CarriedOver.Intersect(known),
            Auto = c.Auto.Intersect(known),
        });
    }

    public bool Undo()
    {
        if (!_undo.TryPop(out var previous))
            return false;
        (_clips, Position) = previous;
        _requiredWarningShown = false;
        return true;
    }

    private void Decide(Decision decision)
    {
        var current = CurrentOrThrow();
        SaveUndo();
        _clips = _clips.SetItem(Position, current with { Decision = decision, ReviewedAt = Clock() });
        MoveNext();
    }

    private void ChangeTags(ImmutableHashSet<TagId> tags)
    {
        var current = CurrentOrThrow();
        if (tags.SetEquals(current.Tags))
            return;
        SaveUndo();
        _clips = _clips.SetItem(Position, current with
        {
            Tags = tags,
            CarriedOver = current.CarriedOver.Intersect(tags),
            Auto = current.Auto.Intersect(tags),
        });
        _requiredWarningShown = false;
    }

    // The first time a clip is reached with no tags, it gets the tags of the clip just left, unless
    // sticky tags are off. A clip pre-tagged by Yeetle (#127) and nothing else gets them too when the
    // clip just left has its pre-applied tags (the same game); from another game, nothing carries over.
    private void MoveNext()
    {
        var left = _clips[Position];
        Position++;
        _requiredWarningShown = false;
        if (IsAtEnd || _clips[Position].Visited)
            return;
        var next = _clips[Position];
        var onlyAuto = next.Tags.SetEquals(next.Auto);
        _clips = _clips.SetItem(Position, onlyAuto && CarryTags() && next.Auto.IsSubsetOf(left.Tags)
            ? next with { Tags = left.Tags.Union(next.Auto), CarriedOver = left.Tags.Except(next.Auto), Visited = true }
            : next with { Visited = true });
    }

    private void ChangeMarkers(ImmutableList<Marker> markers)
    {
        var current = CurrentOrThrow();
        if (markers.SequenceEqual(current.Markers))
            return;
        SaveUndo();
        _clips = _clips.SetItem(Position, current with { Markers = markers });
    }

    private void SaveUndo() => _undo.Push((_clips, Position));

    private ClipReview CurrentOrThrow() =>
        Current ?? throw new InvalidOperationException("The session has passed its last clip.");
}
