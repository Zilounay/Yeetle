using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Yeetle.App.Views;

// Opens a block of the video controls while the pointer is on it (#93), and keeps it open while the
// pointer stays within the open block's edges plus a margin, so dragging the volume slider past its
// end or brushing the edge never closes it. Once the pointer has left, the block waits a moment
// before closing, so coming back in time keeps it open (#69 review).
//
// The block gets two classes: "shown" puts its hidden parts in the layout, "open" fades them in.
// Closing fades them out first, then takes them out of the layout.
public sealed class HoverExpander
{
    public const string ShownClass = "shown";
    public const string OpenClass = "open";

    // Room around the open block that still counts as on it.
    private const double Margin = 24;

    // How long the pointer may be away before the block closes.
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    // As long as the fade in VideoOverlayWindow's styles, so the parts leave the layout once invisible.
    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(200);

    private readonly Control _block;
    private readonly DispatcherTimer _closeTimer;
    private readonly DispatcherTimer _hideTimer;
    private bool _pressed;
    private bool _pinned;

    // trigger opens the block when the pointer reaches it; the block itself when null.
    public HoverExpander(Window window, Control block, Control? trigger = null)
    {
        _block = block;
        _closeTimer = new DispatcherTimer { Interval = Grace };
        _closeTimer.Tick += (_, _) => Close();
        _hideTimer = new DispatcherTimer { Interval = FadeOut };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!IsOpen)
                SetClass(ShownClass, false);
        };
        (trigger ?? block).PointerEntered += (_, _) => Open();
        // A slider's thumb handles its pointer events itself, so handled ones are listened to too.
        block.AddHandler(InputElement.PointerPressedEvent, (_, _) => _pressed = true, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            _pressed = false;
            Follow(e.GetPosition(_block));
        }, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.PointerMovedEvent, (_, e) => Follow(e.GetPosition(_block)), RoutingStrategies.Tunnel, true);
        window.PointerExited += (_, _) => StartClosing();
    }

    public bool IsOpen { get; private set; }

    // Raised when it opens or closes, for what has to move along (the theatre-mode tags).
    public event EventHandler<bool>? OpenChanged;

    // A list opened from the block is a window of its own: the block stays open meanwhile.
    public void SetPinned(bool pinned)
    {
        _pinned = pinned;
        if (pinned)
            Open();
        else
            StartClosing();
    }

    public void Close()
    {
        _closeTimer.Stop();
        if (!IsOpen)
            return;
        IsOpen = false;
        SetClass(OpenClass, false);
        _hideTimer.Stop();
        _hideTimer.Start();
        OpenChanged?.Invoke(this, false);
    }

    private void Open()
    {
        _closeTimer.Stop();
        if (IsOpen)
            return;
        IsOpen = true;
        _hideTimer.Stop();
        SetClass(ShownClass, true);
        SetClass(OpenClass, true);
        OpenChanged?.Invoke(this, true);
    }

    private void Follow(Point position)
    {
        if (!IsOpen)
            return;
        var area = new Rect(_block.Bounds.Size).Inflate(Margin);
        if (_pressed || _pinned || area.Contains(position))
            _closeTimer.Stop();
        else
            StartClosing();
    }

    private void StartClosing()
    {
        if (!IsOpen || _pressed || _pinned || _closeTimer.IsEnabled)
            return;
        _closeTimer.Start();
    }

    private void SetClass(string name, bool on) => _block.Classes.Set(name, on);
}
