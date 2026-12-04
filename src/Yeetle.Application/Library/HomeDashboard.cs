using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Library;

namespace Yeetle.Application.Library;

// "Ready to review": the New clips a session can play.
public sealed record ReadyFigures(int Clips, int Folders, DateTime? Oldest, TimeSpan Duration);

// "Last session": the latest committed session and what the files went through after it.
public sealed record LastSessionFigures(long Id, DateTime EndedAt, int Kept, int Yeeted, int Skipped, int Deleted, int Renamed);

// A clip on the "Recently kept" card.
public sealed record KeptClip(ClipId Id, string FileName, DateTime RecordedAt);

// What the home store reads, in one go.
public sealed record HomeNumbers(
    ReadyFigures Ready,
    LastSessionFigures? LastSession,
    IReadOnlyList<KeptClip> RecentlyKept,
    IReadOnlyList<DateTime> ReviewedSince,
    IReadOnlyDictionary<Domain.Tagging.TagId, int> KeptPerTag);

// The home dashboard's database side (#96). Blocking: HomeDashboard runs it in the background.
public interface IHomeStore
{
    // Clips decided since the given time (for the weeks), and the given number of recently kept clips.
    HomeNumbers Read(DateTime reviewedSince, int recentlyKept);
}

// Everything the five cards show.
public sealed record HomeView(
    ReadyFigures Ready,
    TimeSpan ReviewTime,
    double Speed,
    LastSessionFigures? LastSession,
    IReadOnlyList<KeptClip> RecentlyKept,
    IReadOnlyList<WeekCount> Weeks,
    IReadOnlyList<TagCount> TopTags);

// The home dashboard (#96, decided in #63): read off the UI thread, in one call.
public sealed class HomeDashboard(IHomeStore store, ITagStore tags, PlayerSettings player, TimeProvider clock)
{
    // What fits each card without scrolling.
    public const int RecentlyKeptCount = 5;
    public const int TopTagCount = 8;

    public Task<HomeView> LoadAsync() => Task.Run(() =>
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var since = today.AddDays(-7 * HomeFigures.Weeks).ToDateTime(TimeOnly.MinValue);
        var numbers = store.Read(since, RecentlyKeptCount);
        var vocabulary = tags.LoadCatalog().Vocabulary;
        var speed = player.DefaultSpeed;
        return new HomeView(numbers.Ready, HomeFigures.ReviewTime(numbers.Ready.Duration, speed), speed, numbers.LastSession,
            numbers.RecentlyKept, HomeFigures.PerWeek(numbers.ReviewedSince, today),
            HomeFigures.TopTags(numbers.KeptPerTag, vocabulary, TopTagCount));
    });
}
