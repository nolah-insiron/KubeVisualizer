using System.Collections.Concurrent;
using System.Net;
using k8s;
using k8s.Autorest;
using k8s.Models;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Hubs;
using KubeVisualizer.Api.Kubernetes;
using KubeVisualizer.Api.Kubernetes.CustomResources;
using KubeVisualizer.Api.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace KubeVisualizer.Api.Tests;

/// <summary>
/// Covers one debounced tick (<see cref="ClusterWatchService.RebuildAndBroadcastAsync"/>)
/// and how an informer treats a kind the cluster does not serve, with hand-written list
/// and watch calls. The real list/watch calls need a live API server and are not tested here.
/// </summary>
public class ClusterWatchServiceTests
{
    private readonly ClusterSnapshot _snapshot = K8s.Snapshot(K8s.Pod("web-1"));
    private readonly GraphCache _cache = new();
    private readonly RecordingHub _hub = new();
    private readonly RecordingLogger _logger = new();
    private readonly ClusterSyncStatus _syncStatus = new();
    private readonly ClusterWatchService _service;

    public ClusterWatchServiceTests() =>
        // The tick never talks to the API server, so it needs no Kubernetes client.
        _service = new ClusterWatchService(null!, _snapshot, _cache, _hub, _syncStatus, _logger);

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

    // ---- Initial graph ----

    /// <summary>
    /// #51: a browser that connected while the backend was still starting got the empty
    /// graph, and the initial one was never sent - the first tick diffs against it, so
    /// only later changes ever reached that browser.
    /// </summary>
    [Fact]
    public async Task Initial_graph_is_sent_to_connected_clients_as_a_snapshot()
    {
        await _service.PublishInitialGraphAsync(TestContext.Current.CancellationToken);

        Assert.True(_syncStatus.InitialGraphBuilt);
        var sent = Assert.Single(_hub.Sent);
        Assert.Equal("GraphSnapshot", sent.Method);
        var graph = Assert.IsType<KubeGraph>(Assert.Single(sent.Args));
        Assert.Same(_cache.Current, graph);
        Assert.Equal(["pod/shop/web-1"], graph.Nodes.Select(n => n.Id));
    }

    /// <summary>The snapshot is the only way the initial graph reaches a client: the first tick has nothing to add.</summary>
    [Fact]
    public async Task First_tick_after_the_initial_graph_broadcasts_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await _service.PublishInitialGraphAsync(ct);
        _hub.Sent.Clear();

        await _service.RebuildAndBroadcastAsync(ct);

