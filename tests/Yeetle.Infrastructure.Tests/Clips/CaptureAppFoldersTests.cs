using Yeetle.Infrastructure.Clips;

namespace Yeetle.Infrastructure.Tests.Clips;

// OBS's basic.ini (#106): the recording folder depends on the output mode.
public class CaptureAppFoldersTests
{
    [Fact]
    public void Simple_output_mode_uses_its_file_path()
    {
        const string ini = "[Output]\r\nMode=Simple\r\n\r\n[SimpleOutput]\r\nFilePath=H:/Recordings SSD\r\n\r\n[AdvOut]\r\nRecFilePath=C:/Other\r\n";

        Assert.Equal("H:/Recordings SSD", CaptureAppFolders.ObsRecordingPath(ini));
    }

    [Fact]
    public void Advanced_output_mode_uses_the_recording_path()
    {
        const string ini = "[Output]\nMode=Advanced\n[SimpleOutput]\nFilePath=C:/Simple\n[AdvOut]\nRecFilePath=D:\\Clips\n";

        Assert.Equal(@"D:\Clips", CaptureAppFolders.ObsRecordingPath(ini));
    }

    [Fact]
    public void A_profile_without_a_path_has_none()
    {
        Assert.Null(CaptureAppFolders.ObsRecordingPath("[General]\nName=Untitled\n"));
    }
}
