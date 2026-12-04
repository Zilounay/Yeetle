using Yeetle.Application.Feedback;
using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Application.Statistics;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Sessions;
using Yeetle.Domain.Tagging;
using Yeetle.Infrastructure.Data;
using Yeetle.Infrastructure.Settings;
using Yeetle.Infrastructure.Statistics;
using Yeetle.Infrastructure.Tagging;
using Yeetle.Infrastructure.Tests.Data;

namespace Yeetle.Infrastructure.Tests.Statistics;

// Usage statistics against a real file (#21): counts add up, nothing personal leaves, sending repeats safely.
public class UsageTests : IDisposable
{
    private readonly TestDataFolder _data = new();
    private readonly SqliteUsageStore _store;
    private readonly FakeServer _server = new();
    private readonly SettingsService _settings;
    private readonly UsageStatistics _statistics;

    public UsageTests()
    {
        _store = new SqliteUsageStore(_data.Paths);
        var settingsStore = new JsonSettingsStore(_data.Paths.Settings);
        _settings = new SettingsService(new LoadedSettings(new AppSettings(), string.Empty), settingsStore, _data.Log);
        _statistics = new UsageStatistics(_store, _server, _settings, new JsonTagFiles(_data.Paths), _data.Clock, _data.Log);
    }

    public void Dispose() => _data.Dispose();

    [Fact]
    public async Task Time_counts_for_what_the_app_was_doing_but_not_while_the_PC_slept()
    {
        _statistics.Tick(UsageState.Focus);
        Pass(10);
        _statistics.Tick(UsageState.Session);
        Pass(10);
        _statistics.Tick(UsageState.Tray);
        Pass(3600);
        _statistics.Tick(UsageState.Tray);
        await _statistics.FlushAsync();

        var totals = _store.Totals();
        Assert.Equal(10, totals[UsageNames.SecondsSession]);
        Assert.Equal(10, totals[UsageNames.SecondsTray]);
    }

    [Fact]
    public async Task A_committed_session_counts_its_clips_and_names_only_shipped_games_and_tags()
    {
        var (catalog, game, mine, myAgent) = Catalog();
        _statistics.SessionOpened(resumed: false);
        _statistics.Tick(UsageState.Session);
        Pass(10);
        _statistics.Tick(UsageState.Session);

        await _statistics.SessionCommittedAsync(
        [
            new ClipReview(new ClipId(1), Decision.Kept, [game, mine, new TagId(99)], [], Visited: true),
            new ClipReview(new ClipId(2), Decision.Yeeted, [new TagId(12), myAgent], [], Visited: true),
            new ClipReview(new ClipId(3), Decision.New, [], [], Visited: true),
            new ClipReview(new ClipId(4), Decision.New, [], [], Visited: false),
        ], catalog);

        var session = Assert.Single(_store.Sessions()).Usage;
        Assert.Equal((10, 3, 1, 1, 1, 5), (session.ActiveSeconds, session.Clips, session.Kept, session.Yeeted, session.Skipped, session.Tags));
        var totals = _store.Totals();
        Assert.Equal(1, totals["game:World of Warcraft"]);
        Assert.Equal(1, totals["tag:People › (custom)"]);
        Assert.Equal(1, totals["tag:Valorant › Agent › (custom)"]);
        Assert.Equal(1, totals["game:Valorant"]);
        Assert.DoesNotContain(totals.Keys, k => k.Contains("Grandma") || k.Contains("Grandpa"));
        Assert.Empty(_data.Log.Errors);
    }

    [Fact]
    public async Task Nothing_is_sent_before_the_notice_or_when_turned_off()
    {
        _statistics.Count(UsageNames.AppStarts);
        await _statistics.UploadAsync();
        await _settings.ChangeAsync(s => (s.Statistics.NoticeShown, s.Statistics.Send) = (true, false));
        await _statistics.UploadAsync();

        Assert.Empty(_server.Received);
        Assert.Null(_settings.Values.Statistics.InstallId);
    }

    [Fact]
    public async Task A_failed_send_is_sent_again_and_a_day_sent_comes_whole_when_it_grew()
    {
        await _settings.ChangeAsync(s => s.Statistics.NoticeShown = true);
        _statistics.Count(UsageNames.AppStarts);
        _server.Fails = true;
        await _statistics.UploadAsync();
        _server.Fails = false;
        await _statistics.UploadAsync();
        _statistics.Count(UsageNames.AppStarts);
        await _statistics.UploadAsync();
        Pass(48 * 3600);
        _statistics.Count(UsageNames.MarkersAdded);
        await _statistics.UploadAsync();
        await _statistics.UploadAsync();

        Assert.Equal([1, 2], _server.Received.Take(2).Select(u => u.Counters.Single().Value));
        Assert.Equal(UsageNames.MarkersAdded, Assert.Single(_server.Received[^1].Counters).Name);
    }

    [Fact]
    public async Task What_was_counted_while_sharing_was_off_is_never_sent()
    {
        await _statistics.SetSendingAsync(false);
        _statistics.Count(UsageNames.ClipsKept, 5);
        await _statistics.FlushAsync();
        await _statistics.SetSendingAsync(true);
        _statistics.Count(UsageNames.AppStarts);
        await _statistics.UploadAsync();
        Assert.Empty(_server.Received);

        Pass(24 * 3600);
        _statistics.Count(UsageNames.MarkersAdded);
        await _statistics.UploadAsync();
        await _statistics.UploadAsync();

        Assert.All(_server.Received, u => Assert.Equal(UsageNames.MarkersAdded, Assert.Single(u.Counters).Name));
        Assert.NotEmpty(_server.Received);
    }

    [Fact]
    public void The_library_numbers_read_an_empty_library()
    {
        _data.Startup.Prepare();

        var numbers = new SqliteLibraryNumbers(_data.Connections).Read();

        Assert.Equal((0, 0, 0L), (numbers.Clips, numbers.Sessions, numbers.DurationMs));
    }

    private void Pass(int seconds) => _data.Clock.Now = _data.Clock.Now.AddSeconds(seconds);

    private static (TagCatalog Catalog, TagId Game, TagId Mine, TagId MyAgent) Catalog()
    {
        var box = new Box(new BoxId(1), StarterTags.GameBox, BoxRule.PickOne, false, null);
        var people = new Box(new BoxId(2), "People", BoxRule.PickMany, false, null);
        var game = new Tag(new TagId(10), "World of Warcraft", box.Id);
        var mine = new Tag(new TagId(11), "Grandma", people.Id);
        var valorant = new Tag(new TagId(12), "Valorant", box.Id);
        var agent = new Box(new BoxId(3), "Agent", BoxRule.PickOne, false, valorant.Id);
        var myAgent = new Tag(new TagId(13), "Grandpa", agent.Id);
        return (new TagCatalog(new TagVocabulary([box, people, agent], [game, mine, valorant, myAgent]), new Dictionary<TagId, string>(),
            new Dictionary<TagId, int>()), game.Id, mine.Id, myAgent.Id);
    }

    private sealed class FakeServer : IYeetleServer
    {
        public List<UsageUpload> Received { get; } = [];

        public bool Fails { get; set; }

        public bool IsSetUp => true;

        public Task<string> SendFeedbackAsync(FeedbackReport report, CancellationToken cancellation = default) => throw new NotSupportedException();

        public Task SendUsageAsync(UsageUpload upload, CancellationToken cancellation = default)
        {
            if (Fails)
                throw new HttpRequestException("offline");
            Received.Add(upload);
            return Task.CompletedTask;
        }
    }
}
