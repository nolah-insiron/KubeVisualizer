using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace KubeVisualizer.Api.Kubernetes;

/// <summary>
/// How in sync the snapshot is with the cluster: whether the first graph has been built,
/// and since when each resource kind's informer has been failing. Written by
/// ClusterWatchService, read by the readiness check.
/// </summary>
public class ClusterSyncStatus
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failingSince = new();

    public bool InitialGraphBuilt { get; private set; }

    public void MarkInitialGraphBuilt() => InitialGraphBuilt = true;

    /// <summary>A successful list, watch event or normal watch end.</summary>
    public void MarkHealthy(string kind) => _failingSince.TryRemove(kind, out _);

    /// <summary>Keeps the time of the first failure, so a kind that keeps failing ages.</summary>
    public void MarkFailing(string kind) => _failingSince.TryAdd(kind, DateTimeOffset.UtcNow);

    public IReadOnlyList<string> KindsFailingLongerThan(TimeSpan threshold)
    {
        var cutoff = DateTimeOffset.UtcNow - threshold;
        return _failingSince.Where(kv => kv.Value <= cutoff).Select(kv => kv.Key).Order().ToList();
    }
}

/// <summary>
/// <c>Health:WatchFailureThreshold</c> (env var <c>Health__WatchFailureThreshold</c>), read
/// and checked once at startup. Only <c>[d.]hh:mm:ss</c> is accepted: plain <c>TimeSpan</c>
/// parsing reads <c>120</c> as 120 days and rejects <c>5m</c> only when a probe runs, which
/// would either switch the check off unnoticed or keep the pod unready for good.
/// </summary>
public sealed record HealthSettings(TimeSpan WatchFailureThreshold)
{
    public const string WatchFailureThresholdKey = "Health:WatchFailureThreshold";
    public static readonly TimeSpan DefaultWatchFailureThreshold = TimeSpan.FromMinutes(2);

    /// <exception cref="InvalidOperationException">The value is set but not a positive <c>hh:mm:ss</c> duration.</exception>
    public static HealthSettings FromConfiguration(IConfiguration configuration)
    {
        var value = configuration[WatchFailureThresholdKey]?.Trim();
        if (string.IsNullOrEmpty(value)) return new(DefaultWatchFailureThreshold);

        if (value.Contains(':')
            && TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var threshold)
            && threshold > TimeSpan.Zero)
            return new(threshold);

        throw new InvalidOperationException(
            $"{WatchFailureThresholdKey} must be a positive duration written as hh:mm:ss, e.g. 00:05:00 for five minutes; got '{value}'.");
    }
}

/// <summary>
/// Readiness: unhealthy until the first graph is built (the UI would show an empty or
/// partial cluster) and while any kind's informer has been failing for longer than
/// <see cref="HealthSettings.WatchFailureThreshold"/> (default 2 minutes; the graph is
/// going stale). Short blips stay ready - the informer relists by itself.
/// </summary>
public class ClusterSyncHealthCheck(ClusterSyncStatus status, HealthSettings settings) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!status.InitialGraphBuilt)
            return Task.FromResult(HealthCheckResult.Unhealthy("Initial cluster state is not loaded yet"));

        var threshold = settings.WatchFailureThreshold;
        var failing = status.KindsFailingLongerThan(threshold);
        return Task.FromResult(failing.Count == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"Watches failing for over {threshold}: {string.Join(", ", failing)}"));
    }
}
