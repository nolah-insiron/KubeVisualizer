namespace KubeVisualizer.Api.Features;

/// <summary>
/// Optional features, read once at startup from the <c>Features</c> configuration
/// section (env vars <c>Features__*</c>). Every flag is off unless it is set to
/// <c>true</c>: a missing value, or one that is not a boolean, means off.
/// Changing a flag needs a restart.
/// </summary>
/// <param name="SecretReveal">
/// <c>Features:SecretReveal</c>: maps <c>GET /api/resources/secret/{ns}/{name}/reveal</c>,
/// the only endpoint that returns decoded Secret values. Off by default.
/// </param>
public sealed record FeatureFlags(bool SecretReveal)
{
    public static FeatureFlags FromConfiguration(IConfiguration configuration) =>
        new(SecretReveal: IsEnabled(configuration["Features:SecretReveal"]));

    private static bool IsEnabled(string? value) => bool.TryParse(value?.Trim(), out var enabled) && enabled;
}
