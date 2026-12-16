using k8s.Models;
using KubeVisualizer.Api.Models;
using KubeVisualizer.Api.Models.NodeData;

namespace KubeVisualizer.Api.Graph;

/// <summary>
/// Pure translation from a ClusterSnapshot into the frontend-facing KubeGraph.
/// No k8s API calls happen here - only reads of already-cached POCOs.
/// </summary>
public static class GraphBuilder
{
    public static KubeGraph Build(ClusterSnapshot snapshot)
    {
        var nodes = new List<KubeNode>();
        var edges = new List<KubeEdge>();

        var namespaces = snapshot.Namespaces.Values.ToList();
        var workerNodes = snapshot.Nodes.Values.ToList();
        var deployments = snapshot.Deployments.Values.ToList();
        var replicaSets = snapshot.ReplicaSets.Values.ToList();
        var pods = snapshot.Pods.Values.ToList();
        var services = snapshot.Services.Values.ToList();
        var ingresses = snapshot.Ingresses.Values.ToList();
        var configMaps = snapshot.ConfigMaps.Values.ToList();
        // Helm stores one release-history Secret per revision; they're pure noise here.
        var secrets = snapshot.Secrets.Values.Where(s => s.Type != "helm.sh/release.v1").ToList();
        var pvcs = snapshot.PersistentVolumeClaims.Values.ToList();

        foreach (var ns in namespaces) nodes.Add(BuildNamespaceNode(ns));
        foreach (var n in workerNodes) nodes.Add(BuildWorkerNode(n));
        foreach (var cm in configMaps) nodes.Add(BuildConfigMapNode(cm));
        foreach (var s in secrets) nodes.Add(BuildSecretNode(s));
        foreach (var pvc in pvcs) nodes.Add(BuildPersistentVolumeClaimNode(pvc));

        foreach (var deployment in deployments)
        {
            var latestRs = replicaSets
                .Where(rs => RelationshipResolver.FindOwner(rs, deployments)?.Metadata.Uid == deployment.Metadata.Uid)
                .OrderByDescending(rs => rs.Metadata.CreationTimestamp)
                .FirstOrDefault();

            nodes.Add(BuildDeploymentNode(deployment, latestRs?.Metadata.Name));
        }

        foreach (var rs in replicaSets)
        {
            var owner = RelationshipResolver.FindOwner(rs, deployments);
            nodes.Add(BuildReplicaSetNode(rs, owner));

            if (owner is not null)
            {
                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("deployment", owner.Metadata.NamespaceProperty, owner.Metadata.Name),
                    IdBuilder.Namespaced("replicaset", rs.Metadata.NamespaceProperty, rs.Metadata.Name),
                    "owns"));
            }
        }

        foreach (var pod in pods)
        {
            nodes.Add(BuildPodNode(pod));

            var owner = RelationshipResolver.FindOwner(pod, replicaSets);
            if (owner is not null)
            {
                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("replicaset", owner.Metadata.NamespaceProperty, owner.Metadata.Name),
                    IdBuilder.Namespaced("pod", pod.Metadata.NamespaceProperty, pod.Metadata.Name),
                    "owns"));
            }

            if (pod.Spec.NodeName is { } nodeName && workerNodes.Any(n => n.Metadata.Name == nodeName))
            {
                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("pod", pod.Metadata.NamespaceProperty, pod.Metadata.Name),
                    IdBuilder.ClusterScoped("node", nodeName),
                    "scheduled-on"));
            }

            foreach (var reference in RelationshipResolver.ScanConfigReferences(pod.Spec).DistinctBy(r => (r.Kind, r.Name)))
            {
                var targetKind = reference.Kind == "ConfigMap" ? "configmap" : "secret";
                var targetExists = reference.Kind == "ConfigMap"
                    ? configMaps.Any(cm => cm.Metadata.Name == reference.Name && cm.Metadata.NamespaceProperty == pod.Metadata.NamespaceProperty)
                    : secrets.Any(s => s.Metadata.Name == reference.Name && s.Metadata.NamespaceProperty == pod.Metadata.NamespaceProperty);
                if (!targetExists) continue;

                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("pod", pod.Metadata.NamespaceProperty, pod.Metadata.Name),
                    IdBuilder.Namespaced(targetKind, pod.Metadata.NamespaceProperty, reference.Name),
                    "references"));
            }

            foreach (var (volume, type, sourceName) in RelationshipResolver.ScanStandaloneVolumes(pod.Spec))
            {
                var volumeId = IdBuilder.PodVolume(pod.Metadata.NamespaceProperty, pod.Metadata.Name, volume.Name);
                nodes.Add(new KubeNode(volumeId, "Volume", volume.Name, new VolumeNodeData(
                    pod.Metadata.NamespaceProperty,
                    type,
                    sourceName,
                    RelationshipResolver.MountingContainers(pod.Spec, volume.Name).ToList())));

                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("pod", pod.Metadata.NamespaceProperty, pod.Metadata.Name),
                    volumeId,
                    "mounts"));
            }

            foreach (var claimName in RelationshipResolver.ScanPersistentVolumeClaimNames(pod.Spec))
            {
                var claimExists = pvcs.Any(p => p.Metadata.Name == claimName && p.Metadata.NamespaceProperty == pod.Metadata.NamespaceProperty);
                if (!claimExists) continue;

                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("pod", pod.Metadata.NamespaceProperty, pod.Metadata.Name),
                    IdBuilder.Namespaced("persistentvolumeclaim", pod.Metadata.NamespaceProperty, claimName),
                    "mounts"));
            }
        }

        foreach (var service in services)
        {
            var selectedPods = pods
                .Where(p => p.Metadata.NamespaceProperty == service.Metadata.NamespaceProperty
                            && RelationshipResolver.MatchesSelector(service.Spec.Selector, p.Metadata.Labels))
                .ToList();

            nodes.Add(BuildServiceNode(service, selectedPods));

            foreach (var pod in selectedPods)
            {
                var portMappings = (service.Spec.Ports ?? new List<V1ServicePort>()).Select(p =>
                {
                    var (containerPort, containerName) = RelationshipResolver.ResolveTargetPort(p, pod);
                    return new
                    {
                        servicePort = p.Port,
                        targetPort = p.TargetPort?.ToString(),
                        resolvedContainerPort = containerPort,
                        containerName,
                        protocol = p.Protocol ?? "TCP",
                    };
                }).ToList();

                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("service", service.Metadata.NamespaceProperty, service.Metadata.Name),
                    IdBuilder.Namespaced("pod", pod.Metadata.NamespaceProperty, pod.Metadata.Name),
                    "selects",
                    new { ports = portMappings }));
            }
        }

        foreach (var ingress in ingresses)
        {
            nodes.Add(BuildIngressNode(ingress));

            var backendServiceNames = (ingress.Spec.Rules ?? new List<V1IngressRule>())
                .SelectMany(r => r.Http?.Paths ?? new List<V1HTTPIngressPath>())
                .Select(p => p.Backend?.Service?.Name)
                .Concat([ingress.Spec.DefaultBackend?.Service?.Name])
                .Where(name => name is not null)
                .Distinct();

            foreach (var serviceName in backendServiceNames)
            {
                if (!services.Any(s => s.Metadata.Name == serviceName && s.Metadata.NamespaceProperty == ingress.Metadata.NamespaceProperty))
                    continue;

                edges.Add(new KubeEdge(
                    IdBuilder.Namespaced("ingress", ingress.Metadata.NamespaceProperty, ingress.Metadata.Name),
                    IdBuilder.Namespaced("service", ingress.Metadata.NamespaceProperty, serviceName!),
                    "routes"));
            }
        }

        return new KubeGraph(nodes, edges);
    }

    private static KubeNode BuildNamespaceNode(V1Namespace ns) => new(
        IdBuilder.ClusterScoped("namespace", ns.Metadata.Name),
        "Namespace",
        ns.Metadata.Name,
        new NamespaceNodeData(ns.Status?.Phase ?? "Unknown", Labels(ns.Metadata)));

    private static KubeNode BuildWorkerNode(V1Node n)
    {
        var ready = n.Status?.Conditions?.Any(c => c.Type == "Ready" && c.Status == "True") ?? false;
        var roles = (n.Metadata.Labels ?? new Dictionary<string, string>())
            .Keys.Where(k => k.StartsWith("node-role.kubernetes.io/"))
            .Select(k => k["node-role.kubernetes.io/".Length..])
            .DefaultIfEmpty("worker")
            .ToList();
        var internalIp = n.Status?.Addresses?.FirstOrDefault(a => a.Type == "InternalIP")?.Address;
        var allocatable = n.Status?.Allocatable;
        string? Allocatable(string key) =>
            allocatable is not null && allocatable.TryGetValue(key, out var q) ? q.ToString() : null;

        return new KubeNode(
            IdBuilder.ClusterScoped("node", n.Metadata.Name),
            "Node",
            n.Metadata.Name,
            new WorkerNodeData(
                ready,
                roles,
                n.Status?.NodeInfo?.KubeletVersion ?? "unknown",
                internalIp,
                n.Status?.NodeInfo?.OsImage ?? "unknown",
                Allocatable("cpu"),
                Allocatable("memory"),
                Allocatable("pods"),
                Labels(n.Metadata)));
    }

    private static KubeNode BuildDeploymentNode(V1Deployment d, string? latestReplicaSetName) => new(
        IdBuilder.Namespaced("deployment", d.Metadata.NamespaceProperty, d.Metadata.Name),
        "Deployment",
        d.Metadata.Name,
        new DeploymentNodeData(
            d.Metadata.NamespaceProperty,
            d.Spec.Replicas ?? 0,
            d.Status?.ReadyReplicas ?? 0,
            d.Status?.AvailableReplicas ?? 0,
            d.Status?.UpdatedReplicas ?? 0,
            d.Spec.Strategy?.Type ?? "RollingUpdate",
            (IReadOnlyDictionary<string, string>)(d.Spec.Selector?.MatchLabels ?? new Dictionary<string, string>()),
            d.Spec.Template.Spec.Containers.Select(c => c.Image).Distinct().ToList(),
            latestReplicaSetName,
            Labels(d.Metadata),
            Annotations(d.Metadata)));

    private static KubeNode BuildReplicaSetNode(V1ReplicaSet rs, V1Deployment? owner) => new(
        IdBuilder.Namespaced("replicaset", rs.Metadata.NamespaceProperty, rs.Metadata.Name),
        "ReplicaSet",
        rs.Metadata.Name,
        new ReplicaSetNodeData(
            rs.Metadata.NamespaceProperty,
            rs.Spec.Replicas ?? 0,
            rs.Status?.ReadyReplicas ?? 0,
            rs.Status?.AvailableReplicas ?? 0,
            owner?.Metadata.Name,
            Labels(rs.Metadata)));

    private static KubeNode BuildPodNode(V1Pod pod)
    {
        var containerStatuses = pod.Status?.ContainerStatuses ?? new List<V1ContainerStatus>();
        var containers = pod.Spec.Containers.Select(c =>
        {
            var status = containerStatuses.FirstOrDefault(cs => cs.Name == c.Name);
            var state = status?.State switch
            {
                { Running: not null } => "Running",
                { Waiting: not null } => status.State.Waiting.Reason ?? "Waiting",
                { Terminated: not null } => status.State.Terminated.Reason ?? "Terminated",
                _ => "Unknown",
            };
            return new ContainerInfo(
                c.Name,
                c.Image,
                status?.Ready ?? false,
                status?.RestartCount ?? 0,
                state,
                (c.Ports ?? new List<V1ContainerPort>())
                    .Select(p => new ContainerPortInfo(p.Name, p.ContainerPort, p.Protocol ?? "TCP"))
                    .ToList());
        }).ToList();

        var volumeMounts = pod.Spec.Containers
            .SelectMany(c => (c.VolumeMounts ?? new List<V1VolumeMount>())
                .Select(vm => new VolumeMountInfo(vm.Name, c.Name, vm.MountPath, vm.ReadOnlyProperty ?? false)))
            .ToList();

        return new KubeNode(
            IdBuilder.Namespaced("pod", pod.Metadata.NamespaceProperty, pod.Metadata.Name),
            "Pod",
            pod.Metadata.Name,
            new PodNodeData(
                pod.Metadata.NamespaceProperty,
                pod.Status?.Phase ?? "Unknown",
                pod.Status?.PodIP,
                pod.Status?.HostIP,
                pod.Spec.NodeName,
                containerStatuses.Sum(cs => cs.RestartCount),
                containers,
                RelationshipResolver.ScanConfigReferences(pod.Spec).ToList(),
                volumeMounts,
                Labels(pod.Metadata),
                Annotations(pod.Metadata)));
    }

    private static KubeNode BuildServiceNode(V1Service service, IReadOnlyList<V1Pod> selectedPods) => new(
        IdBuilder.Namespaced("service", service.Metadata.NamespaceProperty, service.Metadata.Name),
        "Service",
        service.Metadata.Name,
        new ServiceNodeData(
            service.Metadata.NamespaceProperty,
            service.Spec.Type ?? "ClusterIP",
            service.Spec.ClusterIP,
            (service.Spec.Ports ?? new List<V1ServicePort>())
                .Select(p => new ServicePortInfo(p.Name, p.Port, p.TargetPort?.ToString() ?? p.Port.ToString(), p.Protocol ?? "TCP", p.NodePort))
                .ToList(),
            (IReadOnlyDictionary<string, string>)(service.Spec.Selector ?? new Dictionary<string, string>()),
            selectedPods.Select(p => p.Status?.PodIP).Where(ip => ip is not null).Select(ip => ip!).ToList(),
            Labels(service.Metadata),
            Annotations(service.Metadata)));

    private static KubeNode BuildIngressNode(V1Ingress ingress)
    {
        var rules = (ingress.Spec.Rules ?? new List<V1IngressRule>()).Select(r => new IngressRuleInfo(
            r.Host,
            (r.Http?.Paths ?? new List<V1HTTPIngressPath>()).Select(p => new IngressPathInfo(
                p.Path,
                p.PathType,
                p.Backend?.Service?.Name ?? "unknown",
                p.Backend?.Service?.Port?.Number?.ToString() ?? p.Backend?.Service?.Port?.Name ?? "")).ToList())).ToList();

        var lbIps = (ingress.Status?.LoadBalancer?.Ingress ?? new List<V1IngressLoadBalancerIngress>())
            .Select(i => i.Ip ?? i.Hostname).Where(x => x is not null).Select(x => x!).ToList();

        return new KubeNode(
            IdBuilder.Namespaced("ingress", ingress.Metadata.NamespaceProperty, ingress.Metadata.Name),
            "Ingress",
            ingress.Metadata.Name,
            new IngressNodeData(
                ingress.Metadata.NamespaceProperty,
                ingress.Spec.IngressClassName,
                rules,
                lbIps,
                Labels(ingress.Metadata),
                Annotations(ingress.Metadata)));
    }

    private static KubeNode BuildConfigMapNode(V1ConfigMap cm) => new(
        IdBuilder.Namespaced("configmap", cm.Metadata.NamespaceProperty, cm.Metadata.Name),
        "ConfigMap",
        cm.Metadata.Name,
        new ConfigMapNodeData(
            cm.Metadata.NamespaceProperty,
            (cm.Data?.Keys ?? Enumerable.Empty<string>()).Concat(cm.BinaryData?.Keys ?? Enumerable.Empty<string>()).ToList(),
            Labels(cm.Metadata),
            Annotations(cm.Metadata)));

    private static KubeNode BuildSecretNode(V1Secret s) => new(
        IdBuilder.Namespaced("secret", s.Metadata.NamespaceProperty, s.Metadata.Name),
        "Secret",
        s.Metadata.Name,
        new SecretNodeData(
            s.Metadata.NamespaceProperty,
            s.Type ?? "Opaque",
            (s.Data?.Keys ?? Enumerable.Empty<string>()).ToList(),
            Labels(s.Metadata),
            Annotations(s.Metadata)));

    private static KubeNode BuildPersistentVolumeClaimNode(V1PersistentVolumeClaim pvc)
    {
        var requests = pvc.Spec.Resources?.Requests;
        var requested = requests is not null && requests.TryGetValue("storage", out var r) ? r.ToString() : null;
        var capacityDict = pvc.Status?.Capacity;
        var capacity = capacityDict is not null && capacityDict.TryGetValue("storage", out var c) ? c.ToString() : null;

        return new KubeNode(
            IdBuilder.Namespaced("persistentvolumeclaim", pvc.Metadata.NamespaceProperty, pvc.Metadata.Name),
            "PersistentVolumeClaim",
            pvc.Metadata.Name,
            new PersistentVolumeClaimNodeData(
                pvc.Metadata.NamespaceProperty,
                pvc.Status?.Phase ?? "Unknown",
                requested,
                capacity,
                pvc.Spec.StorageClassName,
                (pvc.Status?.AccessModes ?? pvc.Spec.AccessModes ?? new List<string>()).ToList(),
                pvc.Spec.VolumeName,
                Labels(pvc.Metadata)));
    }

    private static IReadOnlyDictionary<string, string> Labels(V1ObjectMeta meta) =>
        (IReadOnlyDictionary<string, string>?)meta.Labels ?? new Dictionary<string, string>();

    private static IReadOnlyDictionary<string, string> Annotations(V1ObjectMeta meta) =>
        (IReadOnlyDictionary<string, string>?)meta.Annotations ?? new Dictionary<string, string>();
}
