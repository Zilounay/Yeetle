using Yeetle.Infrastructure.Clips;
using Yeetle.Infrastructure.Tagging;

namespace Yeetle.Infrastructure.Tests.Clips;

// What OBS was doing at a clip's time, from its log (#127).
public class ObsLogHistoryTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 19, 57, 7);

    private static readonly string[] Log =
    [
        "19:57:07.100: OBS 31.0.0 (64-bit, windows)",
        "19:57:11.146: [window-capture: 'Satis feed 1'] update settings:",
        "19:57:11.146: \texecutable: FactoryGameSteam-Win64-Shipping.exe",
        "19:57:11.146: \tmethod selected: Automatic",
        "19:57:12.000: Switched to scene 'Satisfactory Scenes'",
        "21:10:00.000: User switched to scene '[GS] Arc Raiders'",
        "21:10:05.000: [game-capture: 'Game'] attempting to hook process: PioneerGame.exe",
        "23:59:59.000: User switched to scene 'Just Chatting'",
        "00:30:00.000: User switched to scene 'Ending'",
    ];

    [Fact]
    public void The_scene_and_capture_programs_at_a_time_are_known()
    {
        var run = ObsLogHistory.Parse(Start, Log);

        var moment = run.At(new DateTime(2026, 12, 1, 21, 30, 0));

        Assert.Equal("[GS] Arc Raiders", moment.Scene);
        Assert.Equal(["FactoryGameSteam-Win64-Shipping.exe", "PioneerGame.exe"], moment.CapturePrograms.Order());
    }

    [Fact]
    public void Times_after_midnight_belong_to_the_next_day()
    {
        var run = ObsLogHistory.Parse(Start, Log);

        Assert.Equal("Ending", run.At(new DateTime(2026, 12, 2, 0, 45, 0)).Scene);
        Assert.Equal(new DateTime(2026, 12, 2, 0, 30, 0), run.End);
    }

    [Fact]
    public void A_folder_of_logs_answers_only_while_obs_ran()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var today = DateTime.Today.AddHours(10);
            File.WriteAllLines(Path.Combine(folder.FullName, today.ToString("yyyy-MM-dd HH-mm-ss") + ".txt"),
                ["10:00:01.000: Switched to scene 'CS2'"]);
            var history = new ObsLogHistory(folder.FullName);

            Assert.Equal("CS2", history.At(today.AddMinutes(5))?.Scene);
            Assert.Null(history.At(today.AddMinutes(-5)));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Starter_games_and_known_games_say_how_to_recognize_their_program()
    {
        var signatures = new JsonTagFiles(new AppPaths(Path.GetTempPath())).LoadGameSignatures();
        var starter = new JsonTagFiles(new AppPaths(Path.GetTempPath())).LoadStarterGames().Select(g => g.Name).ToList();

        // Each game once, a starter game under its own spelling ("Arc Raiders", not "ARC Raiders").
        Assert.Equal(signatures.Count, signatures.Select(s => s.Game).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(starter, name => Assert.Contains(name, signatures.Select(s => s.Game)));
        Assert.True(signatures.Count > 100);
        // Recognized by name only: Wardogs is not out, GTA VI has no PC version, TFT runs in League's program.
        string[] namesOnly = ["Wardogs", "Grand Theft Auto VI", "Teamfight Tactics"];
        Assert.All(signatures.Where(s => !namesOnly.Contains(s.Game)), s => Assert.NotEmpty(s.Programs));
    }
}
