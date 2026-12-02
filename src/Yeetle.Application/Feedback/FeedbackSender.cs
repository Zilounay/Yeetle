using Yeetle.Application.Diagnostics;
using Yeetle.Application.Statistics;

namespace Yeetle.Application.Feedback;

public enum FeedbackKind
{
    Bug,
    Idea,
    Other,
}

public sealed record FeedbackReport(FeedbackKind Kind, string Title, string Message, string AppVersion, string WindowsVersion);

// IssueUrl: the issue made by the server. Otherwise BrowserUrl is a filled-in GitHub form for the
// user to send, and with NeedsPaste the message was too long for it.
public sealed record FeedbackResult(string? IssueUrl, string? BrowserUrl = null, bool NeedsPaste = false);

// The Report form (#119): an issue on GitHub, made by Yeetle's server, or when there is none or it
// fails, through GitHub's own form in the browser. No GitHub token is ever in the app.
public sealed class FeedbackSender(IYeetleServer server, ILog log)
{
    // Windows may refuse to open a longer link.
    private const int MaxUrlLength = 2000;
    private const string NewIssue = YeetleLinks.Issues + "/new?title=";
    private const string BodyParameter = "&body=";

    public async Task<FeedbackResult> SendAsync(FeedbackReport report)
    {
        if (server.IsSetUp)
        {
            try
            {
                return new FeedbackResult(await server.SendFeedbackAsync(report));
            }
            catch (Exception e)
            {
                log.Error("Feedback could not be sent; the browser is used instead.", e);
            }
        }
        return InBrowser(report);
    }

    public static FeedbackResult InBrowser(FeedbackReport report)
    {
        var start = NewIssue + Uri.EscapeDataString($"[{report.Kind}] {report.Title}") + BodyParameter;
        var versions = $"Yeetle {report.AppVersion}, Windows {report.WindowsVersion}";
        var whole = start + Uri.EscapeDataString($"{report.Message}\n\n---\n{versions}");
        return whole.Length <= MaxUrlLength
            ? new FeedbackResult(null, whole)
            : new FeedbackResult(null, start + Uri.EscapeDataString($"\n\n---\n{versions}"), NeedsPaste: true);
    }
}
