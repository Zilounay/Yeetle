using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Yeetle.App.Services;
using Yeetle.App.Theming;
using Yeetle.App.ViewModels;
using Yeetle.App.Views;
using Yeetle.Application.Data;
using Yeetle.Application.Diagnostics;
using Yeetle.Application.Library;
using Yeetle.Application.Onboarding;
using Yeetle.Application.Settings;
using Yeetle.Application.Statistics;
using Yeetle.Application.Tagging;

namespace Yeetle.App;

// What the host (Yeetle.Desktop), which owns the services, hands to the app.
public sealed record AppServices(
    IDatabaseStartup Database,
    TagFileImport TagFiles,
    IAppActivation Activation,
    Func<MainWindowViewModel> CreateMainViewModel,
    Func<RecoveryViewModel> CreateRecoveryViewModel,
    SettingsService Settings,
    UsageStatistics Statistics);

public partial class App : Avalonia.Application
{
    public AppServices? Services { get; init; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = Services ?? throw new InvalidOperationException($"{nameof(Services)} must be set before the app starts.");
            // The colours, before any window opens, and live after each change (#69).
            Appearance.Instance.Apply(services.Settings.Values.Appearance);
            services.Settings.Changed += (_, _) => Appearance.Instance.Apply(services.Settings.Values.Appearance);
            // A second launch, or the tray: the window comes back, also when it was hidden in the background (#125).
            services.Activation.ActivationRequested += (_, _) => Dispatcher.UIThread.Post(BackgroundMode.Instance.Open);
            _ = StartAsync(desktop, services);
        }

        base.OnFrameworkInitializationCompleted();
    }

    // The database is checked and upgraded off the UI thread before any window uses it.
    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, AppServices services)
    {
        var check = await Task.Run(services.Database.Prepare);
        if (check.State == DatabaseState.Ready)
        {
            await ShowMainAsync(desktop, services);
            return;
        }
        var recovery = services.CreateRecoveryViewModel();
        recovery.Show(check);
        var window = new RecoveryWindow { DataContext = recovery };
        recovery.Recovered += async (_, _) =>
        {
            // The main window opens first, so closing this one does not end the app.
            await ShowMainAsync(desktop, services);
            window.Close();
        };
        desktop.MainWindow = window;
        window.Show();
    }

    private static async Task ShowMainAsync(IClassicDesktopStyleApplicationLifetime desktop, AppServices services)
    {
        // New tags from the tags files arrive before any screen loads the vocabulary (spec §6). A
        // file that cannot be read is logged and leaves the tags as they are.
        // Only the starter games the user chose are imported (#104); a library made before the
        // choice existed has it inferred once, and saved.
        var settings = services.Settings;
        // Until the setup asks which games (#107), a new library gets no game yet: an empty choice,
        // not saved, so it is not mistaken for one.
        var waitsForSetup = OnboardingSwitch.Setup && !settings.Values.Onboarding.SetupDone && settings.Values.StarterTags.Games is null;
        IReadOnlyList<string>? games = waitsForSetup ? [] : settings.Values.StarterTags.Games;
        var import = await Task.Run(() => services.TagFiles.ImportAtStart(games));
        // Also when a chosen game was deleted in the Tag Manager: it leaves the choice (#104).
        if (import.Inferred || (games is not null && !import.ChosenGames.SequenceEqual(games)))
            await settings.ChangeAsync(s => s.StarterTags.Games = [.. import.ChosenGames]);
        // The intro tips resume where they were left (#108).
        IntroTips.Instance.Attach(settings);
        var viewModel = services.CreateMainViewModel();
        await viewModel.PrepareAsync();
        var window = new MainWindow { DataContext = viewModel };
        desktop.MainWindow = window;
        // Started by Windows at sign-in (#125): straight to the tray. The window still opens once, unseen,
        // so its start-up (scan, watching) runs.
        var hidden = desktop.Args?.Contains(StartupArguments.Background) == true;
        BackgroundMode.Instance.Attach(window, settings, hidden);
        UsageClock.Start(services.Statistics, desktop, () => viewModel.Session.IsActive, hidden);
        if (hidden)
        {
            window.ShowActivated = false;
            window.Opacity = 0;
            window.Show();
            window.Hide();
            window.Opacity = 1;
            return;
        }
        window.Show();
    }

}
