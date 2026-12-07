using System.Globalization;
using System.Net.Http.Json;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Samples;

/// <summary>
/// Users who each sign in once and then read their orders, as on a real service: every worker has its own client and
/// token, kept from the warmup into the measured window. Start samples/SampleApi first.
/// </summary>
/// <remarks>
/// The service turns away one request in 200 with 503, so about 0.5 % of the calls fail. They are reported with
/// <see cref="Load.Fail(string)"/>, so the summary's Top error column shows "… × HTTP 503", and the case passes because
/// the profile allows up to 1 % errors.
/// </remarks>
[LoadTest(Workers = 32, DurationSeconds = 10, MaxErrorRatio = 0.01, MaxP99Milliseconds = 50)]
public class SignedInUsers
{
    private static readonly Uri Service = new("http://localhost:5080");
    private readonly WorkerLocal<HttpClient> _client = new();

    /// <summary>Runs once for each worker, before the warmup and outside the measured window: signing in is not timed.</summary>
    [WorkerSetup]
    public async Task SignIn()
    {
        var client = new HttpClient { BaseAddress = Service };
        _client.Value = client; // disposed by LoadDotNet when the case ends
        var user = string.Create(CultureInfo.InvariantCulture, $"user-{Guid.NewGuid():N}");
        using var response = await client.PostAsJsonAsync(new Uri("/login", UriKind.Relative), new Login(user));
        if (!response.IsSuccessStatusCode)
        {
            Load.Fail(string.Create(CultureInfo.InvariantCulture, $"Sign-in: HTTP {(int)response.StatusCode}"));
            return;
        }
        client.DefaultRequestHeaders.Authorization = new("Bearer", await response.Content.ReadAsStringAsync());
    }

    [Benchmark]
    public async Task GetOrder()
    {
        using var response = await _client.Value.GetAsync(new Uri("/orders/42", UriKind.Relative));
        if (!response.IsSuccessStatusCode)
        {
            Load.Fail(string.Create(CultureInfo.InvariantCulture, $"HTTP {(int)response.StatusCode}"));
            return;
        }
        var order = await response.Content.ReadFromJsonAsync<Order>();
        if (order?.Id != 42) Load.Fail("The service answered with another order.");
    }

    private sealed record Login(string User);

    private sealed record Order(int Id, string Name, decimal Total);
}
