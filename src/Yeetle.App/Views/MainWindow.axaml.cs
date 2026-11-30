using Avalonia.Controls;
using Yeetle.App.Input;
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
