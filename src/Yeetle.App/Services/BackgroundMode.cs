using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Yeetle.App.Resources;
using Yeetle.Application.Settings;

namespace Yeetle.App.Services;

// Yeetle in the background (#125): with "Keep Yeetle running in the background" on, or when Windows
// started it at sign-in, closing the window leaves an icon in the notification area; Open brings the
// window back and Quit ends Yeetle. One for the app.
public sealed class BackgroundMode
{
    // The icon, drawn rather than shipped: the blue tile of the logo with its play triangle.
    private const int IconSize = 32;
    private const double IconCorner = 8;
    private static readonly Color IconBlue = Color.Parse("#2F6BFF");

    private TrayIcon? _tray;
    private SettingsService? _settings;
    private Window? _window;
    private bool _startedHidden;

    public static BackgroundMode Instance { get; } = new();

    // The user asked to quit from the tray: the window really closes.
    public bool IsQuitting { get; private set; }

    // Closing the window hides it instead of ending Yeetle.
    public bool KeepsRunning => _startedHidden || _settings?.Values.General.RunInBackground == true;

    public void Attach(Window window, SettingsService settings, bool startedHidden)
    {
        _window = window;
        _settings = settings;
        _startedHidden = startedHidden;
        settings.Changed += (_, _) => Update();
        Loc.Instance.Changed += (_, _) => Relocalize();
        Update();
    }

    public void Open()
    {
        if (_window is null)
            return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void Quit()
    {
        IsQuitting = true;
        _window?.Close();
    }

    private void Update()
    {
        if (!KeepsRunning)
        {
            _tray?.Dispose();
            _tray = null;
            return;
        }
        if (_tray is not null || Avalonia.Application.Current is not { } app)
            return;
        var open = new NativeMenuItem();
        open.Click += (_, _) => Open();
        var quit = new NativeMenuItem();
        quit.Click += (_, _) => Quit();
        _tray = new TrayIcon { Icon = DrawIcon(), Menu = [open, quit] };
        _tray.Clicked += (_, _) => Open();
        TrayIcon.SetIcons(app, [_tray]);
        Relocalize();
    }

    private void Relocalize()
    {
        if (_tray is null)
            return;
        _tray.ToolTipText = Strings.TrayTip;
        if (_tray.Menu?.Items is [NativeMenuItem open, NativeMenuItem quit])
        {
            open.Header = Strings.TrayOpen;
            quit.Header = Strings.TrayQuit;
        }
    }

    private static WindowIcon DrawIcon()
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(IconSize, IconSize));
        using (var context = bitmap.CreateDrawingContext())
        {
            context.DrawRectangle(new SolidColorBrush(IconBlue), null, new RoundedRect(new Rect(0, 0, IconSize, IconSize), IconCorner));
            // A play triangle, centred a little to the right as play signs are.
            var triangle = new PolylineGeometry([new Point(12, 9), new Point(24, 16), new Point(12, 23)], isFilled: true);
            context.DrawGeometry(Brushes.White, null, triangle);
        }
        // Kept for the icon's lifetime: the tray draws from it.
        return new WindowIcon(bitmap);
    }
}
