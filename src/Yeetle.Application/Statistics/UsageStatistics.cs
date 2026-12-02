using Yeetle.Application.Diagnostics;
using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Sessions;
using Yeetle.Domain.Tagging;

namespace Yeetle.Application.Statistics;

// Counts what is done in Yeetle (#21): numbers only, kept in the statistics file on this PC, and sent
// when the user allows it. A problem here is logged and never reaches the user. Counting costs an
// addition in memory; the file is written in the background.
public sealed class UsageStatistics(
    IUsageStore store, IYeetleServer server, SettingsService settings, ITagFiles tagFiles, TimeProvider clock, ILog log)
{
    // How often the app says what it is doing.
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(10);

    // A longer gap means the PC slept: it is not time spent.
    private static readonly TimeSpan LongestTick = TickInterval * 3;

    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private Dictionary<string, long> _pending = [];
    private DateTimeOffset? _lastTick;
    private double _sessionSeconds;
    private HashSet<string>? _shippedTags;
    private IReadOnlySet<string>? _shippedGames;

    public void Count(string name, long by = 1)
    {
        if (by <= 0)
            return;
        lock (_lock)
            _pending[name] = _pending.GetValueOrDefault(name) + by;
    }

    // The time since the last tick counts for what the app is doing now.
    public void Tick(UsageState state)
    {
        var now = clock.GetUtcNow();
        var passed = _lastTick is { } last ? now - last : TimeSpan.Zero;
        _lastTick = now;
        if (passed <= TimeSpan.Zero || passed > LongestTick)
            return;
        Count(UsageNames.Seconds(state), (long)Math.Round(passed.TotalSeconds));
        if (state == UsageState.Session)
            _sessionSeconds += passed.TotalSeconds;
    }

    // A session starts, or resumes with the active time it already had.
    public void SessionOpened(bool resumed)
    {
        _sessionSeconds = resumed ? settings.Values.Statistics.PausedSessionSeconds : 0;
        if (!resumed)
            Count(UsageNames.SessionsStarted);
    }

    // Its active time is saved, for when it resumes, also after a restart.
    public Task SessionPausedAsync() =>
        settings.ChangeAsync(s => s.Statistics.PausedSessionSeconds = (long)_sessionSeconds);

    public void SessionDiscarded()
    {
        _sessionSeconds = 0;
        Count(UsageNames.SessionsDiscarded);
    }

    public async Task SessionCommittedAsync(IReadOnlyList<ClipReview> reviews, TagCatalog catalog)
    {
        var seen = reviews.Where(r => r.Visited || r.Decision != Decision.New).ToList();
        var usage = new SessionUsage(clock.GetLocalNow().DateTime, (long)_sessionSeconds, seen.Count,
            seen.Count(r => r.Decision == Decision.Kept), seen.Count(r => r.Decision == Decision.Yeeted),
            seen.Count(r => r.Decision == Decision.New), seen.Sum(r => r.Tags.Count), seen.Sum(r => r.Markers.Count));
        _sessionSeconds = 0;
        Count(UsageNames.SessionsCommitted);
        Count(UsageNames.ClipsKept, usage.Kept);
        Count(UsageNames.ClipsYeeted, usage.Yeeted);
        Count(UsageNames.ClipsSkipped, usage.Skipped);
        Count(UsageNames.TagsApplied, usage.Tags);
        Count(UsageNames.MarkersAdded, usage.Markers);
        await SafelyAsync(() =>
        {
            store.AddSession(usage);
            CountTags(seen, catalog.Vocabulary);
        });
        await FlushAsync();
    }

    // Writes what was counted since the last time.
    public Task FlushAsync() => SafelyAsync(() =>
    {
        Dictionary<string, long> counts;
        lock (_lock)
        {
            if (_pending.Count == 0)
                return;
            (counts, _pending) = (_pending, []);
        }
        store.Add(clock.GetLocalNow().DateTime, counts);
    });

    // The user's choice, made after reading what is shared. What was counted while sharing was off is
    // never sent: turned on again, it starts with the next day, as a day is sent whole.
    public async Task SetSendingAsync(bool send)
    {
        if (send && !settings.Values.Statistics.Send)
        {
            try
            {
                await Task.Run(() => store.NeverSendBefore(clock.GetLocalNow().DateTime.AddDays(1)));
            }
            catch (Exception e)
            {
                // Sharing stays off rather than sending those days.
                log.Error("Sharing statistics could not be turned on.", e);
                return;
            }
        }
        await settings.ChangeAsync(s => (s.Statistics.Send, s.Statistics.NoticeShown) = (send, true));
    }

    // Sends the unsent days when the user was told about it and left it on. Offline: next time.
    public async Task UploadAsync()
    {
        var values = settings.Values.Statistics;
        if (!server.IsSetUp || !values.Send || !values.NoticeShown)
            return;
        if (values.InstallId is null)
            await settings.ChangeAsync(s => s.Statistics.InstallId = Guid.NewGuid().ToString());
        await FlushAsync();
        try
        {
            var today = clock.GetLocalNow().DateTime;
            var (counters, sessions) = await Task.Run(store.Unsent);
            if (counters.Count == 0 && sessions.Count == 0)
                return;
            await server.SendUsageAsync(new UsageUpload(values.InstallId!,
                typeof(UsageStatistics).Assembly.GetName().Version?.ToString(3) ?? string.Empty,
                Environment.OSVersion.Version.ToString(), settings.Values.General.Language ?? string.Empty, counters, sessions));
            await Task.Run(() => store.MarkSent(today));
        }
        catch (Exception e)
        {
            log.Info($"Usage statistics not sent, next time: {e.Message}");
        }
    }

    // Whether to ask for support now (SupportPrompt), and how many clips were decided in all.
    public async Task<(SupportReason Reason, long Clips)?> FindSupportAskAsync()
    {
        var values = settings.Values.Statistics;
        var now = clock.GetLocalNow().DateTime;
        if (values.FirstUse is null)
            await settings.ChangeAsync(s => s.Statistics.FirstUse = now);
        var clips = await DecidedAsync();
        return SupportPrompt.Due(now, values.FirstUse ?? now, values.SupportAskedAt, clips - values.ClipsAtSupportAsk) is { } reason
            ? (reason, clips)
            : null;
    }

    public async Task SupportAskedAsync()
    {
        Count(UsageNames.SupportShown);
        var clips = await DecidedAsync();
        await settings.ChangeAsync(s =>
        {
            s.Statistics.SupportAskedAt = clock.GetLocalNow().DateTime;
            s.Statistics.ClipsAtSupportAsk = clips;
        });
    }

    private async Task<long> DecidedAsync()
    {
        await FlushAsync();
        long clips = 0;
        await SafelyAsync(() =>
        {
            var totals = store.Totals();
            clips = totals.GetValueOrDefault(UsageNames.ClipsKept) + totals.GetValueOrDefault(UsageNames.ClipsYeeted);
        });
        return clips;
    }

    // Games and tags Yeetle ships count by name; the user's own count together, unnamed: they may be
    // people's names.
    private void CountTags(IReadOnlyList<ClipReview> clips, TagVocabulary vocabulary)
    {
        _shippedTags ??= ShippedTags();
        _shippedGames ??= tagFiles.LoadShippedGameNames();
        // Deleted tags are no longer part of the vocabulary.
        var live = vocabulary.InManagerOrder.ToHashSet();
        foreach (var tag in clips.SelectMany(c => c.Tags).Where(live.Contains))
        {
            var name = vocabulary.Tag(tag).Name;
            var isGame = vocabulary.ParentOf(tag) is null && vocabulary.BoxOf(tag).Name == StarterTags.GameBox;
            Count(isGame
                ? UsageNames.GamePrefix + (_shippedGames.Contains(name) ? name : UsageNames.Custom)
                : UsageNames.TagPrefix + (_shippedTags.Contains(name) ? name : UsageNames.Custom));
        }
    }

    private HashSet<string> ShippedTags()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in tagFiles.LoadStarterGames().Select(g => g.Template).Append(tagFiles.LoadGeneral()))
            Add(template.Boxes);
        return names;

        void Add(IEnumerable<TemplateBox> boxes)
        {
            foreach (var tag in boxes.SelectMany(b => b.Tags))
            {
                names.Add(tag.Name);
                Add(tag.Boxes);
            }
        }
    }

    // One at a time, off the UI thread.
    private async Task SafelyAsync(Action work)
    {
        await _writing.WaitAsync();
        try
        {
            await Task.Run(work);
        }
        catch (Exception e)
        {
            log.Error("Usage statistics could not be written.", e);
        }
        finally
        {
            _writing.Release();
        }
    }
}
