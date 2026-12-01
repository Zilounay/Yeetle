using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yeetle.App.Resources;
using Yeetle.App.Services;

namespace Yeetle.App.Controls;

// Marks the control an intro tip is about (#108): Spotlight.Target="keep".
public static class Spotlight
{
    public static readonly AttachedProperty<string?> TargetProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Target", typeof(Spotlight));

    public static string? GetTarget(Control control) => control.GetValue(TargetProperty);

    public static void SetTarget(Control control, string? value) => control.SetValue(TargetProperty, value);
}

// The intro tip's spotlight in one window (#108): the window darkened except a hole around the
// tip's target, a short bubble beside it and "Skip intro" at the top right. Clicks go through the
// hole only. With Dim off (the controls window over the video, whose picture stays undimmed) it
// only shows the bubble and a ring, and only when the target is in its window. Lays itself over
// everything of its window: put it last in the root panel.
public sealed class SpotlightLayer : Panel
{
    public static readonly StyledProperty<bool> DimProperty = AvaloniaProperty.Register<SpotlightLayer, bool>(nameof(Dim), true);

    // How dark the window gets around the target: about 70% black, as decided on #108.
    private static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(0xB3, 0, 0, 0));
    private static readonly IBrush BubbleBrush = new SolidColorBrush(Color.Parse("#F21C2130"));
    private static readonly IBrush RingBrush = new SolidColorBrush(Color.Parse("#E6FFFFFF"));
    // Room left around the target inside the hole, and between the hole and the bubble.
    private const double HolePadding = 8;
    private const double BubbleGap = 12;
    private const double HoleRadius = 12;
    private const double BubbleMaxWidth = 340;
    private const double EdgeMargin = 16;
    // How often the target's place is looked at again while a tip shows (it may move or appear).
    private static readonly TimeSpan FollowInterval = TimeSpan.FromMilliseconds(200);

    private readonly Avalonia.Controls.Shapes.Path _shade = new() { Fill = Shade };
    private readonly Border _ring = new() { BorderBrush = RingBrush, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(HoleRadius), IsHitTestVisible = false };
    private readonly Border _bubble;
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 14 };
    private readonly Button _gotIt = new();
    private readonly Button _skip = new();
    private readonly TextBlock _confirmText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
    private readonly Button _confirmYes = new();
    private readonly Button _confirmNo = new();
    private readonly StackPanel _confirm;
    private readonly DispatcherTimer _follow;
    private Rect? _hole;

    public SpotlightLayer()
    {
        var tips = IntroTips.Instance;
        _gotIt.Classes.Add("primary");
        _gotIt.HorizontalAlignment = HorizontalAlignment.Right;
        _gotIt.Command = tips.GotItCommand;
        _skip.Classes.Add("ghost");
        _skip.Command = tips.AskSkipCommand;
        _skip.HorizontalAlignment = HorizontalAlignment.Right;
        _skip.VerticalAlignment = VerticalAlignment.Top;
        _skip.Margin = new Thickness(EdgeMargin);
        _confirmYes.Classes.Add("primary");
        _confirmYes.Command = tips.SkipCommand;
        _confirmNo.Classes.Add("ghost");
        _confirmNo.Command = tips.CancelSkipCommand;
        _confirm = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                _confirmText,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { _confirmNo, _confirmYes } },
            },
        };
        _bubble = new Border
        {
            Background = BubbleBrush,
            CornerRadius = new CornerRadius(HoleRadius),
            Padding = new Thickness(16, 12),
            MaxWidth = BubbleMaxWidth,
            BoxShadow = BoxShadows.Parse("0 8 24 0 #80000000"),
            Child = new StackPanel { Spacing = 10, Children = { _text, _gotIt, _confirm } },
        };
        Children.Add(_shade);
        Children.Add(_ring);
        Children.Add(_bubble);
        Children.Add(_skip);
        _follow = new DispatcherTimer { Interval = FollowInterval };
        _follow.Tick += (_, _) => Follow();
        Relocalize();
        Loc.Instance.Changed += (_, _) => Relocalize();
        tips.PropertyChanged += (_, _) => Update();
        AttachedToVisualTree += (_, _) => Update();
        DetachedFromVisualTree += (_, _) => _follow.Stop();
        Update();
    }

    public bool Dim
    {
        get => GetValue(DimProperty);
        set => SetValue(DimProperty, value);
    }

    private void Relocalize()
    {
        _gotIt.Content = Strings.IntroGotIt;
        _skip.Content = Strings.IntroSkip;
        _confirmText.Text = Strings.IntroSkipConfirm;
        _confirmYes.Content = Strings.IntroSkipYes;
        _confirmNo.Content = Strings.IntroSkipNo;
    }

    private void Update()
    {
        var tips = IntroTips.Instance;
        _text.Text = tips.Text;
        _gotIt.IsVisible = tips.HasGotIt && !tips.IsConfirmingSkip;
        _text.IsVisible = !tips.IsConfirmingSkip;
        _confirm.IsVisible = tips.IsConfirmingSkip;
        if (tips.IsShown && TopLevel.GetTopLevel(this) is not null)
            _follow.Start();
        else
            _follow.Stop();
        Follow();
    }

    // Where the target is now, in this layer: the hole goes there.
    private void Follow()
    {
        var tips = IntroTips.Instance;
        var target = tips.Target is { } key ? FindTarget(key) : null;
        _hole = target is not null && target.TranslatePoint(default, this) is { } origin
            ? new Rect(origin, target.Bounds.Size).Inflate(HolePadding)
            : null;
        var shown = tips.IsShown && (Dim || _hole is not null);
        IsVisible = shown;
        _skip.IsVisible = shown && Dim;
        _ring.IsVisible = shown && !Dim && _hole is not null;
        _bubble.IsVisible = shown && (_hole is not null || tips.IsConfirmingSkip);
        var full = new RectangleGeometry(new Rect(Bounds.Size));
        _shade.Data = _hole is { } hole
            ? new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(hole, HoleRadius, HoleRadius))
            : full;
        _shade.IsVisible = shown && Dim;
        InvalidateArrange();
    }

    private Control? FindTarget(string key) =>
        TopLevel.GetTopLevel(this)?.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(c => Spotlight.GetTarget(c) == key && c.IsEffectivelyVisible && c.Bounds.Width > 0);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var full = new Rect(finalSize);
        _shade.Arrange(full);
        _skip.Arrange(full);
        if (_hole is { } hole)
            _ring.Arrange(hole);
        _bubble.Measure(new Size(BubbleMaxWidth, finalSize.Height));
        var size = _bubble.DesiredSize;
        var spot = _hole ?? new Rect(finalSize.Width / 2, finalSize.Height / 2, 0, 0);
        // Below the target when there is room, else above it; kept inside the window.
        var y = spot.Bottom + BubbleGap + size.Height <= finalSize.Height - EdgeMargin
            ? spot.Bottom + BubbleGap
            : spot.Top - BubbleGap - size.Height;
        var x = spot.Center.X - size.Width / 2;
        x = Math.Clamp(x, EdgeMargin, Math.Max(EdgeMargin, finalSize.Width - size.Width - EdgeMargin));
        y = Math.Clamp(y, EdgeMargin, Math.Max(EdgeMargin, finalSize.Height - size.Height - EdgeMargin));
        _bubble.Arrange(new Rect(new Point(x, y), size));
        return finalSize;
    }
}