        Assert.Empty(_hub.Sent);
    }

    /// <summary>Clients can still recover by reconnecting, so a failed send must not stop the service.</summary>
    [Fact]
    public async Task Failed_initial_broadcast_is_logged_and_the_graph_is_still_cached()
    {
        _hub.FailWith = new IOException("transport down");

        await _service.PublishInitialGraphAsync(TestContext.Current.CancellationToken); // must not throw

        Assert.True(_syncStatus.InitialGraphBuilt);
        Assert.Equal(["pod/shop/web-1"], _cache.Current.Nodes.Select(n => n.Id));
        var warning = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.IsType<IOException>(warning.Exception);
    }

    [Fact]
    public async Task Cancellation_on_shutdown_still_ends_the_initial_broadcast()
    {
        using var shutdown = new CancellationTokenSource();
        await shutdown.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.PublishInitialGraphAsync(shutdown.Token));
        Assert.DoesNotContain(_logger.Entries, e => e.Level == LogLevel.Warning);
    }

    // ---- Optional kinds (CRDs) ----

    /// <summary>
    /// #9: on a cluster without Traefik or Gateway API the CRD kinds must simply be absent -
    /// not hold up the first graph, not fail readiness, not fill the log with warnings.
    /// </summary>
    [Fact]
    public async Task Optional_kind_that_is_not_installed_counts_as_synced_and_healthy()
    {
        var ct = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var store = new ConcurrentDictionary<string, IngressRoute>();

        var (run, firstSync) = _service.Informer(
            "IngressRoute", store, _ => Fails<IngressRoute>(HttpStatusCode.NotFound), NeverWatched<IngressRoute>, stop.Token, optional: true);

        await firstSync.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Empty(store);
        Assert.Empty(_syncStatus.KindsFailingLongerThan(TimeSpan.Zero));
        Assert.DoesNotContain(_logger.Entries, e => e.Level >= LogLevel.Warning);

        // It now only waits to look again, and shutdown ends that at once.
        await stop.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5), ct);
    }

    /// <summary>The CRD is there but the ClusterRole predates it: still no reason to block everything else, but worth a warning.</summary>
    [Fact]
    public async Task Optional_kind_that_may_not_be_listed_is_left_out_with_a_warning()
    {
        var ct = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var store = new ConcurrentDictionary<string, IngressRoute>();

        var (_, firstSync) = _service.Informer(
            "IngressRoute", store, _ => Fails<IngressRoute>(HttpStatusCode.Forbidden), NeverWatched<IngressRoute>, stop.Token, optional: true);

        await firstSync.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Empty(_syncStatus.KindsFailingLongerThan(TimeSpan.Zero));
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning);
        await stop.CancelAsync();
    }

    /// <summary>The same answers from a kind every cluster has are real failures: it must not be shown as an empty kind.</summary>
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Required_kind_that_cannot_be_listed_stays_unsynced_and_failing(HttpStatusCode status)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var (_, firstSync) = _service.Informer(
            "Pod", new ConcurrentDictionary<string, V1Pod>(), _ => Fails<V1Pod>(status), NeverWatched<V1Pod>, stop.Token);

        await Eventually(() => _syncStatus.KindsFailingLongerThan(TimeSpan.Zero).Contains("Pod"), ct);
        Assert.False(firstSync.IsCompleted);
        await stop.CancelAsync();
    }

    /// <summary>A CRD removed from a running cluster takes its objects with it; they must not linger in the graph.</summary>
    [Fact]
    public async Task Optional_kind_that_disappears_while_watched_is_emptied()
    {
        var ct = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var store = new ConcurrentDictionary<string, IngressRoute>();
        var route = K8s.IngressRoute("web");
        var objectsWhenWatchStarted = -1;

        var (_, firstSync) = _service.Informer(
            "IngressRoute",
            store,
            _ => Task.FromResult(new CustomResourceList<IngressRoute> { Metadata = new V1ListMeta { ResourceVersion = "1" }, Items = [route] }),
            (_, _, _) =>
            {
                objectsWhenWatchStarted = store.Count;
                return FailingWatch<IngressRoute>(ApiError(HttpStatusCode.NotFound));
            },
            stop.Token,
            optional: true);

        await firstSync.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await Eventually(() => objectsWhenWatchStarted >= 0 && store.IsEmpty, ct);
        Assert.Equal(1, objectsWhenWatchStarted);
        Assert.Empty(_syncStatus.KindsFailingLongerThan(TimeSpan.Zero));
        await stop.CancelAsync();
    }

    private static Task<CustomResourceList<TItem>> Fails<TItem>(HttpStatusCode status) =>
        Task.FromException<CustomResourceList<TItem>>(ApiError(status));

    /// <summary>What the Kubernetes client throws for a non-success answer from the API server.</summary>
    private static HttpOperationException ApiError(HttpStatusCode status) =>
        new($"Operation returned an invalid status code '{status}'")
        {
            Response = new HttpResponseMessageWrapper(new HttpResponseMessage(status), ""),
        };

    private static IAsyncEnumerable<(WatchEventType, TItem)> NeverWatched<TItem>(string resourceVersion, Action<Exception> onError, CancellationToken ct) =>
        throw new InvalidOperationException("A kind that could not be listed must not be watched.");

    private static async IAsyncEnumerable<(WatchEventType, TItem)> FailingWatch<TItem>(Exception error)
    {
        await Task.Yield();
        if (error is not null) throw error;
        yield break;
    }

    private static async Task Eventually(Func<bool> condition, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Condition was not met within 5 seconds.");
            await Task.Delay(10, ct);
        }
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

        /// <summary>When set, every send throws it (a failing transport).</summary>
        public Exception? FailWith { get; set; }

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FailWith is not null) throw FailWith;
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
