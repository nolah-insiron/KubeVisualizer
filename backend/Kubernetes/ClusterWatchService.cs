using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using k8s;
using k8s.Autorest;
using k8s.Models;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Hubs;
using KubeVisualizer.Api.Kubernetes.CustomResources;
using Microsoft.AspNetCore.SignalR;

namespace KubeVisualizer.Api.Kubernetes;

/// <summary>
/// Owns the cluster snapshot's lifecycle: runs one minimal informer per watched resource
/// kind (list, then watch from the list's resourceVersion, relist when that history is
/// gone), and coalesces rapid changes into a single debounced graph rebuild + SignalR
/// broadcast rather than reacting to every event.
/// </summary>
public class ClusterWatchService(
    IKubernetes client,
    ClusterSnapshot snapshot,
    GraphCache graphCache,
    IHubContext<ClusterHub> hub,
    ClusterSyncStatus syncStatus,
    ILogger<ClusterWatchService> logger)
    : BackgroundService
{
    private static readonly TimeSpan MinBackoff = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>How often an optional kind the cluster does not serve is looked for again.</summary>
    private static readonly TimeSpan UnservedKindPollInterval = TimeSpan.FromMinutes(1);

    private readonly Channel<bool> _changeSignal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Starts one kind's watch from <c>resourceVersion</c>, reporting Status errors (e.g. 410 Gone) to <c>onError</c>.</summary>
    internal delegate IAsyncEnumerable<(WatchEventType, TItem)> WatchFrom<TItem>(
        string resourceVersion, Action<Exception> onError, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Loading initial cluster state...");

        var informers = new List<(Task Run, Task FirstSync)>
        {
            Informer("Namespace", snapshot.Namespaces,
                ct => client.CoreV1.ListNamespaceAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListNamespaceAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("Node", snapshot.Nodes,
                ct => client.CoreV1.ListNodeAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListNodeAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("Deployment", snapshot.Deployments,
                ct => client.AppsV1.ListDeploymentForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.AppsV1.WatchListDeploymentForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("ReplicaSet", snapshot.ReplicaSets,
                ct => client.AppsV1.ListReplicaSetForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.AppsV1.WatchListReplicaSetForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("StatefulSet", snapshot.StatefulSets,
                ct => client.AppsV1.ListStatefulSetForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.AppsV1.WatchListStatefulSetForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("DaemonSet", snapshot.DaemonSets,
                ct => client.AppsV1.ListDaemonSetForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.AppsV1.WatchListDaemonSetForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("CronJob", snapshot.CronJobs,
                ct => client.BatchV1.ListCronJobForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.BatchV1.WatchListCronJobForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("Job", snapshot.Jobs,
                ct => client.BatchV1.ListJobForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.BatchV1.WatchListJobForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("Pod", snapshot.Pods,
                ct => client.CoreV1.ListPodForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListPodForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("Service", snapshot.Services,
                ct => client.CoreV1.ListServiceForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListServiceForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("Ingress", snapshot.Ingresses,
                ct => client.NetworkingV1.ListIngressForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.NetworkingV1.WatchListIngressForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            CustomResourceInformer("IngressRoute", snapshot.IngressRoutes,
                IngressRoute.Group, IngressRoute.Version, IngressRoute.Plural, stoppingToken),
            CustomResourceInformer("Gateway", snapshot.Gateways,
                Gateway.Group, Gateway.Version, Gateway.Plural, stoppingToken),
            CustomResourceInformer("HTTPRoute", snapshot.HttpRoutes,
                HttpRoute.Group, HttpRoute.Version, HttpRoute.Plural, stoppingToken),
            Informer("ConfigMap", snapshot.ConfigMaps,
                ct => client.CoreV1.ListConfigMapForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListConfigMapForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("Secret", snapshot.Secrets,
                ct => client.CoreV1.ListSecretForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListSecretForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("PersistentVolumeClaim", snapshot.PersistentVolumeClaims,
                ct => client.CoreV1.ListPersistentVolumeClaimForAllNamespacesAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListPersistentVolumeClaimForAllNamespacesAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("PersistentVolume", snapshot.PersistentVolumes,
                ct => client.CoreV1.ListPersistentVolumeAsync(cancellationToken: ct),
                (rv, onError, ct) => client.CoreV1.WatchListPersistentVolumeAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
            Informer("StorageClass", snapshot.StorageClasses,
                ct => client.StorageV1.ListStorageClassAsync(cancellationToken: ct),
                (rv, onError, ct) => client.StorageV1.WatchListStorageClassAsync(
                    allowWatchBookmarks: true, resourceVersion: rv, onError: onError, cancellationToken: ct),
                stoppingToken),
        };

        // Each informer retries its first list on its own (with backoff), so this waits
        // out an unreachable API server at startup instead of crashing the process.
        await Task.WhenAll(informers.Select(i => i.FirstSync)).WaitAsync(stoppingToken);

        logger.LogInformation("Initial cluster state loaded: {Counts}", snapshot.CountsSnapshot());
        await PublishInitialGraphAsync(stoppingToken);

        await Task.WhenAll(informers.Select(i => i.Run).Append(RunBroadcastLoopAsync(stoppingToken)));
    }

    /// <summary>
    /// Builds the first graph and sends it to every client as a full <c>GraphSnapshot</c>.
    /// Kestrel serves requests before the first list completes, so a browser that connects
    /// early got the empty graph (REST and the hub's on-connect snapshot). Debounced ticks
    /// diff against this graph, so without the broadcast their deltas would never contain
    /// it. A client that connects in between gets the snapshot twice, which is harmless.
    /// </summary>
    internal async Task PublishInitialGraphAsync(CancellationToken ct)
    {
        graphCache.Set(GraphBuilder.Build(snapshot));
        syncStatus.MarkInitialGraphBuilt();
        logger.LogInformation("Initial graph built: {Nodes} nodes, {Edges} edges",
            graphCache.Current.Nodes.Count, graphCache.Current.Edges.Count);

        try
        {
            await hub.Clients.All.SendAsync("GraphSnapshot", graphCache.Current, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Not fatal: an exception here would stop the whole service. Clients still get the
            // graph on their next connect or refresh.
            logger.LogWarning(ex, "Sending the initial graph to connected clients failed");
        }
    }

    /// <summary>
    /// An informer for a kind that comes from a CRD, read through the custom-objects API
    /// into a hand-written model. Always optional: the CRD may not be installed.
    /// </summary>
    private (Task Run, Task FirstSync) CustomResourceInformer<TItem>(
        string kind,
        ConcurrentDictionary<string, TItem> store,
        string group,
        string version,
        string plural,
        CancellationToken ct)
        where TItem : IMetadata<V1ObjectMeta>
    {
        return Informer<CustomResourceList<TItem>, TItem>(kind, store,
            c => client.CustomObjects.ListCustomObjectForAllNamespacesAsync<CustomResourceList<TItem>>(
                group, version, plural, cancellationToken: c),
            Watch,
            ct,
            optional: true);

        // The custom-objects watch is untyped: every event carries the object as raw JSON.
        async IAsyncEnumerable<(WatchEventType, TItem)> Watch(
            string resourceVersion, Action<Exception> onError, [EnumeratorCancellation] CancellationToken c)
        {
            var events = client.CustomObjects.WatchListCustomObjectForAllNamespacesAsync(
                group, version, plural,
                allowWatchBookmarks: true, resourceVersion: resourceVersion, onError: onError, cancellationToken: c);

            await foreach (var (type, item) in events)
                yield return (type, KubernetesJson.Deserialize<TItem>((JsonElement)item));
        }
    }

    /// <param name="optional">
    /// The cluster may not serve this kind at all (a CRD that is not installed). Such a
    /// kind counts as synced and healthy with an empty store, and is looked for again
    /// every <see cref="UnservedKindPollInterval"/>.
    /// </param>
    internal (Task Run, Task FirstSync) Informer<TList, TItem>(
        string kind,
        ConcurrentDictionary<string, TItem> store,
        Func<CancellationToken, Task<TList>> list,
        WatchFrom<TItem> watch,
        CancellationToken ct,
        bool optional = false)
        where TList : IItems<TItem>, IMetadata<V1ListMeta>
        where TItem : IMetadata<V1ObjectMeta>
    {
        var firstSync = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = RunInformerAsync(kind, store, list, watch, firstSync, optional, ct);
        return (run, firstSync.Task);
    }

    /// <summary>
    /// One kind's informer, running until shutdown:
    /// 1. list, replace the kind's whole store with the result, remember its resourceVersion;
    /// 2. watch from that resourceVersion (bookmarks keep it fresh on quiet kinds);
    /// 3. when the watch ends normally (the API server closes watches every few minutes;
    ///    the client reports that as an EndOfStreamException), watch again from the last
    ///    resourceVersion seen;
    /// 4. on 410 Gone (that history is no longer available) relist at once, on any other
    ///    error back off (1s doubling to 30s) and relist - a relist is the only way to
    ///    learn about objects deleted while the watch was down.
    /// An optional kind the API server does not serve (404: its CRD is not installed) or
    /// does not let this identity read (403: a ClusterRole older than the kind) is not a
    /// failure: its store is emptied, it counts as synced and healthy, and it is tried
    /// again every minute, so a CRD installed later shows up without a restart.
    /// </summary>
    private async Task RunInformerAsync<TList, TItem>(
        string kind,
        ConcurrentDictionary<string, TItem> store,
        Func<CancellationToken, Task<TList>> list,
        WatchFrom<TItem> watch,
        TaskCompletionSource firstSync,
        bool optional,
        CancellationToken ct)
        where TList : IItems<TItem>, IMetadata<V1ListMeta>
        where TItem : IMetadata<V1ObjectMeta>
    {
        string? resourceVersion = null;
        var backoff = MinBackoff;
        HttpStatusCode? unservedBecause = null;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (resourceVersion is null)
                {
                    var result = await list(ct);
                    ReplaceAll(store, result.Items);
                    resourceVersion = result.Metadata.ResourceVersion;
                    firstSync.TrySetResult();
                    syncStatus.MarkHealthy(kind);
                    if (unservedBecause is not null)
                    {
                        logger.LogInformation("{Kind} is now available on this cluster", kind);
                        unservedBecause = null;
                    }
                }

                Exception? watchError = null;
                await foreach (var (type, item) in watch(resourceVersion, ex => watchError ??= ex, ct))
                {
                    resourceVersion = item.Metadata?.ResourceVersion ?? resourceVersion;
                    backoff = MinBackoff;
                    syncStatus.MarkHealthy(kind);
                    if (type is WatchEventType.Bookmark or WatchEventType.Error) continue;
                    Apply(store, type, item);
                }

                if (watchError is not null) throw watchError;
                // Normal end of the watch: go round again and watch from resourceVersion.
                backoff = MinBackoff;
                syncStatus.MarkHealthy(kind);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (HttpRequestException ex) when (ex.InnerException is EndOfStreamException && resourceVersion is not null)
            {
                // How the client reports that the API server closed the watch normally (it
                // does so every few minutes). Not an error: watch again from resourceVersion.
                backoff = MinBackoff;
                syncStatus.MarkHealthy(kind);
            }
            catch (Exception ex) when (optional && UnservedStatus(ex) is { } status)
            {
                // Say so once per cause, not once a minute.
                if (unservedBecause != status)
                {
                    if (status == HttpStatusCode.NotFound)
                        logger.LogInformation("{Kind} is not installed on this cluster; it is left out of the graph", kind);
                    else
                        logger.LogWarning(
                            "Not allowed to list {Kind} ({Status}); it is left out of the graph. Re-apply the ClusterRole (k8s/base/clusterrole.yaml)",
                            kind, (int)status);
                    unservedBecause = status;
                }

                resourceVersion = null;
                backoff = MinBackoff;
                if (!store.IsEmpty) ReplaceAll(store, []);
                firstSync.TrySetResult();
                syncStatus.MarkHealthy(kind);
                try
                {
                    await Task.Delay(UnservedKindPollInterval, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            catch (Exception ex) when (IsGone(ex))
            {
                logger.LogInformation("{Kind} watch: resourceVersion {ResourceVersion} is too old (410 Gone), relisting",
                    kind, resourceVersion);
                resourceVersion = null;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "{Kind} informer failed, relisting in {Delay}s", kind, backoff.TotalSeconds);
                syncStatus.MarkFailing(kind);
                resourceVersion = null;
                try
                {
                    await Task.Delay(backoff, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
            }
        }

        firstSync.TrySetCanceled(ct);
    }

    /// <summary>404 or 403 from the API server: this kind is not there for us to read.</summary>
    private static HttpStatusCode? UnservedStatus(Exception ex) => ex switch
    {
        HttpOperationException { Response.StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Forbidden } http => http.Response.StatusCode,
        KubernetesException { Status.Code: (int)HttpStatusCode.NotFound or (int)HttpStatusCode.Forbidden } k8s => (HttpStatusCode)k8s.Status.Code!.Value,
        _ => null,
    };

    private static bool IsGone(Exception ex) => ex switch
    {
        KubernetesException { Status.Code: (int)HttpStatusCode.Gone } => true,
        HttpOperationException { Response.StatusCode: HttpStatusCode.Gone } => true,
        _ => false,
    };

    /// <summary>Makes the store match a fresh list exactly - including dropping objects deleted meanwhile.</summary>
    private void ReplaceAll<TItem>(ConcurrentDictionary<string, TItem> store, IList<TItem> items)
        where TItem : IMetadata<V1ObjectMeta>
    {
        var fresh = items.ToDictionary(i => i.Metadata.Uid);
        foreach (var uid in store.Keys)
        {
            if (!fresh.ContainsKey(uid)) store.TryRemove(uid, out _);
        }
        foreach (var (uid, item) in fresh) store[uid] = item;
        _changeSignal.Writer.TryWrite(true);
    }

    private void Apply<TItem>(ConcurrentDictionary<string, TItem> store, WatchEventType type, TItem item)
        where TItem : IMetadata<V1ObjectMeta>
    {
        if (type == WatchEventType.Deleted) store.TryRemove(item.Metadata.Uid, out _);
        else store[item.Metadata.Uid] = item;
        _changeSignal.Writer.TryWrite(true);
    }

    private async Task RunBroadcastLoopAsync(CancellationToken ct)
    {
        while (await _changeSignal.Reader.WaitToReadAsync(ct))
        {
            while (_changeSignal.Reader.TryRead(out _)) { }
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            while (_changeSignal.Reader.TryRead(out _)) { }

            await RebuildAndBroadcastAsync(ct);
        }
    }

    /// <summary>
    /// One debounced tick: rebuild the graph, diff it against the cached one, push the
    /// delta. A failure is logged and swallowed (a failed build or diff leaves the cached
    /// graph as it was), so the next cluster change gets another try. This loop runs
    /// alongside the informers inside one
    /// Task.WhenAll, so an exception escaping it would end live updates for good - and
    /// without a single log line, since WhenAll only reports it once every informer stops.
    /// </summary>
    internal async Task RebuildAndBroadcastAsync(CancellationToken ct)
    {
        try
        {
            var previous = graphCache.Current;
            var next = GraphBuilder.Build(snapshot);
            var delta = GraphDiff.Compute(previous, next);
            graphCache.Set(next);

            if (delta.IsEmpty) return;

            if (delta.NodesUpserted.Count > 0) await hub.Clients.All.SendAsync("NodesUpserted", delta.NodesUpserted, ct);
            if (delta.NodesRemoved.Count > 0) await hub.Clients.All.SendAsync("NodesRemoved", delta.NodesRemoved, ct);
            if (delta.EdgesUpserted.Count > 0) await hub.Clients.All.SendAsync("EdgesUpserted", delta.EdgesUpserted, ct);
            if (delta.EdgesRemoved.Count > 0) await hub.Clients.All.SendAsync("EdgesRemoved", delta.EdgesRemoved, ct);

            logger.LogInformation(
                "Broadcast graph delta: +{NodesUpserted}/-{NodesRemoved} nodes, +{EdgesUpserted}/-{EdgesRemoved} edges",
                delta.NodesUpserted.Count, delta.NodesRemoved.Count, delta.EdgesUpserted.Count, delta.EdgesRemoved.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // shutting down
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Graph rebuild or broadcast failed; retrying on the next cluster change");
        }
    }
}
