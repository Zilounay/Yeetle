using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Yeetle.App.Resources;
using Yeetle.App.ViewModels;
using Yeetle.App.Views;
using Yeetle.Application.Files;
using Yeetle.Application.Library;
using Yeetle.Application.Sessions;
using Yeetle.Application.Shell;

namespace Yeetle.App.Services;

// Each dialog is modal over the active window, except the Tag Manager.
public sealed class WindowDialogs(
    Func<SourceFoldersViewModel> createSourceFolders, Func<TagManagerViewModel> createTagManager,
    Func<SettingsViewModel> createSettings, IShell shell)
    : IDialogs
{
    // Not modal: the Tag Manager stays open beside a running session (spec §5).
    private TagManagerWindow? _tagManager;
    private SettingsWindow? _settings;

    public static Window? ActiveWindow() =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.FirstOrDefault(w => w.IsActive && w is not VideoOverlayWindow) ?? desktop.MainWindow
            : null;

    public async Task ShowSourceFoldersAsync()
    {
        var viewModel = createSourceFolders();
        await viewModel.LoadAsync();
        await ShowAsync<object>(new SourceFoldersWindow { DataContext = viewModel });
    }

    public void ShowTagManager(string? newTagName = null)
    {
        if (_tagManager is { } open)
        {
            if (newTagName is not null && open.DataContext is TagManagerViewModel viewModel)
                viewModel.PendingName = newTagName;
            if (open.WindowState == WindowState.Minimized)
                open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var created = createTagManager();
        created.PendingName = newTagName ?? string.Empty;
        var window = new TagManagerWindow { DataContext = created };
        window.Closed += (_, _) =>
        {
            _tagManager = null;
            created.Dispose();
        };
        _tagManager = window;
        _ = created.LoadAsync();
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } main })
            window.Show(main);
        else
            window.Show();
    }

    // The Tag Manager is owned by the main window, so it would stay in front of it: it is minimized,
    // still open, and the Tag Manager button brings it back.
    public void ShowMainWindow()
    {
        if (_tagManager is { } tagManager)
            tagManager.WindowState = WindowState.Minimized;
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } main })
            main.Activate();
    }

    // Opens in the folder of the tags files, where tags.json and default-tags.json sit side by side.
    public async Task<string?> PickTagFileAsync(string title, string folder)
    {
        if (ActiveWindow() is not { } window)
            return null;
        var storage = window.StorageProvider;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await storage.TryGetFolderFromPathAsync(folder),
            FileTypeFilter = [new FilePickerFileType(Strings.TagFileType) { Patterns = [TagFilePattern] }],
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private const string TagFilePattern = "*.json";

    public void ShowSettings()
    {
        if (_settings is { } open)
        {
            open.Activate();
            return;
        }
        var created = createSettings();
        var window = new SettingsWindow { DataContext = created };
        window.Closed += (_, _) =>
        {
            _settings = null;
            created.Dispose();
        };
        _settings = window;
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } main })
            window.Show(main);
        else
            window.Show();
    }

    public Task<T?> ChooseAsync<T>(string title, string message, IReadOnlyList<(string Label, T Value)> choices)
        where T : struct =>
        ShowAsync<T?>(new ChoiceWindow(title, message, choices.Select(c => (c.Label, (object)c.Value))));

    public Task<SummaryChoice?> ShowSessionSummaryAsync(SessionSummary summary) =>
        ShowAsync<SummaryChoice?>(new SessionSummaryWindow { DataContext = new SessionSummaryViewModel(summary) });

    public Task<bool> ConfirmDeleteAsync(DeletePlan plan, bool fromSession) =>
        ShowAsync<bool>(new DeletePromptWindow { DataContext = new DeletePromptViewModel(plan, fromSession) });

    public Task<bool> ConfirmRenameAsync(RenamePreview preview, bool fromSession) =>
        ShowAsync<bool>(new RenamePromptWindow { DataContext = new RenamePromptViewModel(preview, fromSession) });

    public Task ShowMarkerSheetAsync(string text) => ShowAsync<object>(new MarkerSheetWindow(text));

    public Task<bool> ShowFileResultsAsync(string title, IReadOnlyList<FileOutcome> outcomes, bool canRestoreNames,
        string? showInFolder = null) =>
        ShowAsync<bool>(new FileResultsWindow
        {
            DataContext = new FileResultsViewModel(title, outcomes, canRestoreNames,
                showInFolder is null ? null : () => shell.ShowInFolder(showInFolder)),
        });

    public Task<FirstScanChoice?> AskFirstScanAsync(PendingFirstScan pending) =>
        ShowAsync<FirstScanChoice?>(new FirstScanWindow { DataContext = new FirstScanViewModel(pending) });

    public bool IsMainWindowShown =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow.IsVisible: true };

    // Closed with the X or Esc counts as no: nothing is sent and the app goes on. Null only when it
    // could not be shown.
    public async Task<bool?> AskStatisticsAsync() =>
        ActiveWindow() is null ? null : await ShowAsync<bool?>(new StatisticsNoticeWindow(shell.OpenLink)) ?? false;

    public Task ShowSupportAsync(string message, Action<string> count) =>
        ShowAsync<object>(new SupportWindow(message, count, shell.OpenLink));

    // Raised around every modal dialog, so the controls over the video can step aside and never
    // cover it.
    public static event EventHandler? DialogOpening;

    public static event EventHandler? DialogClosed;

    private static async Task<T?> ShowAsync<T>(Window dialog)
    {
        if (ActiveWindow() is not { } owner)
            return default;
        DialogOpening?.Invoke(null, EventArgs.Empty);
        try
        {
            return await dialog.ShowDialog<T?>(owner);
        }
        finally
        {
            DialogClosed?.Invoke(null, EventArgs.Empty);
        }
    }
}
