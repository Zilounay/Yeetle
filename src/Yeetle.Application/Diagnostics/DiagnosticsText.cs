namespace Yeetle.Application.Diagnostics;

// "Copy diagnostics" (#119): what to paste in a report, built on this PC and only copied, never sent.
public sealed class DiagnosticsText(ILogFiles logs)
{
    // Enough to see what led to a problem, short enough to paste anywhere.
    public const int LogLines = 50;

    private const string NoLog = "(none)";

    // Blocking.
    public string Build(string version, string windows)
    {
        var lines = new List<string>
        {
            $"Yeetle {version}",
            $"Windows {windows}",
            $"Log: {logs.LatestFile() ?? NoLog}",
            string.Empty,
        };
        lines.AddRange(logs.LastLines(LogLines));
        return string.Join(Environment.NewLine, lines);
    }
}
