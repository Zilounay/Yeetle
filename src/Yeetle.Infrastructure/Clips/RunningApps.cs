using System.ComponentModel;
using System.Diagnostics;
using Yeetle.Application.Library;
using Yeetle.Domain.Tagging;

namespace Yeetle.Infrastructure.Clips;

// The programs running now (#127): each one's file ("PioneerGame.exe") and, for programs with a
// window, the description Task Manager shows ("ARC Raiders"). Nothing is kept.
public sealed class RunningApps : IRunningApps
{
    private const string ProgramExtension = ".exe";

    public IReadOnlyCollection<RunningApp> Now()
    {
        var processes = Process.GetProcesses();
        try
        {
            return processes.Select(p => new RunningApp(p.ProcessName + ProgramExtension, Description(p))).ToList();
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    // Only programs with a window, like games: reading every process's file is slower, and services
    // never are games. Some processes (protected, elevated, anti-cheat) cannot be read: no description.
    private static IReadOnlyList<string> Description(Process process)
    {
        try
        {
            if (process.MainWindowHandle == IntPtr.Zero)
                return [];
            return process.MainModule?.FileVersionInfo.FileDescription is { Length: > 0 } description ? [description] : [];
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
