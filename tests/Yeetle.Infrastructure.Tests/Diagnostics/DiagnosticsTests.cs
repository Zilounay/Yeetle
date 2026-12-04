using Yeetle.Application.Diagnostics;
using Yeetle.Infrastructure.Diagnostics;
using Yeetle.Infrastructure.Tests.Data;

namespace Yeetle.Infrastructure.Tests.Diagnostics;

// "Copy diagnostics" (#119): the version, Windows, the log file and its last lines.
public class DiagnosticsTests : IDisposable
{
    private readonly TestDataFolder _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public void The_text_holds_the_versions_the_log_file_and_only_its_last_lines()
    {
        var log = new FileLog(_data.Paths, _data.Clock);
        for (var i = 1; i <= DiagnosticsText.LogLines + 5; i++)
            log.Info($"line {i}");

        var lines = new DiagnosticsText(log).Build("1.2.3", "10.0.26200").Split(Environment.NewLine);

        Assert.Equal("Yeetle 1.2.3", lines[0]);
        Assert.Equal("Windows 10.0.26200", lines[1]);
        Assert.Equal($"Log: {log.LatestFile()}", lines[2]);
        Assert.StartsWith(_data.Paths.Logs, log.LatestFile());
        Assert.EndsWith("line 6", lines[4]);
        Assert.EndsWith($"line {DiagnosticsText.LogLines + 5}", lines[^1]);
        Assert.Equal(4 + DiagnosticsText.LogLines, lines.Length);
    }

    [Fact]
    public void Without_a_log_it_says_so() =>
        Assert.Contains("Log: (none)", new DiagnosticsText(new FileLog(_data.Paths, _data.Clock)).Build("1.2.3", "10"));
}
