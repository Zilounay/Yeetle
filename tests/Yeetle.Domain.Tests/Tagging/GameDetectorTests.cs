using Yeetle.Domain.Tagging;

namespace Yeetle.Domain.Tests.Tagging;

// Which game a clip comes from (#127).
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

    [Fact]
    public void The_running_game_names_a_fresh_clip() =>
        Assert.Equal("Counter-Strike 2", Detect(running: ["explorer.exe", "CS2.EXE", "Discord.exe"]));

    [Fact]
    public void A_capture_app_folder_or_file_name_names_the_game()
    {
        Assert.Equal("Escape from Tarkov", Detect(@"Escape From Tarkov\Escape From Tarkov 2026.01.01 - 21.30.12.02.DVR.mp4"));
        Assert.Equal("Arc Raiders", Detect(@"Arc Raiders 2026.12.01 - 20.01.02.mp4"));
        Assert.Equal("Counter-Strike 2", Detect(@"CS2\replay.mp4"));
    }

    [Fact]
    public void An_obs_scene_names_the_game_on_a_two_pc_setup() =>
        Assert.Equal("Arc Raiders", Detect(scene: "[GS] Arc Raiders", capture: ["CaptureCard.exe"]));

    [Fact]
    public void A_short_name_only_counts_as_a_whole_word()
    {
        Assert.Null(Detect(@"Recordings\Facecam2026.mp4", scene: "Facecam MkCS2 test"));
        Assert.Equal("Counter-Strike 2", Detect(scene: "cs2"));
    }

    [Fact]
    public void The_most_reliable_source_wins() =>
        Assert.Equal("Counter-Strike 2", Detect(@"Tarkov\clip.mp4", running: ["cs2.exe"], scene: "Tarkov"));

    [Fact]
    public void Several_games_are_narrowed_by_the_next_source() =>
        Assert.Equal("Escape from Tarkov", Detect(scene: "Tarkov raid", capture: ["cs2.exe", "EscapeFromTarkov.exe"]));

    [Fact]
    public void Several_games_left_is_no_game() =>
        Assert.Null(Detect(capture: ["cs2.exe", "EscapeFromTarkov.exe"]));

    [Fact]
    public void Nothing_known_is_no_game() =>
        Assert.Null(Detect(@"Recordings\2026-12-01 20-07-40.mp4", running: ["Spotify.exe"], scene: "Just Chatting"));
}
