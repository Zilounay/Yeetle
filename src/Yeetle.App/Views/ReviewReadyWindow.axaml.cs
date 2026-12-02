using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Yeetle.App.Resources;

namespace Yeetle.App.Views;

// The "Review now?" notification (#125). Review now opens Yeetle on its home page; Later, or a
// minute without an answer, closes it.
public partial class ReviewReadyWindow : Window
{
    private static readonly TimeSpan ShownFor = TimeSpan.FromMinutes(1);
    // Room left between the notification and the screen's edges.
    private const int EdgeMargin = 16;

    public ReviewReadyWindow()
        : this(0, () => { })
    {
    }

    public ReviewReadyWindow(int clips, Action review)
    {
        InitializeComponent();
        TitleText.Text = string.Format(Strings.ReviewReadyTitle, clips);
        ReviewButton.Click += (_, _) =>
        {
            Close();
            review();
        };
        LaterButton.Click += (_, _) => Close();
        DispatcherTimer.RunOnce(Close, ShownFor);
        Opened += (_, _) => PlaceBottomRight();
    }

    private void PlaceBottomRight()
    {
        if (Screens.Primary is not { } screen)
            return;
        var area = screen.WorkingArea;
        var size = PixelSize.FromSize(Bounds.Size, screen.Scaling);
        Position = new PixelPoint(area.Right - size.Width - EdgeMargin, area.Bottom - size.Height - EdgeMargin);
    }
}
