using LoadDotNet.Core.Recording;
using NetArchTest.Rules;

namespace LoadDotNet.Core.Tests;

public class FeatureBoundaryTests
{
    [Theory]
    [InlineData("Workloads", new[] { "Recording", "Running", "Reporting", "Thresholds", "Workers" })]
    [InlineData("Recording", new[] { "Workloads", "Running", "Reporting", "Thresholds", "Workers" })]
    [InlineData("Workers", new[] { "Running", "Reporting", "Thresholds" })]
    [InlineData("Running", new[] { "Reporting", "Thresholds" })]
    [InlineData("Reporting", new[] { "Thresholds" })]
    [InlineData("Thresholds", new[] { "Reporting" })]
    public void A_feature_does_not_reach_into_features_built_on_it(string feature, string[] forbidden)
    {
        var types = Types.InAssembly(typeof(LatencyHistogram).Assembly)
            .That().ResideInNamespaceMatching($@"^LoadDotNet\.Core\.{feature}(\.|$)");
        Assert.NotEmpty(types.GetTypes()); // a rule about no types would pass vacuously

        var result = types
            .ShouldNot().HaveDependencyOnAny(forbidden.Select(name => $"LoadDotNet.Core.{name}").ToArray())
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }
}
