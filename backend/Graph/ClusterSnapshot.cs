using System.Collections.Concurrent;
using k8s.Models;
using KubeVisualizer.Api.Kubernetes.CustomResources;

namespace KubeVisualizer.Api.Graph;

/// <summary>
/// In-memory cache of the latest known state of every watched resource kind, keyed by UID.
/// This is the only mutable state in the backend - owned and written to exclusively by
/// ClusterWatchService, read by GraphBuilder to produce a KubeGraph snapshot.
/// </summary>
public class ClusterSnapshot
{
    public ConcurrentDictionary<string, V1Namespace> Namespaces { get; } = new();
    public ConcurrentDictionary<string, V1Node> Nodes { get; } = new();
    public ConcurrentDictionary<string, V1Deployment> Deployments { get; } = new();
    public ConcurrentDictionary<string, V1ReplicaSet> ReplicaSets { get; } = new();
    public ConcurrentDictionary<string, V1StatefulSet> StatefulSets { get; } = new();
    public ConcurrentDictionary<string, V1DaemonSet> DaemonSets { get; } = new();
    public ConcurrentDictionary<string, V1CronJob> CronJobs { get; } = new();
    public ConcurrentDictionary<string, V1Job> Jobs { get; } = new();
    public ConcurrentDictionary<string, V1Pod> Pods { get; } = new();
    public ConcurrentDictionary<string, V1Service> Services { get; } = new();
    public ConcurrentDictionary<string, V1Ingress> Ingresses { get; } = new();

    // Third-party kinds: stay empty on a cluster that does not have their CRDs.
    public ConcurrentDictionary<string, IngressRoute> IngressRoutes { get; } = new();
    public ConcurrentDictionary<string, Gateway> Gateways { get; } = new();
    public ConcurrentDictionary<string, HttpRoute> HttpRoutes { get; } = new();

    public ConcurrentDictionary<string, V1ConfigMap> ConfigMaps { get; } = new();
    public ConcurrentDictionary<string, V1Secret> Secrets { get; } = new();
    public ConcurrentDictionary<string, V1PersistentVolumeClaim> PersistentVolumeClaims { get; } = new();
    public ConcurrentDictionary<string, V1PersistentVolume> PersistentVolumes { get; } = new();

    /// <summary>Not graph nodes: only read to describe the class of a PersistentVolume.</summary>
    public ConcurrentDictionary<string, V1StorageClass> StorageClasses { get; } = new();

    public object CountsSnapshot() => new
    {
        namespaces = Namespaces.Count,
        nodes = Nodes.Count,
        deployments = Deployments.Count,
        replicaSets = ReplicaSets.Count,
        statefulSets = StatefulSets.Count,
        daemonSets = DaemonSets.Count,
        cronJobs = CronJobs.Count,
        jobs = Jobs.Count,
        pods = Pods.Count,
        services = Services.Count,
        ingresses = Ingresses.Count,
        ingressRoutes = IngressRoutes.Count,
        gateways = Gateways.Count,
        httpRoutes = HttpRoutes.Count,
        configMaps = ConfigMaps.Count,
        secrets = Secrets.Count,
        persistentVolumeClaims = PersistentVolumeClaims.Count,
        persistentVolumes = PersistentVolumes.Count,
        storageClasses = StorageClasses.Count,
    };
}
