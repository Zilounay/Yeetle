namespace Yeetle.Application.Diagnostics;

// Text log under the data folder (spec §10). Full paths stay in it, since logs never leave the PC.
public interface ILog
{
    void Info(string message);

    void Error(string message, Exception? exception = null);
}

// The log as the user sees it (#119, "Copy diagnostics"): today's file and its last lines.
public interface ILogFiles
{
    // The file written last, or null when there is none yet.
    string? LatestFile();

    // Blocking. The last lines of the latest file, oldest first; empty when it cannot be read.
    IReadOnlyList<string> LastLines(int count);
}
