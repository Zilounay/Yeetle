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

// The programs running now (#127): their files and the names Task Manager shows for them.
public interface IRunningApps
{
    IReadOnlyCollection<RunningApp> Now();
}

// When each game ran (#127), noted while Yeetle runs, so a clip scanned later still knows what was
// being played when it was recorded.
public interface IGameActivityStore
{
    // Blocking. The games seen now: a game still running extends its stretch, a new one starts one.
    void Seen(IReadOnlySet<string> games, DateTime now, TimeSpan gap);

    // Blocking. The games running at that time.
    IReadOnlySet<string> At(DateTime time, TimeSpan slack);

    // Blocking. Forgets stretches that ended before then.
    void ForgetBefore(DateTime time);
}

// A New clip with no tags, not looked at for pre-tagging yet.
public sealed record PreTagCandidate(ClipId Id, string RelativePath, DateTime RecordedAt);

public interface IPreTagStore
{
    // Blocking. New clips without tags, of folders not removed, not looked at yet.
    IReadOnlyList<PreTagCandidate> ClipsToPreTag();

    // Blocking. The tag of this game in the top Game box, added when the library has none yet (a
    // known game the user never picked). Null when the user deleted it: it is not brought back.
    TagId? GameTag(string game);

    // Blocking. Marks the clip as looked at, with the game's tag pre-applied when there is one.
    void Done(ClipId clip, TagId? game);
}

// The games that are running (#127): looked at every half minute while Yeetle runs (also in the
// background), and noted with their times, so a clip is matched with what was being played when it was
// recorded. Only known games are noted, never other programs. Light: one look at the process list.
public sealed class GameActivity(IRunningApps apps, IGameActivityStore store, ITagFiles tagFiles, TimeProvider clock)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    // A game unseen for longer than this ended; its next sighting starts a new stretch.
    private static readonly TimeSpan Gap = Interval * 3;

    // A clip recorded this close to a stretch still counts (the clip is saved just after the moment).
    public static readonly TimeSpan Slack = TimeSpan.FromMinutes(2);

    // Stretches older than this are forgotten: their clips were scanned long ago.
    private static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);

    private IReadOnlyList<GameSignature>? _games;

    public IReadOnlyList<GameSignature> Games => _games ??= tagFiles.LoadGameSignatures();

    // The games running right now.
    public IReadOnlySet<string> RunningNow() => GameDetector.GamesIn(Games, apps.Now());

    // Blocking; every Interval, off the UI thread.
    public void Sample()
    {
        var now = clock.GetLocalNow().DateTime;
        store.Seen(RunningNow(), now, Gap);
    }

    public IReadOnlySet<string> At(DateTime time) => store.At(time, Slack);

    // Blocking; once at start.
    public void Tidy() => store.ForgetBefore(clock.GetLocalNow().DateTime - KeptFor);
}

// Pre-tagging (#127, #130): after each scan, the New clips without tags get their game's tag when
// Yeetle can tell which game it is, marked as automatic. Each clip is looked at once. Off when
// Settings say so; never a guess (GameDetector).
public sealed class PreTagger(
    IPreTagStore store, GameActivity activity, IObsHistory obs, LibrarySettings settings, TimeProvider clock, ILog log)
{
    // A clip this recent was recorded with the game still running, so what runs now counts too.
    public static readonly TimeSpan FreshClip = TimeSpan.FromMinutes(2);

    // Blocking; called after a scan, off the UI thread. How many clips got a game.
    public int Run()
    {
        if (!settings.PreTagClips)
            return 0;
        var clips = store.ClipsToPreTag();
        if (clips.Count == 0)
            return 0;
        var games = activity.Games;
        var now = clock.GetLocalNow().DateTime;
        IReadOnlySet<string>? runningNow = null;
        var tagged = 0;
        foreach (var clip in clips)
        {
            var running = new HashSet<string>(activity.At(clip.RecordedAt), StringComparer.OrdinalIgnoreCase);
            if (now - clip.RecordedAt < FreshClip)
                running.UnionWith(runningNow ??= activity.RunningNow());
            var moment = obs.At(clip.RecordedAt);
            var evidence = new GameEvidence(clip.RelativePath, running, moment?.Scene, moment?.CapturePrograms ?? []);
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
