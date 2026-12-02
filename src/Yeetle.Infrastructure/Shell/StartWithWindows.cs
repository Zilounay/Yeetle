using Microsoft.Win32;
using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Shell;

// "Start with Windows" (#125): a value in the user's Run key (no admin rights needed), starting
// Yeetle straight to the tray. Off unless the user turns it on.
public sealed class StartWithWindows : IStartWithWindows
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Yeetle";

    public bool IsOn
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public void Set(bool on)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } program)
            return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on)
            key.SetValue(ValueName, $"\"{program}\" {StartupArguments.Background}");
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
