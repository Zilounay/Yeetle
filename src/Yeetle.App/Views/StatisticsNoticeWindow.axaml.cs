using Avalonia.Controls;
using Yeetle.Application.Statistics;

namespace Yeetle.App.Views;

// The statistics question at the first start (#164). Continue returns the switch; closing returns null, read as off by WindowDialogs.
public partial class StatisticsNoticeWindow : Window
{
    public StatisticsNoticeWindow() => InitializeComponent();

    public StatisticsNoticeWindow(Action<string> openLink) : this()
    {
        PrivacyButton.Click += (_, _) => openLink(YeetleLinks.Privacy);
        ContinueButton.Click += (_, _) => Close(SendSwitch.IsChecked == true);
    }
}
