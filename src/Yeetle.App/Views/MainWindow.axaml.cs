using Avalonia.Controls;
using Yeetle.App.Input;
using Yeetle.App.Services;
using Yeetle.App.ViewModels;

namespace Yeetle.App.Views;

public partial class MainWindow : Window
{
    // Set once the user answered the close question, so the second Close goes through.
    private bool _closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        HotkeyRouting.Attach(this, () => ViewModel);
        Opened += (_, _) =>
        {
            if (ViewModel is not { } viewModel)
                return;
            // Clips waiting after OBS stopped (#125): a notification, unless Yeetle is in front already.
            viewModel.ReviewReady += (_, clips) =>
            {
                if (IsVisible && IsActive)
                    return;
                new ReviewReadyWindow(clips, () =>
                {
                    BackgroundMode.Instance.Open();
                    viewModel.ShowSessionCommand.Execute(null);
                }).Show();
            };
            var overlay = new VideoOverlayWindow { DataContext = viewModel };
            // The controls window only shows with the controls: the app starts on the home page, where
            // there is no video to lay them over.
            overlay.SetShown(viewModel.ShowOverlay);
            overlay.Follow(this, Player.Video);
            viewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainWindowViewModel.ShowOverlay))
                    overlay.SetShown(viewModel.ShowOverlay);
            };
            _ = viewModel.StartAsync();
        };
        Activated += (_, _) => ViewModel?.OnActivated();
        Closing += OnClosing;
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    // Closing mid-session pauses it (spec §5): the window waits until its journal is written.
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;
        // In the background (#125): the window hides, a running session pauses, Yeetle keeps watching.
        var background = BackgroundMode.Instance;
        if (background.KeepsRunning && !background.IsQuitting)
        {
            e.Cancel = true;
            if (viewModel.Session.IsActive)
                await viewModel.ConfirmCloseAsync();
            Hide();
            return;
        }
        if (!_closeConfirmed && viewModel.Session.IsActive)
        {
            e.Cancel = true;
            if (!await viewModel.ConfirmCloseAsync())
                return;
            _closeConfirmed = true;
            Close();
            return;
        }
        viewModel.OnClosing();
    }
}
