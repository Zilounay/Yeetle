using Yeetle.Domain.Tagging;

namespace Yeetle.Domain.Tests.Tagging;

// Which game a clip comes from (#127). Programs are trusted over names (ZiL, 2026-12-02).
public class GameDetectorTests
{
    private static readonly IReadOnlyList<GameSignature> Games =
    [
        new("Escape from Tarkov", ["EscapeFromTarkov.exe"], ["Tarkov", "EFT"]),
        new("Counter-Strike 2", ["cs2.exe"], ["CS2"]),
        new("Arc Raiders", ["PioneerGame.exe"], []),
    ];

    private static string? Detect(string path = "clip.mp4", string[]? running = null, string? scene = null, string[]? capture = null) =>
        GameDetector.Detect(Games, new GameEvidence(path, running ?? [], scene, capture ?? []));

    [Theory]
    [InlineData("Escape From Tarkov", "Escape from Tarkov")]
    [InlineData("ARC RAIDERS", "Arc Raiders")]
    [InlineData("Desktop", null)]
    [InlineData("desk", null)]
    [InlineData("net10.0", null)]
    [InlineData("Dead Space (Remake)", null)]
    public void A_capture_folder_names_a_game_only_exactly(string folder, string? game)
    {
        Assert.Equal(game, GameDetector.GameOfFolder([.. Games, new("Desktop", [], [])], folder));
    }

    [Fact]
    public void A_running_program_is_found_by_its_file()
    {
        var found = GameDetector.GamesIn(Games, [new("explorer.exe", []), new("CS2.EXE", []), new("Discord.exe", ["Discord"])]);

        Assert.Equal(["Counter-Strike 2"], found);
    }

    [Fact]
    public void A_running_program_is_found_by_the_name_task_manager_shows()
    {
        var found = GameDetector.GamesIn(Games, [new("SomeOtherName.exe", ["ARC Raiders"])]);

        Assert.Equal(["Arc Raiders"], found);
    }

    [Fact]
    public void A_running_program_is_found_by_the_folder_it_is_installed_in()
    {
        string[] steam = ["C:", "Program Files (x86)", "Steam", "steamapps", "common", "Escape from Tarkov", "Binaries"];
        string[] riot = ["C:", "Program Files", "Riot Games", "Arc Raiders", "Game"];

        Assert.Equal(["Escape from Tarkov"], GameDetector.GamesIn(Games, [new("Unknown.exe", []) { Folders = steam }]));
        Assert.Equal(["Arc Raiders"], GameDetector.GamesIn(Games, [new("Other.exe", []) { Folders = riot }]));
    }

    [Fact]
    public void Publisher_and_short_folders_name_no_game()
    {
        var short1 = new GameSignature("R.E.P.O.", ["REPO.exe"], []);
        IReadOnlyList<GameSignature> games = [.. Games, short1];

        Assert.Empty(GameDetector.GamesIn(games, [new("tool.exe", []) { Folders = ["C:", "dev", "repo", "Riot Games", "bin"] }]));
    }

    [Fact]
    public void The_game_running_when_the_clip_was_recorded_names_it() =>
        Assert.Equal("Counter-Strike 2", Detect(running: ["Counter-Strike 2"]));

    [Fact]
    public void The_program_wins_over_the_obs_scene() =>
        Assert.Equal("Escape from Tarkov", Detect(running: ["Escape from Tarkov"], scene: "[GS] Arc Raiders"));

    [Fact]
    public void Obs_capture_programs_win_over_folders_and_scenes() =>
        Assert.Equal("Counter-Strike 2", Detect(@"Tarkov\clip.mp4", scene: "Tarkov", capture: ["cs2.exe"]));

    [Fact]
    public void A_capture_app_folder_or_file_name_names_the_game()
    {
        Assert.Equal("Escape from Tarkov", Detect(@"Escape From Tarkov\Escape From Tarkov 2026.01.01 - 21.30.12.02.DVR.mp4"));
        Assert.Equal("Arc Raiders", Detect(@"Arc Raiders 2026.12.01 - 20.01.02.mp4"));
        Assert.Equal("Counter-Strike 2", Detect(@"CS2\replay.mp4"));
    }

    [Fact]
    public void An_obs_scene_alone_names_the_game_when_nothing_else_does() =>
        Assert.Equal("Arc Raiders", Detect(scene: "[GS] Arc Raiders"));

    [Fact]
    public void A_short_name_only_counts_as_a_whole_word()
    {
        Assert.Null(Detect(@"Recordings\Facecam2026.mp4", scene: "Facecam MkCS2 test"));
        Assert.Equal("Counter-Strike 2", Detect(scene: "cs2"));
    }

    [Fact]
    public void Several_games_are_narrowed_by_the_next_source() =>
        Assert.Equal("Escape from Tarkov", Detect(scene: "Tarkov raid", capture: ["cs2.exe", "EscapeFromTarkov.exe"]));

    [Fact]
    public void Several_games_left_is_no_game() =>
        Assert.Null(Detect(capture: ["cs2.exe", "EscapeFromTarkov.exe"]));

    [Fact]
    public void Nothing_known_is_no_game() =>
        Assert.Null(Detect(@"Recordings\2026-12-01 20-07-40.mp4", running: ["Spotify"], scene: "Just Chatting"));
}
