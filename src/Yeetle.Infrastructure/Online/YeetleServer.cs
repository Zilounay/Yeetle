using System.Net.Http.Json;
using Yeetle.Application.Statistics;

namespace Yeetle.Infrastructure.Online;

// Yeetle's own small server (server/README.md). Until it is deployed and its address is set here,
// nothing is sent anywhere.
public sealed class YeetleServer : IYeetleServer, IDisposable
{
    // Set once ZiL has deployed the server, e.g. "https://yeetle.example.workers.dev".
    private const string Address = "";

    // For testing: another server for this run.
    private const string AddressVariable = "YEETLE_SERVER";

    private const string UsagePath = "/usage";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _address = Environment.GetEnvironmentVariable(AddressVariable) is { Length: > 0 } test ? test : Address;
    private readonly HttpClient _http = new() { Timeout = Timeout };

    public bool IsSetUp => _address.Length > 0;

    public async Task SendUsageAsync(UsageUpload upload, CancellationToken cancellation = default)
    {
        using var response = await _http.PostAsJsonAsync(_address + UsagePath, upload, cancellation);
        response.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http.Dispose();
}
