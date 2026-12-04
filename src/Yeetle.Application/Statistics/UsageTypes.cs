using Yeetle.Application.Feedback;

namespace Yeetle.Application.Statistics;

// What Yeetle is doing for the user at a moment, for the time counters (#21).
public enum UsageState
{
    // Reviewing: a session runs and a Yeetle window is in front.
    Session,
    // A Yeetle window is in front, outside a session.
    Focus,
    // The window is open but another app is in front.
    Open,
    // Only in the notification area.
    Tray,
}

// The names of the daily counters. They are kept in the statistics file and sent to the server, so
// they never change.
public static class UsageNames
{
    public const string SecondsSession = "seconds.session";
    public const string SecondsFocus = "seconds.focus";
    public const string SecondsOpen = "seconds.open";
    public const string SecondsTray = "seconds.tray";
    public const string AppStarts = "app.starts";
    public const string AppStartsHidden = "app.starts.hidden";
    public const string SessionsStarted = "sessions.started";
    public const string SessionsCommitted = "sessions.committed";
    public const string SessionsDiscarded = "sessions.discarded";
    public const string ClipsKept = "clips.kept";
    public const string ClipsYeeted = "clips.yeeted";
    public const string ClipsSkipped = "clips.skipped";
    public const string TagsApplied = "tags.applied";
    public const string MarkersAdded = "markers.added";
    public const string FilesDeleted = "files.deleted";
    public const string FilesRenamed = "files.renamed";
    public const string SupportShown = "support.shown";
    public const string SupportShare = "support.share";
    public const string SupportCopied = "support.copied";
    public const string SupportCash = "support.cash";
    public const string SupportNope = "support.nope";

    public const string SupportContact = "support.contact";
    public const string ShareContact = "share.contact";
    public const string FeedbackSent = "feedback.sent";
    public const string FeedbackBrowser = "feedback.browser";

    // Followed by a game's or tag's name: only names Yeetle itself ships, never ones the user typed.
    public const string GamePrefix = "game:";
    public const string TagPrefix = "tag:";
    // The user's own games count together under this name; their own tags under it too, after the
    // shipped names above them (#153).
    public const string Custom = "(custom)";
    // Between the parts of a custom tag's place, as in the Tag Manager's paths.
    public const string PlaceSeparator = " › ";

    public static string Seconds(UsageState state) => state switch
    {
        UsageState.Session => SecondsSession,
        UsageState.Focus => SecondsFocus,
        UsageState.Open => SecondsOpen,
        _ => SecondsTray,
    };
}

// A session committed, as counts only.
public sealed record SessionUsage(DateTime EndedAt, long ActiveSeconds, int Clips, int Kept, int Yeeted, int Skipped, int Tags, int Markers);

public sealed record UsageCounter(string Day, string Name, long Value);

public sealed record StoredSession(long Id, SessionUsage Usage);

// What is sent: each day's counters as they stand, and the sessions. Sending a day again replaces it
// on the server, so nothing is counted twice.
public sealed record UsageUpload(string InstallId, string AppVersion, string WindowsVersion, string Language,
    IReadOnlyList<UsageCounter> Counters, IReadOnlyList<StoredSession> Sessions);

// The statistics file, apart from the library (spec §10). Blocking calls, off the UI thread.
public interface IUsageStore
{
    void Add(DateTime day, IReadOnlyDictionary<string, long> counts);

    void AddSession(SessionUsage session);

    // Since the first use: each counter's total.
    IReadOnlyDictionary<string, long> Totals();

    IReadOnlyList<StoredSession> Sessions();

    // The days and sessions not fully sent yet.
    (IReadOnlyList<UsageCounter> Counters, IReadOnlyList<StoredSession> Sessions) Unsent();

    // Everything up to that day is on the server; the day itself is sent again next time, as it may grow.
    void MarkSent(DateTime day);

    // Days before this one are never sent, whatever MarkSent says.
    void NeverSendBefore(DateTime day);
}

// Yeetle's own server (server/README.md), which keeps the statistics and the dashboard.
public interface IYeetleServer
{
    // False while no server address is set: statistics then stay on this PC.
    bool IsSetUp { get; }

    // Throws HttpRequestException when the server cannot be reached or refuses.
    Task SendUsageAsync(UsageUpload upload, CancellationToken cancellation = default);

    // Makes an issue on GitHub from the Report form and returns its address. Throws like the above.
    Task<string> SendFeedbackAsync(FeedbackReport report, CancellationToken cancellation = default);
}

// The library's own numbers, for the user's dashboard (from before statistics existed too). Local
// only, never sent.
public sealed record LibraryNumbers(int Clips, int New, int Kept, int Yeeted, long DurationMs, int Sessions, int LargestSession,
    int Markers, IReadOnlyList<(string Name, int Clips)> TopGames, IReadOnlyList<(string Name, int Clips)> TopTags);

public interface ILibraryNumbers
{
    // Blocking.
    LibraryNumbers Read();
}
