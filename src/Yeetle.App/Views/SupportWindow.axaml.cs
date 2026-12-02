using Avalonia.Controls;
using Avalonia.Input.Platform;
using Yeetle.App.Resources;
using Yeetle.Application.Statistics;

namespace Yeetle.App.Views;

// The support question (#21). Each answer is reported by its counter name.
public partial class SupportWindow : Window
{
    // Any other way of closing the question is a nope.
    private bool _answered;

    public SupportWindow() => InitializeComponent();

    public SupportWindow(string message, Action<string> count, Action<string> openLink) : this()
    {
        MessageText.Text = message;
        LinkText.Text = YeetleLinks.Download;
        ShareButton.Click += (_, _) =>
        {
            Answer(UsageNames.SupportShare);
            (Question.IsVisible, Share.IsVisible) = (false, true);
        };
        CashButton.Click += (_, _) =>
        {
            Answer(UsageNames.SupportCash);
            openLink(YeetleLinks.Donate);
            Close();
        };
        NopeButton.Click += (_, _) => Close();
        CloseButton.Click += (_, _) => Close();
        CopyButton.Click += async (_, _) =>
        {
            if (Clipboard is not { } clipboard)
                return;
            await clipboard.SetTextAsync(YeetleLinks.Download);
            CopiedText.Text = Strings.Copied;
            count(UsageNames.SupportCopied);
        };
        Closed += (_, _) =>
        {
            if (!_answered)
                count(UsageNames.SupportNope);
        };

        void Answer(string name)
        {
            _answered = true;
            count(name);
        }
    }
}
