using System.Text.Json;
using k8s;
using k8s.Models;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Kubernetes.CustomResources;

namespace KubeVisualizer.Api.Tests;

/// <summary>
/// Terse factories for the k8s client models the graph code reads. Every object gets a
/// deterministic UID derived from kind/namespace/name, and namespaced kinds default to
/// the <see cref="Ns"/> namespace, so a test only spells out what it is about.
/// </summary>
internal static class K8s
{
    public const string Ns = "shop";

    public static string Uid(string kind, string? ns, string name) => $"uid:{kind}/{ns}/{name}";

    public static V1OwnerReference OwnerRef(string kind, V1ObjectMeta owner) => new()
    {
        ApiVersion = "apps/v1",
        Kind = kind,
        Name = owner.Name,
        Uid = owner.Uid,
        Controller = true,
    };

    public static V1Namespace Namespace(string name) => new()
    {
        Metadata = Meta("Namespace", name, null),
        Status = new V1NamespaceStatus { Phase = "Active" },
    };

    public static V1Node Node(string name, bool ready = true, Dictionary<string, string>? labels = null) => new()
    {
        Metadata = Meta("Node", name, null, labels),
        Status = new V1NodeStatus
        {
            Conditions = [new V1NodeCondition { Type = "Ready", Status = ready ? "True" : "False" }],
            Addresses = [new V1NodeAddress { Type = "InternalIP", Address = "10.0.0.10" }],
            NodeInfo = new V1NodeSystemInfo { KubeletVersion = "v1.35.0", OsImage = "Ubuntu 26.04" },
        },
    };

    public static V1Deployment Deployment(string name, string ns = Ns, int replicas = 1) => new()
    {
        Metadata = Meta("Deployment", name, ns),
        Spec = new V1DeploymentSpec
        {
            Replicas = replicas,
            Selector = new V1LabelSelector { MatchLabels = new Dictionary<string, string> { ["app"] = name } },
            Template = PodTemplate(),
        },
    };

    public static V1ReplicaSet ReplicaSet(string name, string ns = Ns, V1Deployment? owner = null, DateTime? created = null, int? revision = null)
    {
        var meta = Meta("ReplicaSet", name, ns);
        meta.CreationTimestamp = created;
        if (revision is not null)
            meta.Annotations = new Dictionary<string, string> { ["deployment.kubernetes.io/revision"] = revision.Value.ToString() };
        if (owner is not null) meta.OwnerReferences = [OwnerRef("Deployment", owner.Metadata)];
        return new V1ReplicaSet { Metadata = meta, Spec = new V1ReplicaSetSpec { Replicas = 1 } };
    }

    public static V1StatefulSet StatefulSet(string name, string ns = Ns, int replicas = 1, params string[] claimTemplates) => new()
    {
        Metadata = Meta("StatefulSet", name, ns),
        Spec = new V1StatefulSetSpec
        {
            Replicas = replicas,
            ServiceName = name,
            Selector = new V1LabelSelector { MatchLabels = new Dictionary<string, string> { ["app"] = name } },
            Template = PodTemplate(),
            VolumeClaimTemplates = claimTemplates.Length == 0
                ? null
                : claimTemplates
                    .Select(template => new V1PersistentVolumeClaim
                    {
                        Metadata = new V1ObjectMeta { Name = template },
                        Spec = new V1PersistentVolumeClaimSpec
                        {
                            AccessModes = ["ReadWriteOnce"],
                            StorageClassName = "local-path",
                            Resources = new V1VolumeResourceRequirements
                            {
                                Requests = new Dictionary<string, ResourceQuantity> { ["storage"] = new("1Gi") },
                            },
                        },
                    })
                    .ToList(),
        },
    };

    public static V1DaemonSet DaemonSet(string name, string ns = Ns) => new()
    {
        Metadata = Meta("DaemonSet", name, ns),
        Spec = new V1DaemonSetSpec
        {
            Selector = new V1LabelSelector { MatchLabels = new Dictionary<string, string> { ["app"] = name } },
            Template = PodTemplate(),
        },
    };

    public static V1CronJob CronJob(string name, string ns = Ns, string schedule = "*/5 * * * *") => new()
    {
        Metadata = Meta("CronJob", name, ns),
        Spec = new V1CronJobSpec
        {
            Schedule = schedule,
            JobTemplate = new V1JobTemplateSpec { Spec = new V1JobSpec { Template = PodTemplate() } },
        },
    };

    public static V1Job Job(string name, string ns = Ns, V1CronJob? owner = null)
    {
        var meta = Meta("Job", name, ns);
        if (owner is not null) meta.OwnerReferences = [OwnerRef("CronJob", owner.Metadata)];
        return new V1Job { Metadata = meta, Spec = new V1JobSpec { Template = PodTemplate() } };
    }

