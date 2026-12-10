using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace LoadDotNet.Samples;

/// <summary>
/// Two kinds of users at once, as on a real shop: three browse for each one who buys. Browsers open the home page,
/// read for a while and search; buyers sign in and fetch their order. Start samples/SampleApi first.
/// </summary>
/// <remarks>
/// Visits arrive at 20 a second. The summary shows the mix as one row, timed per visit with the reading time in it;
/// the steps table after the summary times "home", "search", "sign in" and "order" on their own. The service turns
/// away one order in 200 with 503, which the 2 % error allowance absorbs.
/// </remarks>
[LoadMix(TargetRps = 20, Workers = 64, RampUpSeconds = 2, DurationSeconds = 10, MaxErrorRatio = 0.02, MaxP99Milliseconds = 1_000)]
public class ShopVisitors
{
    private static readonly Uri Service = new("http://localhost:5080");
    private readonly WorkerLocal<HttpClient> _client = new();

    [WorkerSetup]
    public void CreateClient() => _client.Value = new HttpClient { BaseAddress = Service }; // disposed by LoadDotNet

    [User(Share = 3)]
    public async Task Browses()
    {
        await Load.Step("home", () => Get("/ping"));
        await Load.Pause(0.2, 0.5);
        await Load.Step("search", () => Get("/work?ms=20"));
    }

    [User(Share = 1)]
    public async Task Buys()
    {
        var token = await Load.Step("sign in", SignIn);
        if (token is null) return;
        await Load.Step("order", () => Get("/orders/42", token));
    }

    private async Task<string?> SignIn()
    {
        var user = string.Create(CultureInfo.InvariantCulture, $"user-{Guid.NewGuid():N}");
        using var response = await _client.Value.PostAsJsonAsync(new Uri("/login", UriKind.Relative), new Login(user));
        if (Failed(response)) return null;
        return await response.Content.ReadAsStringAsync();
    }

    private async Task Get(string path, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.Value.SendAsync(request);
        Failed(response);
    }

    /// <summary>Fails the visit, and the step it is in, for an error answer.</summary>
    private static bool Failed(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return false;
        Load.Fail(string.Create(CultureInfo.InvariantCulture, $"HTTP {(int)response.StatusCode}"));
        return true;
    }

    private sealed record Login(string User);
}
