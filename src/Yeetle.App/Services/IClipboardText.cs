using Avalonia.Input.Platform;

namespace Yeetle.App.Services;

// Puts text on the clipboard, for view models.
public interface IClipboardText
{
    Task SetAsync(string text);
}

public sealed class WindowClipboard : IClipboardText
{
    public Task SetAsync(string text) => WindowDialogs.ActiveWindow()?.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
}
