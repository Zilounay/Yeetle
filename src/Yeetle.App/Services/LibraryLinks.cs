using Yeetle.Domain.Tagging;

namespace Yeetle.App.Services;

// Lets the Tag Manager, a window of its own, show the library filtered on a tag (#69 review). The
// main window answers, and says when it cannot: the Explorer waits while a session runs (spec §5).
public sealed class LibraryLinks
{
    public event EventHandler<TagId>? FindClipsRequested;

    // Raised when CanFindClips changes.
    public event EventHandler? AvailabilityChanged;

    public bool CanFindClips
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            AvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }
    } = true;

    public void FindClips(TagId tag)
    {
        if (CanFindClips)
            FindClipsRequested?.Invoke(this, tag);
    }
}
