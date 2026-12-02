using System.Diagnostics;
using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Clips;

// The programs running now (#127), as "cs2.exe". Only their names are read, never kept.
public sealed class RunningPrograms : IRunningPrograms
{
    private const string ProgramExtension = ".exe";

    public IReadOnlyCollection<string> Names()
    {
        var processes = Process.GetProcesses();
        try
        {
            return processes.Select(p => p.ProcessName + ProgramExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }
}