    /// <param name="owner">The pod's controller: a ReplicaSet, StatefulSet, DaemonSet or Job.</param>
    public static V1Pod Pod(
        string name,
        string ns = Ns,
        Dictionary<string, string>? labels = null,
        IKubernetesObject<V1ObjectMeta>? owner = null,
        string? nodeName = null,
        V1PodSpec? spec = null)
    {
        var meta = Meta("Pod", name, ns, labels);
        if (owner is not null)
        {
            var ownerKind = owner switch
            {
                V1ReplicaSet => "ReplicaSet",
                V1StatefulSet => "StatefulSet",
                V1DaemonSet => "DaemonSet",
                V1Job => "Job",
                _ => throw new ArgumentException($"{owner.GetType().Name} does not control pods."),
            };
            meta.OwnerReferences = [OwnerRef(ownerKind, owner.Metadata)];
        }
        spec ??= new V1PodSpec { Containers = [Container()] };
        spec.NodeName ??= nodeName;
        return new V1Pod { Metadata = meta, Spec = spec, Status = new V1PodStatus { Phase = "Running" } };
    }

    public static V1Container Container(string name = "app", string image = "nginx:1.29", params V1ContainerPort[] ports) => new()
    {
        Name = name,
        Image = image,
        Ports = ports.Length == 0 ? null : ports,
    };

    public static V1ContainerPort Port(int containerPort, string? name = null) => new()
    {
        ContainerPort = containerPort,
        Name = name,
    };

    public static V1Service Service(string name, string ns = Ns, Dictionary<string, string>? selector = null, params V1ServicePort[] ports) => new()
    {
        Metadata = Meta("Service", name, ns),
        Spec = new V1ServiceSpec { Selector = selector, Ports = ports.Length == 0 ? null : ports },
    };

    /// <summary>An Ingress with one rule whose paths route to <paramref name="backendServices"/>, in order.</summary>
    public static V1Ingress Ingress(string name, string ns = Ns, string? defaultBackend = null, params string[] backendServices) => new()
    {
        Metadata = Meta("Ingress", name, ns),
        Spec = new V1IngressSpec
        {
            DefaultBackend = defaultBackend is null ? null : Backend(defaultBackend),
            Rules = backendServices.Length == 0
                ? null
                :
                [
                    new V1IngressRule
                    {
                        Host = $"{name}.example.test",
                        Http = new V1HTTPIngressRuleValue
                        {
                            Paths = backendServices
                                .Select(service => new V1HTTPIngressPath { Path = $"/{service}", PathType = "Prefix", Backend = Backend(service) })
                                .ToList(),
                        },
                    },
                ],
        },
    };

    /// <summary>A Traefik IngressRoute with one route that sends traffic to <paramref name="services"/>.</summary>
    public static IngressRoute IngressRoute(string name, string ns = Ns, params IngressRouteService[] services) => new()
    {
        ApiVersion = "traefik.io/v1alpha1",
        Kind = "IngressRoute",
        Metadata = Meta("IngressRoute", name, ns),
        Spec = new IngressRouteSpec
        {
            EntryPoints = ["websecure"],
            Routes = [new IngressRouteRule { Match = $"Host(`{name}.example.test`)", Services = services }],
        },
    };

    public static IngressRouteService RouteService(string name, string? ns = null, string? kind = null, int port = 80) => new()
    {
        Name = name,
        Namespace = ns,
        Kind = kind,
        Port = JsonSerializer.SerializeToElement(port),
    };

    public static Gateway Gateway(string name, string ns = Ns) => new()
    {
        ApiVersion = "gateway.networking.k8s.io/v1",
        Kind = "Gateway",
        Metadata = Meta("Gateway", name, ns),
        Spec = new GatewaySpec
        {
            GatewayClassName = "traefik",
            Listeners = [new GatewayListener { Name = "web", Port = 8000, Protocol = "HTTP" }],
        },
    };

    /// <summary>A Gateway API HTTPRoute with one rule that sends traffic to <paramref name="backends"/>.</summary>
    public static HttpRoute HttpRoute(string name, string ns = Ns, GatewayApiReference[]? parents = null, params GatewayApiReference[] backends) => new()
    {
        ApiVersion = "gateway.networking.k8s.io/v1",
        Kind = "HTTPRoute",
        Metadata = Meta("HTTPRoute", name, ns),
        Spec = new HttpRouteSpec
        {
            ParentRefs = parents,
            Hostnames = [$"{name}.example.test"],
            Rules =
            [
                new HttpRouteRule
                {
                    Matches = [new HttpRouteMatch { Path = new HttpRoutePathMatch { Type = "PathPrefix", Value = "/" } }],
                    BackendRefs = backends,
                },
            ],
        },
    };

    /// <summary>A parentRef or backendRef: only the name is mandatory, the rest falls back to the Gateway API defaults.</summary>
    public static GatewayApiReference Ref(string name, string? ns = null, string? kind = null, string? group = null, int? port = null) => new()
    {
        Name = name,
        Namespace = ns,
        Kind = kind,
        Group = group,
        Port = port,
    };

    public static V1ConfigMap ConfigMap(string name, string ns = Ns, params string[] keys) => new()
    {
        Metadata = Meta("ConfigMap", name, ns),
        Data = keys.ToDictionary(key => key, key => $"{key}-value"),
    };

