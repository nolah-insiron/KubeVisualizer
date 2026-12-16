using System.Collections.Concurrent;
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
/// Readiness: unhealthy until the first graph is built (the UI would show an empty or
/// partial cluster) and while any kind's informer has been failing for longer than
/// <c>Health:WatchFailureThreshold</c> (default 2 minutes; the graph is going stale).
/// Short blips stay ready - the informer relists by itself.
/// </summary>
public class ClusterSyncHealthCheck(ClusterSyncStatus status, IConfiguration configuration) : IHealthCheck
{
    private static readonly TimeSpan DefaultThreshold = TimeSpan.FromMinutes(2);

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!status.InitialGraphBuilt)
            return Task.FromResult(HealthCheckResult.Unhealthy("Initial cluster state is not loaded yet"));

        var threshold = configuration.GetValue<TimeSpan?>("Health:WatchFailureThreshold") ?? DefaultThreshold;
        var failing = status.KindsFailingLongerThan(threshold);
        return Task.FromResult(failing.Count == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"Watches failing for over {threshold}: {string.Join(", ", failing)}"));
    }
}
