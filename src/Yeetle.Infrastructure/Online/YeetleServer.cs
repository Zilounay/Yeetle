using System.Net.Http.Json;
using Yeetle.Application.Feedback;
using Yeetle.Application.Statistics;

namespace Yeetle.Infrastructure.Online;

// Yeetle's own small server (server/README.md). Without an address here, nothing is sent
// anywhere.
public sealed class YeetleServer : IYeetleServer, IDisposable
{
    // ZiL's Cloudflare Worker, without a slash at the end (server/README.md).
    private const string Address = "https://yeetle.gsand-be.workers.dev";

    // For testing: another server for this run.
    private const string AddressVariable = "YEETLE_SERVER";

    private const string UsagePath = "/usage";
    private const string FeedbackPath = "/feedback";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _address = Environment.GetEnvironmentVariable(AddressVariable) is { Length: > 0 } test ? test : Address;
    private readonly HttpClient _http = new() { Timeout = Timeout };

    public bool IsSetUp => _address.Length > 0;

    public async Task SendUsageAsync(UsageUpload upload, CancellationToken cancellation = default)
    {
        using var response = await _http.PostAsJsonAsync(_address + UsagePath, upload, cancellation);
        response.EnsureSuccessStatusCode();
    }

    public async Task<string> SendFeedbackAsync(FeedbackReport report, CancellationToken cancellation = default)
    {
        using var response = await _http.PostAsJsonAsync(_address + FeedbackPath, new
        {
            Kind = report.Kind.ToString().ToLowerInvariant(), report.Title, report.Message, report.AppVersion, report.WindowsVersion,
        }, cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreatedIssue>(cancellation))?.Url
               ?? throw new HttpRequestException("The server did not say where the issue is.");
    }

    private sealed record CreatedIssue(string Url);

    public void Dispose() => _http.Dispose();
}