    public static V1Secret Secret(string name, string ns = Ns, string? type = "Opaque", Dictionary<string, byte[]>? data = null) => new()
    {
        Metadata = Meta("Secret", name, ns),
        Type = type,
        Data = data,
    };

    /// <param name="volumeName">The PersistentVolume the claim is bound to (<c>spec.volumeName</c>).</param>
    public static V1PersistentVolumeClaim Pvc(string name, string ns = Ns, string? volumeName = null) => new()
    {
        Metadata = Meta("PersistentVolumeClaim", name, ns),
        Spec = new V1PersistentVolumeClaimSpec { AccessModes = ["ReadWriteOnce"], VolumeName = volumeName },
        Status = new V1PersistentVolumeClaimStatus { Phase = "Bound" },
    };

    /// <summary>A hostPath PersistentVolume, bound to <paramref name="claim"/> (claimRef with its UID) when one is given.</summary>
    public static V1PersistentVolume Pv(string name, V1PersistentVolumeClaim? claim = null, string? storageClass = null) => new()
    {
        Metadata = Meta("PersistentVolume", name, null),
        Spec = new V1PersistentVolumeSpec
        {
            Capacity = new Dictionary<string, ResourceQuantity> { ["storage"] = new("1Gi") },
            AccessModes = ["ReadWriteOnce"],
            PersistentVolumeReclaimPolicy = "Delete",
            StorageClassName = storageClass,
            HostPath = new V1HostPathVolumeSource { Path = $"/data/{name}" },
            ClaimRef = claim is null
                ? null
                : new V1ObjectReference
                {
                    Kind = "PersistentVolumeClaim",
                    NamespaceProperty = claim.Metadata.NamespaceProperty,
                    Name = claim.Metadata.Name,
                    Uid = claim.Metadata.Uid,
                },
        },
        Status = new V1PersistentVolumeStatus { Phase = claim is null ? "Available" : "Bound" },
    };

    public static V1StorageClass StorageClass(string name, string provisioner = "rancher.io/local-path", bool isDefault = false) => new()
    {
        Metadata = Meta("StorageClass", name, null, annotations: isDefault
            ? new Dictionary<string, string> { ["storageclass.kubernetes.io/is-default-class"] = "true" }
            : null),
        Provisioner = provisioner,
    };

    /// <summary>Fills a <see cref="ClusterSnapshot"/> the way the informers do: one dictionary per kind, keyed by UID.</summary>
    public static ClusterSnapshot Snapshot(params IKubernetesObject<V1ObjectMeta>[] objects)
    {
        var snapshot = new ClusterSnapshot();
        foreach (var obj in objects)
        {
            var uid = obj.Metadata.Uid;
            var added = obj switch
            {
                V1Namespace x => snapshot.Namespaces.TryAdd(uid, x),
                V1Node x => snapshot.Nodes.TryAdd(uid, x),
                V1Deployment x => snapshot.Deployments.TryAdd(uid, x),
                V1ReplicaSet x => snapshot.ReplicaSets.TryAdd(uid, x),
                V1StatefulSet x => snapshot.StatefulSets.TryAdd(uid, x),
                V1DaemonSet x => snapshot.DaemonSets.TryAdd(uid, x),
                V1CronJob x => snapshot.CronJobs.TryAdd(uid, x),
                V1Job x => snapshot.Jobs.TryAdd(uid, x),
                V1Pod x => snapshot.Pods.TryAdd(uid, x),
                V1Service x => snapshot.Services.TryAdd(uid, x),
                V1Ingress x => snapshot.Ingresses.TryAdd(uid, x),
                IngressRoute x => snapshot.IngressRoutes.TryAdd(uid, x),
                Gateway x => snapshot.Gateways.TryAdd(uid, x),
                HttpRoute x => snapshot.HttpRoutes.TryAdd(uid, x),
                V1ConfigMap x => snapshot.ConfigMaps.TryAdd(uid, x),
                V1Secret x => snapshot.Secrets.TryAdd(uid, x),
                V1PersistentVolumeClaim x => snapshot.PersistentVolumeClaims.TryAdd(uid, x),
                V1PersistentVolume x => snapshot.PersistentVolumes.TryAdd(uid, x),
                V1StorageClass x => snapshot.StorageClasses.TryAdd(uid, x),
                _ => throw new ArgumentException($"ClusterSnapshot does not hold {obj.GetType().Name} objects."),
            };
            if (!added) throw new ArgumentException($"Two fixture objects share the UID '{uid}'.");
        }
        return snapshot;
    }

    private static V1ObjectMeta Meta(
        string kind, string name, string? ns, Dictionary<string, string>? labels = null, Dictionary<string, string>? annotations = null) => new()
    {
        Name = name,
        NamespaceProperty = ns,
        Uid = Uid(kind, ns, name),
        Labels = labels,
        Annotations = annotations,
    };

    private static V1PodTemplateSpec PodTemplate() => new() { Spec = new V1PodSpec { Containers = [Container()] } };

    private static V1IngressBackend Backend(string serviceName) => new()
    {
        Service = new V1IngressServiceBackend { Name = serviceName, Port = new V1ServiceBackendPort { Number = 80 } },
    };
}
