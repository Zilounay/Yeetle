using System.ComponentModel;
using System.Diagnostics;
using Yeetle.Application.Library;
using Yeetle.Domain.Tagging;

namespace Yeetle.Infrastructure.Clips;

// The programs running now (#127): each one's file ("PioneerGame.exe") and, for programs with a
// window, the description Task Manager shows ("ARC Raiders") and the folders of its path
// ("…\steamapps\common\Arc Raiders\PioneerGame\Binaries\Win64"). Nothing is kept.
public sealed class RunningApps : IRunningApps
{
    private const string ProgramExtension = ".exe";

    public IReadOnlyCollection<RunningApp> Now()
    {
        var processes = Process.GetProcesses();
        try
        {
            return processes.Select(Describe).ToList();
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    // Only programs with a window, like games: reading every process's file is slower, and services
    // never are games. Some processes (protected, elevated, anti-cheat) cannot be read: the file name
    // alone then.
    private static RunningApp Describe(Process process)
    {
        var program = process.ProcessName + ProgramExtension;
        try
        {
            if (process.MainWindowHandle == IntPtr.Zero || process.MainModule is not { } module)
                return new RunningApp(program, []);
            var description = module.FileVersionInfo.FileDescription;
            return new RunningApp(program, description is { Length: > 0 } ? [description] : [])
            {
                Folders = Folders(module.FileName),
            };
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            return new RunningApp(program, []);
        }
    }

    // The folders a program sits in, from the drive down.
    public static IReadOnlyList<string> Folders(string path) =>
        Path.GetDirectoryName(path) is { } folder
            ? folder.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            : [];
}
