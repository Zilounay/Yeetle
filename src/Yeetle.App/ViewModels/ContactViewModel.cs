using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.Application.Shell;
using Yeetle.Application.Statistics;

namespace Yeetle.App.ViewModels;

public sealed record ContactRow(string Label, string Text, string Link);

// Settings › Contact (#119): how to reach ZiL, and a line about supporting Yeetle.
public sealed partial class ContactViewModel(IShell shell, UsageStatistics statistics) : ViewModelBase
{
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

    private static string Short(string url) => url.Replace("https://", string.Empty);
}
