using Avalonia.Controls;
using Yeetle.App.ViewModels;

namespace Yeetle.App.Views;

// Closes with the SetupOutcome; closing it by hand is SetupOutcome.Closed (reopens next start).
public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not SetupViewModel viewModel)
                return;
            viewModel.Finished += (_, outcome) => Close(outcome);
            Opened += (_, _) => _ = viewModel.LoadAsync();
        };
    }
}
