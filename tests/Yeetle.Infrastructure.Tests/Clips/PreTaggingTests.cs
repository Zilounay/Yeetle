using Dapper;
using Yeetle.Application.Library;
using Yeetle.Application.Settings;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Tagging;
using Yeetle.Infrastructure.Clips;
using Yeetle.Infrastructure.Data;
using Yeetle.Infrastructure.Tagging;
using Yeetle.Infrastructure.Tests.Data;

namespace Yeetle.Infrastructure.Tests.Clips;

// Pre-tagging (#127): new clips get their game's tag, marked as automatic.
public sealed class PreTaggingTests : IDisposable
{
    private static readonly DateTime Recorded = new(2026, 12, 1, 21, 0, 0);

    private readonly TestDataFolder _data = new();
    private readonly string _clips;
    private readonly LibrarySettings _library = new();
    private readonly FakeObs _obs = new();
    private readonly FakeApps _apps = new();
    private readonly GameActivity _activity;
    private readonly ScanScheduler _scans;
    private readonly SourceFolders _folders;

    public PreTaggingTests()
    {
        _data.Startup.Prepare();
        var files = new JsonTagFiles(_data.Paths);
        new TagFileImport(files, new SqliteVocabularyImportStore(_data.Connections), _data.Log)
            .ImportAtStart(["escape-from-tarkov", "counter-strike-2"]);
        _clips = Path.Combine(_data.Paths.Root, "Clips");
        Directory.CreateDirectory(_clips);
        var store = new SqliteLibraryStore(_data.Connections);
        var scanner = new LibraryScanner(store, new FileSystemClipFiles(), new NotLive(), _library, _data.Clock, _data.Log);
        _activity = new GameActivity(_apps, new SqliteGameActivityStore(_data.Connections), files, _data.Clock);
        var preTagger = new PreTagger(new SqlitePreTagStore(_data.Connections), _activity, _obs, _library, _data.Clock, _data.Log);
        _scans = new ScanScheduler(scanner, _data.Clock, preTagger);
        _folders = new SourceFolders(store, _data.Clock);
        _data.Clock.Now = new DateTimeOffset(Recorded.AddDays(1), TimeSpan.Zero);
    }

    public void Dispose() => _data.Dispose();

    [Fact]
    public async Task A_clip_in_a_game_folder_gets_the_game_as_an_automatic_tag()
    {
        await AddFolderAsync();
        AddFile(@"Escape From Tarkov\Escape From Tarkov 2026.12.01 - 21.00.00.mp4");

        await _scans.RequestAsync(ScanTrigger.Rescan);

        Assert.Equal([("Escape from Tarkov", true)], Tags());
    }

    [Fact]
    public async Task The_obs_scene_at_the_clip_time_names_the_game()
    {
        await AddFolderAsync();
        AddFile("2026-12-01 21-00-00.mp4");
        _obs.Scene = "Counter-Strike 2 - main";

        await _scans.RequestAsync(ScanTrigger.Rescan);

        Assert.Equal([("Counter-Strike 2", true)], Tags());
    }

    [Fact]
    public async Task No_game_found_leaves_the_clip_untagged_and_it_is_not_looked_at_again()
    {
        await AddFolderAsync();
        AddFile("2026-12-01 21-00-00.mp4");
        await _scans.RequestAsync(ScanTrigger.Rescan);

        _obs.Scene = "Tarkov";
        await _scans.RequestAsync(ScanTrigger.Rescan);

        Assert.Empty(Tags());
    }

    [Fact]
    public async Task The_game_seen_running_at_the_clip_time_wins_over_the_scene()
    {
        await AddFolderAsync();
        _data.Clock.Now = new DateTimeOffset(Recorded.AddMinutes(-1), TimeSpan.Zero);
        _apps.Running.Add(new RunningApp("SomeName.exe", ["Escape from Tarkov"]));
        _activity.Sample();
        _data.Clock.Now = new DateTimeOffset(Recorded.AddDays(1), TimeSpan.Zero);
        _apps.Running.Clear();
        AddFile("2026-12-01 21-00-00.mp4");
        _obs.Scene = "Counter-Strike 2 - main";

        await _scans.RequestAsync(ScanTrigger.Rescan);

        Assert.Equal([("Escape from Tarkov", true)], Tags());
    }

    [Fact]
    public async Task A_known_game_the_user_never_picked_gets_its_tag_added()
    {
        await AddFolderAsync();
        AddFile(@"Minecraft\clip.mp4");

        await _scans.RequestAsync(ScanTrigger.Rescan);

        Assert.Equal([("Minecraft", true)], Tags());
    }

    [Fact]
    public async Task A_game_the_user_deleted_is_not_brought_back()
    {
        using (var connection = _data.Connections.Open())
            connection.Execute("UPDATE Nodes SET Retired = 1 WHERE Name = 'Escape from Tarkov';");
        await AddFolderAsync();
        AddFile(@"Escape From Tarkov\clip.mp4");

        await _scans.RequestAsync(ScanTrigger.Rescan);

        Assert.Empty(Tags());
    }

    [Fact]
    public async Task Nothing_happens_when_pre_tagging_is_off()
    {
        _library.PreTagClips = false;
        await AddFolderAsync();
        AddFile(@"Escape From Tarkov\clip.mp4");

        await _scans.RequestAsync(ScanTrigger.Rescan);

        Assert.Empty(Tags());
    }

    [Fact]
    public async Task A_new_session_shows_the_automatic_tag()
    {
        await AddFolderAsync();
        AddFile(@"Escape From Tarkov\clip.mp4");
        await _scans.RequestAsync(ScanTrigger.Rescan);

        var clip = Assert.Single(new SqliteSessionStore(_data.Connections, _data.Clock).NewClips());

        Assert.Equal(clip.Tags, clip.Auto);
        Assert.Single(clip.Auto);
    }

    private async Task AddFolderAsync()
    {
        var folder = (await _folders.AddAsync(_clips, includeSubfolders: true))!;
        await _scans.CompleteFirstScanAsync(folder.Id, new FirstScanChoice(FirstScanKind.ReviewAll));
    }

    private void AddFile(string relativePath)
    {
        var path = Path.Combine(_clips, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1, 2, 3]);
        File.SetLastWriteTime(path, Recorded);
    }

    private List<(string Name, bool Auto)> Tags()
    {
        using var connection = _data.Connections.Open();
        return connection.Query<(string, bool)>(
            "SELECT n.Name, ct.Auto FROM ClipTags ct JOIN Nodes n ON n.Id = ct.TagId ORDER BY n.Name;").ToList();
    }

    private sealed class FakeObs : IObsHistory
    {
        public string? Scene { get; set; }

        public ObsMoment? At(DateTime localTime) => new(Scene, []);
    }

    private sealed class FakeApps : IRunningApps
    {
        public List<RunningApp> Running { get; } = [];

        public IReadOnlyCollection<RunningApp> Now() => Running;
    }

    private sealed class NotLive : ILiveCheck
    {
        public bool IsLive() => false;
    }
}
