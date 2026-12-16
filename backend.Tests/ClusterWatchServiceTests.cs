using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Hubs;
using KubeVisualizer.Api.Kubernetes;
using KubeVisualizer.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace KubeVisualizer.Api.Tests;

/// <summary>
/// Covers one debounced tick (<see cref="ClusterWatchService.RebuildAndBroadcastAsync"/>);
/// the informers need a live API server and are not tested here.
/// </summary>
public class ClusterWatchServiceTests
{
    private readonly ClusterSnapshot _snapshot = K8s.Snapshot(K8s.Pod("web-1"));
    private readonly GraphCache _cache = new();
    private readonly RecordingHub _hub = new();
    private readonly RecordingLogger _logger = new();
    private readonly ClusterWatchService _service;

    public ClusterWatchServiceTests() =>
        // The tick never talks to the API server, so it needs no Kubernetes client.
        _service = new ClusterWatchService(null!, _snapshot, _cache, _hub, new ClusterSyncStatus(), _logger);

    [Fact]
    public async Task Tick_caches_the_new_graph_and_broadcasts_the_delta()
    {
        await _service.RebuildAndBroadcastAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["pod/shop/web-1"], _cache.Current.Nodes.Select(n => n.Id));
        var sent = Assert.Single(_hub.Sent);
        Assert.Equal("NodesUpserted", sent.Method);
        Assert.Equal(["pod/shop/web-1"], NodeIds(sent));
    }

    [Fact]
    public async Task Tick_without_changes_broadcasts_nothing()
    {
        await _service.RebuildAndBroadcastAsync(TestContext.Current.CancellationToken);
        _hub.Sent.Clear();

        await _service.RebuildAndBroadcastAsync(TestContext.Current.CancellationToken);

        Assert.Empty(_hub.Sent);
    }

    /// <summary>
    /// Regression for #32: an exception escaping one tick ended the broadcast loop, and
    /// with it all live updates, until the backend restarted - silently.
    /// </summary>
    [Fact]
    public async Task Failed_rebuild_is_logged_and_the_next_change_is_still_broadcast()
    {
        var ct = TestContext.Current.CancellationToken;
        await _service.RebuildAndBroadcastAsync(ct);
        var lastGoodGraph = _cache.Current;
        _hub.Sent.Clear();

        // Any exception will do: GraphBuilder throws on a pod without a spec.
        var broken = K8s.Pod("broken");
        broken.Spec = null!;
        _snapshot.Pods[broken.Metadata.Uid] = broken;

        await _service.RebuildAndBroadcastAsync(ct); // must not throw

        Assert.Same(lastGoodGraph, _cache.Current);
        Assert.Empty(_hub.Sent);
        var error = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error);
        Assert.IsType<NullReferenceException>(error.Exception);

        // The next cluster change: the broken pod is gone, another one arrived.
        _snapshot.Pods.TryRemove(broken.Metadata.Uid, out _);
        var added = K8s.Pod("web-2");
        _snapshot.Pods[added.Metadata.Uid] = added;

        await _service.RebuildAndBroadcastAsync(ct);

        Assert.Equal(["pod/shop/web-1", "pod/shop/web-2"], _cache.Current.Nodes.Select(n => n.Id).Order(StringComparer.Ordinal));
        var sent = Assert.Single(_hub.Sent);
        Assert.Equal("NodesUpserted", sent.Method);
        Assert.Equal(["pod/shop/web-2"], NodeIds(sent));
    }

    /// <summary>Swallowing errors must not swallow shutdown: the loop has to stop when the host does.</summary>
    [Fact]
    public async Task Cancellation_on_shutdown_still_ends_the_tick()
    {
        using var shutdown = new CancellationTokenSource();
        await shutdown.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.RebuildAndBroadcastAsync(shutdown.Token));
        Assert.DoesNotContain(_logger.Entries, e => e.Level == LogLevel.Error);
    }

    private static IEnumerable<string> NodeIds((string Method, object?[] Args) sent) =>
        Assert.IsAssignableFrom<IEnumerable<KubeNode>>(sent.Args[0]).Select(n => n.Id);

    /// <summary>Records what is sent to all clients; the tick uses nothing else of the hub.</summary>
    private sealed class RecordingHub : IHubContext<ClusterHub>, IHubClients, IClientProxy
    {
        public List<(string Method, object?[] Args)> Sent { get; } = [];

        // Explicit: IHubClients has Clients(...)/Groups(...) methods with the same names.
        IHubClients IHubContext<ClusterHub>.Clients => this;
        IGroupManager IHubContext<ClusterHub>.Groups => throw new NotSupportedException();

        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Client(string connectionId) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
        public IClientProxy Group(string groupName) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
        public IClientProxy User(string userId) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Sent.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger : ILogger<ClusterWatchService>
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, exception));
    }
}
