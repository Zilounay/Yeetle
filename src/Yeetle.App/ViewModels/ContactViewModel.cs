using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Shell;
using Yeetle.Application.Statistics;

namespace Yeetle.App.ViewModels;

public sealed record ContactRow(string Label, string Text, string Link);

// Settings › Contact (#119): how to reach ZiL, a line about supporting Yeetle, and Share the app.
public sealed partial class ContactViewModel(IShell shell, UsageStatistics statistics, IClipboardText clipboard) : ViewModelBase
{
    // Long enough to read the toast twice.
    private static readonly TimeSpan ToastTime = TimeSpan.FromSeconds(5);

    // Each Share click restarts the toast's time; an older timer then leaves it alone.
    private int _shares;

    [ObservableProperty]
    private bool _isShareToastVisible;

    public IReadOnlyList<ContactRow> Rows =>
    [
        new(Strings.ContactEmail, YeetleLinks.Email, YeetleLinks.MailTo),
        new(Strings.ContactTwitter, YeetleLinks.TwitterName, YeetleLinks.Twitter),
        new(Strings.ContactGitHub, Short(YeetleLinks.Repository), YeetleLinks.Repository),
        new(Strings.ContactIssues, Short(YeetleLinks.Issues), YeetleLinks.Issues),
        new(Strings.ContactReleases, Short(YeetleLinks.Releases), YeetleLinks.Releases),
        new(Strings.ContactPayPal, YeetleLinks.PayPal, YeetleLinks.Donate),
    ];

    public string SupportText => string.Format(Strings.ContactSupport, YeetleLinks.HoursSpent);

    public void Relocalize() => OnPropertyChanged(string.Empty);

    [RelayCommand]
    private void Open(string link) => shell.OpenLink(link);

    [RelayCommand]
    private void Support()
    {
        statistics.Count(UsageNames.SupportContact);
        shell.OpenLink(YeetleLinks.Donate);
    }

    // Copies the project's page, the one place that explains Yeetle and links the download.
    [RelayCommand]
    private async Task Share()
    {
        await clipboard.SetAsync(YeetleLinks.Repository);
        statistics.Count(UsageNames.ShareContact);
        var share = ++_shares;
        IsShareToastVisible = true;
        await Task.Delay(ToastTime);
        if (share == _shares)
            IsShareToastVisible = false;
    }

    private static string Short(string url) => url.Replace("https://", string.Empty);
}
