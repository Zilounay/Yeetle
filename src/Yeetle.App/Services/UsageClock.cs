using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Yeetle.Application.Statistics;

namespace Yeetle.App.Services;

// Tells the statistics, every few seconds, what Yeetle is doing (#21): reviewing, in front, open behind
// another app, or in the tray. Writing and sending happen in the background.
public sealed class UsageClock
{
    // Ticks between two writes: one a minute.
    private const int TicksPerWrite = 6;

    // A Yeetle left in the tray for days sends now and then, not only at start.
    private static readonly TimeSpan UploadInterval = TimeSpan.FromHours(6);

    // Closing never waits longer than this for the last counts to be written.
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(2);

    private readonly UsageStatistics _statistics;
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly Func<bool> _isInSession;
    private readonly DispatcherTimer _ticks;
    private readonly DispatcherTimer _uploads;
    private int _count;

    private UsageClock(UsageStatistics statistics, IClassicDesktopStyleApplicationLifetime desktop, Func<bool> isInSession)
    {
        _statistics = statistics;
        _desktop = desktop;
        _isInSession = isInSession;
        _ticks = new DispatcherTimer { Interval = UsageStatistics.TickInterval };
        _ticks.Tick += (_, _) => Tick();
        _uploads = new DispatcherTimer { Interval = UploadInterval };
        _uploads.Tick += (_, _) => _ = statistics.UploadAsync();
    }

    public static void Start(UsageStatistics statistics, IClassicDesktopStyleApplicationLifetime desktop, Func<bool> isInSession, bool hidden)
    {
        statistics.Count(hidden ? UsageNames.AppStartsHidden : UsageNames.AppStarts);
        var clock = new UsageClock(statistics, desktop, isInSession);
        statistics.Tick(clock.State());
        clock._ticks.Start();
        clock._uploads.Start();
        _ = statistics.UploadAsync();
        desktop.Exit += (_, _) =>
        {
            statistics.Tick(clock.State());
            Task.Run(statistics.FlushAsync).Wait(CloseLimit);
        };
    }

    private void Tick()
    {
        _statistics.Tick(State());
        if (++_count % TicksPerWrite == 0)
            _ = _statistics.FlushAsync();
    }

    private UsageState State() =>
        _desktop.Windows.Any(w => w.IsActive) ? _isInSession() ? UsageState.Session : UsageState.Focus
        : _desktop.MainWindow is { IsVisible: true, WindowState: not WindowState.Minimized } ? UsageState.Open
        : UsageState.Tray;
}
