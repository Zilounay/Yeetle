using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Diagnostics;
using Yeetle.Application.Feedback;
using Yeetle.Application.Shell;
using Yeetle.Application.Statistics;

namespace Yeetle.App.ViewModels;

// Settings › Report / Feedback (#119): a small form that becomes an issue on GitHub.
public sealed partial class ReportViewModel(FeedbackSender sender, IShell shell, UsageStatistics statistics, IClipboardText clipboard,
    DiagnosticsText diagnostics) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBug), nameof(IsIdea), nameof(IsOther))]
    private FeedbackKind _kind = FeedbackKind.Bug;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _message = string.Empty;

    [ObservableProperty]
    private string _outcome = string.Empty;

    // The issue made, to follow it; null when the browser took over.
    [ObservableProperty]
    private string? _issueUrl;

    public bool IsBug => Kind == FeedbackKind.Bug;
    public bool IsIdea => Kind == FeedbackKind.Idea;
    public bool IsOther => Kind == FeedbackKind.Other;

    [RelayCommand]
    private void UseKind(FeedbackKind kind) => Kind = kind;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        Outcome = string.Empty;
        IssueUrl = null;
        var report = new FeedbackReport(Kind, Title.Trim(), Message.Trim(),
            Version, Environment.OSVersion.Version.ToString());
        var result = await Task.Run(() => sender.SendAsync(report));
        if (result.IssueUrl is { } url)
        {
            statistics.Count(UsageNames.FeedbackSent);
            (IssueUrl, Outcome) = (url, Strings.ReportSent);
            Title = Message = string.Empty;
            return;
        }
        // The text stays in the form: only the browser knows whether it was sent.
        statistics.Count(UsageNames.FeedbackBrowser);
        if (result.NeedsPaste)
            await clipboard.SetAsync(report.Message);
        shell.OpenLink(result.BrowserUrl!);
        Outcome = result.NeedsPaste ? Strings.ReportInBrowser + " " + Strings.ReportPaste : Strings.ReportInBrowser;
    }

    private bool CanSend() => !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Message);

    // Version, Windows, the log file and its last lines, to paste anywhere (#119). Only copied.
    [RelayCommand]
    private async Task CopyDiagnosticsAsync()
    {
        var text = await Task.Run(() => diagnostics.Build(Version, Environment.OSVersion.Version.ToString()));
        await clipboard.SetAsync(text);
        (IssueUrl, Outcome) = (null, Strings.DiagnosticsCopied);
    }

    private static string Version => typeof(ReportViewModel).Assembly.GetName().Version?.ToString(3) ?? string.Empty;

    [RelayCommand]
    private void OpenIssue()
    {
        if (IssueUrl is { } url)
            shell.OpenLink(url);
    }
}
