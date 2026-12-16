using KubeVisualizer.Api.Kubernetes;
using Microsoft.Extensions.Configuration;

namespace KubeVisualizer.Api.Tests;

/// <summary>
/// #54: <c>Health:WatchFailureThreshold</c> went through plain <c>TimeSpan</c> parsing on
/// every probe - <c>120</c> meant 120 days, <c>5m</c> threw on each readiness check.
/// </summary>
public class HealthSettingsTests
{
    [Theory]
    [InlineData(null, "00:02:00")]
    [InlineData("", "00:02:00")]
    [InlineData("00:05:00", "00:05:00")]
    [InlineData(" 00:00:30 ", "00:00:30")]
    [InlineData("1.00:00:00", "1.00:00:00")]
    public void Valid_threshold_is_read(string? value, string expected)
    {
        Assert.Equal(TimeSpan.Parse(expected), Read(value).WatchFailureThreshold);
    }

    [Theory]
    [InlineData("5m")]
    [InlineData("120")]
    [InlineData("00:00:00")]
    [InlineData("-00:01:00")]
    [InlineData("soon")]
    public void Invalid_threshold_fails_with_the_key_and_the_expected_format(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Read(value));

        Assert.Contains("Health:WatchFailureThreshold", error.Message);
        Assert.Contains("00:05:00", error.Message);
        Assert.Contains($"'{value}'", error.Message);
    }

    private static HealthSettings Read(string? value)
    {
        var settings = new Dictionary<string, string?>();
        if (value is not null) settings["Health:WatchFailureThreshold"] = value;
        return HealthSettings.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
    }
}
