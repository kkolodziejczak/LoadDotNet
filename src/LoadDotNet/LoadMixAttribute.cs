namespace LoadDotNet;

/// <summary>
/// Runs the class's <see cref="UserAttribute"/> methods together under load, as one BenchmarkDotNet case: each call of
/// a worker is one visit of a user type picked by its share. The summary shows the mix as one row, "Mix", timed per
/// visit, pauses included; a steps table after the summary, also written as a CSV file, shows each user type's visits
/// and each step (see <see cref="Load.Step(string, Func{Task})"/>).
/// </summary>
/// <remarks>
/// <para>
/// The settings are those of <see cref="LoadTestAttribute"/>, and mean the same with a visit for a call: the closed
/// model keeps <see cref="LoadProfileAttribute.Workers"/> users visiting back to back, the open model starts
/// <see cref="LoadProfileAttribute.TargetRps"/> visits per second. Give the open model enough workers for the visits
/// in flight, pauses included. Repeat the attribute for several profiles.
/// </para>
/// <para>
/// Filter the mix by its class (<c>--filter *ShopVisitors*</c>): its case is named after the first [User] method, not
/// after "Mix". Other [Benchmark] methods of the class do not run in the mix; they run only under the class's other
/// jobs, such as [SimpleJob]. A class with no [User] method has its first [Benchmark] method's case under the mix job,
/// which fails with the reason.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [LoadMix(TargetRps = 50, Workers = 400, RampUpSeconds = 10, DurationSeconds = 60, MaxP99Milliseconds = 2_000)]
/// public class ShopVisitors
/// {
///     [User(Share = 3)]
///     public async Task ReadsThenComesBack()
///     {
///         await Load.Step("page", () =&gt; client.GetAsync("/page/1"));
///         await Load.Pause(seconds: 1, to: 5);
///         await Load.Step("page", () =&gt; client.GetAsync("/page/2"));
///     }
///
///     [User(Share = 1)]
///     public async Task Searches()
///     {
///         await Load.Step("search", () =&gt; client.GetAsync("/search?q=shoes"));
///         await Load.Step("page", () =&gt; client.GetAsync("/page/7"));
///     }
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class LoadMixAttribute : LoadProfileAttribute
{
    private protected override bool IsMix => true;
}
