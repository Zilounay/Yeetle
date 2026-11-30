using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yeetle.App.Input;
using Yeetle.App.ViewModels;

namespace Yeetle.App.Views;

public partial class TagManagerWindow : Window
{
    private const string CardClass = "cardTop";
    private const string ChipClass = "chip";
    private const string SelectedClass = "selected";

    private TagManagerViewModel? _viewModel;

    public TagManagerWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Watch(DataContext as TagManagerViewModel);
        // Read before any control, so the key waited for never reaches a focused button, and Ctrl+Z
        // undoes a Tag Manager change even from a text field (#69 review).
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        NameBox.KeyDown += (_, e) => OnFieldKeyDown(e, vm => vm.CommitNameAsync());
        NameBox.LostFocus += (_, _) => _ = _viewModel?.CommitNameAsync();
        FileNameBox.KeyDown += (_, e) => OnFieldKeyDown(e, vm => vm.CommitFileNameAsync());
        FileNameBox.LostFocus += (_, _) => _ = _viewModel?.CommitFileNameAsync();
    }

    private void Watch(TagManagerViewModel? viewModel)
    {
        if (_viewModel is not null)
            _viewModel.NameFocusRequested -= OnNameFocusRequested;
        _viewModel = viewModel;
        if (viewModel is not null)
            viewModel.NameFocusRequested += OnNameFocusRequested;
    }

    // After the cards are updated and laid out: the name field may only just have become visible
    // with the new selection (#62).
    private void OnNameFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => FocusName(retryAfterLayout: true), DispatcherPriority.Background);

    private void FocusName(bool retryAfterLayout)
    {
        if (!NameBox.IsEffectivelyVisible && retryAfterLayout)
        {
            EventHandler? retry = null;
            retry = (_, _) =>
            {
                NameBox.LayoutUpdated -= retry;
                FocusName(retryAfterLayout: false);
            };
            NameBox.LayoutUpdated += retry;
            return;
        }
        Activate();
        NameBox.Focus();
        NameBox.SelectAll();
        ShowSelected();
    }

    // What was just added comes into view, without moving anything else (#69 review): the selected
    // chip, or else the selected card. The list is virtualized (#78): its row is made first.
    private void ShowSelected()
    {
        if (_viewModel?.SelectedRowIndex is not ({ } index and >= 0))
            return;
        CardList.ScrollIntoView(index);
        Dispatcher.UIThread.Post(() =>
        {
            var controls = CardList.GetVisualDescendants().OfType<Control>().Where(c => c.Classes.Contains(SelectedClass)).ToList();
            var selected = controls.FirstOrDefault(c => c.Classes.Contains(ChipClass))
                           ?? controls.FirstOrDefault(c => c.Classes.Contains(CardClass));
            selected?.BringIntoView();
        }, DispatcherPriority.Background);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { } viewModel)
            return;
        var press = KeyPress.From(e);
        if (viewModel.IsCapturingHotkey)
        {
            e.Handled = true;
            _ = viewModel.CaptureHotkeyAsync(press);
        }
        else if (viewModel.IsUndoKey(press))
        {
            e.Handled = true;
            viewModel.UndoCommand.Execute(null);
        }
    }

    private void OnFieldKeyDown(KeyEventArgs e, Func<TagManagerViewModel, Task> commit)
    {
        if (e.Key != Key.Enter || _viewModel is null)
            return;
        e.Handled = true;
        _ = commit(_viewModel);
    }
}
