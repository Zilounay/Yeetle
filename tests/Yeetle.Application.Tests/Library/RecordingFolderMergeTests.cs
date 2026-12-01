using Yeetle.Application.Library;

namespace Yeetle.Application.Tests.Library;

// One suggestion per folder in the setup (#106).
public class RecordingFolderMergeTests
{
    [Fact]
    public void The_same_folder_from_two_apps_is_one_suggestion_naming_both()
    {
        var merged = RecordingFolderFinder.Merge(
        [
            new("OBS Studio", @"D:\Clips", false),
            new("Medal", @"d:/clips/", true),
        ]);

        var folder = Assert.Single(merged);
        Assert.Equal(@"D:\Clips", folder.Path);
        Assert.Equal(["OBS Studio", "Medal"], folder.Apps);
        Assert.True(folder.IncludeSubfolders);
    }

    [Fact]
    public void A_folder_inside_one_scanned_with_subfolders_joins_it()
    {
        var merged = RecordingFolderFinder.Merge(
        [
            new("OBS Studio", @"D:\Clips\Tarkov", false),
            new("Medal", @"D:\Clips", true),
        ]);

        var folder = Assert.Single(merged);
        Assert.Equal(@"D:\Clips", folder.Path);
        Assert.Equal(["Medal", "OBS Studio"], folder.Apps);
    }

    [Fact]
    public void A_folder_inside_one_without_subfolders_stays_on_its_own()
    {
        var merged = RecordingFolderFinder.Merge(
        [
            new("OBS Studio", @"D:\Clips", false),
            new("Xbox Game Bar", @"D:\Clips\Captures", false),
            new("Bandicam", "  ", false),
        ]);

        Assert.Equal([@"D:\Clips", @"D:\Clips\Captures"], merged.Select(m => m.Path));
    }
}
