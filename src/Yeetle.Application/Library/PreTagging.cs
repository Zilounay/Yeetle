using Yeetle.Application.Diagnostics;
using Yeetle.Application.Settings;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Tagging;

namespace Yeetle.Application.Library;

// What OBS was doing at a moment (#127), from its log: the scene on air and the programs its
// capture sources point at.
public sealed record ObsMoment(string? Scene, IReadOnlyCollection<string> CapturePrograms);

// OBS's past, read from its logs on this PC (#127). Null when OBS was not running then.
public interface IObsHistory
{
    ObsMoment? At(DateTime localTime);
}

// The program files running now, e.g. "cs2.exe" (#127).
public interface IRunningPrograms
{
    IReadOnlyCollection<string> Names();
}

// A New clip with no tags, not looked at for pre-tagging yet.
public sealed record PreTagCandidate(ClipId Id, string RelativePath, DateTime RecordedAt);

public interface IPreTagStore
{
    // Blocking. New clips without tags, of folders not removed, not looked at yet.
    IReadOnlyList<PreTagCandidate> ClipsToPreTag();

    // Blocking. The tag of this game in the top Game box, if the library has it and it is not deleted.
    TagId? GameTag(string game);

    // Blocking. Marks the clip as looked at, with the game's tag pre-applied when there is one.
    void Done(ClipId clip, TagId? game);
}

// Pre-tagging (#127, #130): after each scan, the New clips without tags get their game's tag when
// Yeetle can tell which game it is, marked as automatic. Each clip is looked at once. Off when
// Settings say so; never a guess (GameDetector).
public sealed class PreTagger(
    IPreTagStore store, ITagFiles tagFiles, IObsHistory obs, IRunningPrograms programs, LibrarySettings settings,
    TimeProvider clock, ILog log)
{
    // A clip this recent was recorded with the game still running, so the running programs count.
    public static readonly TimeSpan FreshClip = TimeSpan.FromMinutes(2);

    private IReadOnlyList<GameSignature>? _games;

    // Blocking; called after a scan, off the UI thread. How many clips got a game.
    public int Run()
    {
        if (!settings.PreTagClips)
            return 0;
        var clips = store.ClipsToPreTag();
        if (clips.Count == 0)
            return 0;
        var games = _games ??= tagFiles.LoadGameSignatures();
        var now = clock.GetLocalNow().DateTime;
        IReadOnlyCollection<string>? running = null;
        var tagged = 0;
        foreach (var clip in clips)
        {
            var fresh = now - clip.RecordedAt < FreshClip;
            var moment = obs.At(clip.RecordedAt);
            var evidence = new GameEvidence(clip.RelativePath,
                fresh ? running ??= programs.Names() : [],
                moment?.Scene, moment?.CapturePrograms ?? []);
            var tag = GameDetector.Detect(games, evidence) is { } game ? store.GameTag(game) : null;
            store.Done(clip.Id, tag);
            if (tag is not null)
                tagged++;
        }
        if (tagged > 0)
            log.Info($"Pre-tagging: {tagged} of {clips.Count} new clips got their game.");
        return tagged;
    }
}
