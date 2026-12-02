using Yeetle.Domain.Clips;

namespace Yeetle.Application.Library;

// Watches the source folders for new videos (#125), so clips come in while Yeetle sits in the
// background. NewFiles fires once things are quiet again, on a background thread; the scan that
// follows still leaves files being written for later (spec §4).
public interface IFolderWatcher
{
    event EventHandler? NewFiles;

    // Watches exactly these folders from now on.
    void Watch(IReadOnlyList<SourceFolder> folders, IReadOnlyCollection<string> extensions);
}

// "Start with Windows" (#125): Yeetle starts in the background when the user signs in.
public interface IStartWithWindows
{
    bool IsOn { get; }

    void Set(bool on);
}

// The argument Windows starts Yeetle with at sign-in: straight to the tray, no window.
public static class StartupArguments
{
    public const string Background = "--background";
}
