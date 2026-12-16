using k8s.Models;
using KubeVisualizer.Api.Kubernetes.CustomResources;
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
        var statefulSets = snapshot.StatefulSets.Values.ToList();
        var daemonSets = snapshot.DaemonSets.Values.ToList();
        var cronJobs = snapshot.CronJobs.Values.ToList();
        var jobs = snapshot.Jobs.Values.ToList();
        var pods = snapshot.Pods.Values.ToList();
        var services = snapshot.Services.Values.ToList();
        var ingresses = snapshot.Ingresses.Values.ToList();
        var ingressRoutes = snapshot.IngressRoutes.Values.ToList();
        var gateways = snapshot.Gateways.Values.ToList();
        var httpRoutes = snapshot.HttpRoutes.Values.ToList();
        var configMaps = snapshot.ConfigMaps.Values.ToList();
        // Helm stores one release-history Secret per revision; they're pure noise here.
        var secrets = snapshot.Secrets.Values.Where(s => s.Type != "helm.sh/release.v1").ToList();
        var pvcs = snapshot.PersistentVolumeClaims.Values.ToList();
        var pvs = snapshot.PersistentVolumes.Values.ToList();
        var storageClasses = snapshot.StorageClasses.Values.ToList();

        foreach (var ns in namespaces) nodes.Add(BuildNamespaceNode(ns));
        foreach (var n in workerNodes) nodes.Add(BuildWorkerNode(n));
        foreach (var cm in configMaps) nodes.Add(BuildConfigMapNode(cm));
        foreach (var s in secrets) nodes.Add(BuildSecretNode(s));
        foreach (var pv in pvs) nodes.Add(BuildPersistentVolumeNode(pv, storageClasses));

        foreach (var pvc in pvcs)
        {
            nodes.Add(BuildPersistentVolumeClaimNode(pvc));

            if (RelationshipResolver.FindBoundVolume(pvc, pvs) is { } boundVolume)
            {
                edges.Add(new KubeEdge(
                    Id("persistentvolumeclaim", pvc.Metadata),
                    IdBuilder.ClusterScoped("persistentvolume", boundVolume.Metadata.Name),
                    "binds"));
            }
        }
        foreach (var sts in statefulSets) nodes.Add(BuildStatefulSetNode(sts, pvcs));
        foreach (var ds in daemonSets) nodes.Add(BuildDaemonSetNode(ds));
        foreach (var cronJob in cronJobs) nodes.Add(BuildCronJobNode(cronJob));

        foreach (var job in jobs)
        {
            var owner = RelationshipResolver.FindOwner(job, cronJobs);
            nodes.Add(BuildJobNode(job, owner));

            if (owner is not null)
                edges.Add(new KubeEdge(Id("cronjob", owner.Metadata), Id("job", job.Metadata), "owns"));
        }

        foreach (var deployment in deployments)
        {
            // The current ReplicaSet is the one with the highest revision, not the newest:
            // `kubectl rollout undo` scales an old ReplicaSet back up and gives it the next
            // revision instead of creating a new one. Creation time breaks ties and covers
            // ReplicaSets without the annotation.
            var latestRs = replicaSets
                .Where(rs => RelationshipResolver.FindOwner(rs, deployments)?.Metadata.Uid == deployment.Metadata.Uid)
                .OrderByDescending(RelationshipResolver.DeploymentRevision)
                .ThenByDescending(rs => rs.Metadata.CreationTimestamp)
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

            // A pod has at most one controller, so the first kind that claims it wins.
            var ownerId =
                RelationshipResolver.FindOwner(pod, replicaSets) is { } rsOwner ? Id("replicaset", rsOwner.Metadata)
                : RelationshipResolver.FindOwner(pod, statefulSets) is { } stsOwner ? Id("statefulset", stsOwner.Metadata)
                : RelationshipResolver.FindOwner(pod, daemonSets) is { } dsOwner ? Id("daemonset", dsOwner.Metadata)
                : RelationshipResolver.FindOwner(pod, jobs) is { } jobOwner ? Id("job", jobOwner.Metadata)
                : null;
            if (ownerId is not null)
                edges.Add(new KubeEdge(ownerId, Id("pod", pod.Metadata), "owns"));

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

            foreach (var claimName in RelationshipResolver.ScanPersistentVolumeClaimNames(pod.Spec, pod.Metadata.Name))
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

        foreach (var route in ingressRoutes)
        {
            var rules = (route.Spec?.Routes ?? [])
                .Select(r => new IngressRouteRuleInfo(
                    r.Match,
                    r.Priority,
                    RelationshipResolver.ScanBackends(route, r).ToList(),
                    (r.Middlewares ?? []).Select(m => m.Name).ToList()))
                .ToList();

            nodes.Add(BuildIngressRouteNode(route, rules));
            AddRoutesToServices(Id("ingressroute", route.Metadata), rules.SelectMany(r => r.Services));
        }

        foreach (var gateway in gateways) nodes.Add(BuildGatewayNode(gateway));

        foreach (var route in httpRoutes)
        {
            var routeId = Id("httproute", route.Metadata);
            var parents = RelationshipResolver.ScanParents(route).ToList();
            var rules = (route.Spec?.Rules ?? [])
                .Select(r => new HttpRouteRuleInfo(
                    (r.Matches ?? []).Select(DescribeMatch).ToList(),
                    RelationshipResolver.ScanBackends(route, r).ToList()))
                .ToList();

            nodes.Add(BuildHttpRouteNode(route, parents, rules));

            foreach (var parent in parents.Where(p => p.Kind == "Gateway").DistinctBy(p => (p.Namespace, p.Name)))
            {
                if (!gateways.Any(g => g.Metadata.Name == parent.Name && g.Metadata.NamespaceProperty == parent.Namespace))
                    continue;

                edges.Add(new KubeEdge(IdBuilder.Namespaced("gateway", parent.Namespace, parent.Name), routeId, "routes"));
            }

            AddRoutesToServices(routeId, rules.SelectMany(r => r.Backends));
        }

        return new KubeGraph(nodes, edges);

        // Unlike an Ingress, these routes may name a Service in another namespace.
        void AddRoutesToServices(string routeId, IEnumerable<RouteBackendInfo> backends)
        {
            foreach (var backend in backends.Where(b => b.Kind == "Service").DistinctBy(b => (b.Namespace, b.Name)))
            {
                if (!services.Any(s => s.Metadata.Name == backend.Name && s.Metadata.NamespaceProperty == backend.Namespace))
                    continue;

                edges.Add(new KubeEdge(routeId, IdBuilder.Namespaced("service", backend.Namespace, backend.Name), "routes"));
            }
        }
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

    private static KubeNode BuildStatefulSetNode(V1StatefulSet sts, IReadOnlyList<V1PersistentVolumeClaim> pvcs)
    {
        var claimTemplates = (sts.Spec.VolumeClaimTemplates ?? new List<V1PersistentVolumeClaim>())
            .Select(t => new VolumeClaimTemplateInfo(
                t.Metadata.Name,
                StorageRequest(t.Spec),
                t.Spec?.StorageClassName,
                (t.Spec?.AccessModes ?? new List<string>()).ToList(),
                RelationshipResolver.FindTemplateClaims(sts, t.Metadata.Name, pvcs)
                    .Select(c => c.Metadata.Name)
                    .Order(StringComparer.Ordinal)
                    .ToList()))
            .ToList();

        return new KubeNode(
            Id("statefulset", sts.Metadata),
            "StatefulSet",
            sts.Metadata.Name,
            new StatefulSetNodeData(
                sts.Metadata.NamespaceProperty,
                sts.Spec.Replicas ?? 1,
                sts.Status?.ReadyReplicas ?? 0,
                sts.Status?.AvailableReplicas ?? 0,
                sts.Status?.UpdatedReplicas ?? 0,
                sts.Spec.ServiceName,
                sts.Spec.UpdateStrategy?.Type ?? "RollingUpdate",
                sts.Spec.PodManagementPolicy ?? "OrderedReady",
                MatchLabels(sts.Spec.Selector),
                Images(sts.Spec.Template),
                claimTemplates,
                Labels(sts.Metadata),
                Annotations(sts.Metadata)));
    }

    private static KubeNode BuildDaemonSetNode(V1DaemonSet ds) => new(
        Id("daemonset", ds.Metadata),
        "DaemonSet",
        ds.Metadata.Name,
        new DaemonSetNodeData(
            ds.Metadata.NamespaceProperty,
            ds.Status?.DesiredNumberScheduled ?? 0,
            ds.Status?.CurrentNumberScheduled ?? 0,
            ds.Status?.NumberReady ?? 0,
            ds.Status?.NumberAvailable ?? 0,
            ds.Status?.UpdatedNumberScheduled ?? 0,
            ds.Status?.NumberMisscheduled ?? 0,
            ds.Spec.UpdateStrategy?.Type ?? "RollingUpdate",
            MatchLabels(ds.Spec.Selector),
            Images(ds.Spec.Template),
            Labels(ds.Metadata),
            Annotations(ds.Metadata)));

    private static KubeNode BuildJobNode(V1Job job, V1CronJob? owner)
    {
        bool Is(string conditionType) =>
            job.Status?.Conditions?.Any(c => c.Type == conditionType && c.Status == "True") ?? false;

        var active = job.Status?.Active ?? 0;
        var status =
            Is("Complete") ? "Complete"
            : Is("Failed") ? "Failed"
            : job.Spec.Suspend == true ? "Suspended"
            : active > 0 ? "Running"
            : "Pending";

        return new KubeNode(
            Id("job", job.Metadata),
            "Job",
            job.Metadata.Name,
            new JobNodeData(
                job.Metadata.NamespaceProperty,
                status,
                job.Spec.Completions,
                job.Spec.Parallelism ?? 1,
                active,
                job.Status?.Succeeded ?? 0,
                job.Status?.Failed ?? 0,
                job.Status?.StartTime,
                job.Status?.CompletionTime,
                owner?.Metadata.Name,
                Images(job.Spec.Template),
                Labels(job.Metadata),
                Annotations(job.Metadata)));
    }

    private static KubeNode BuildCronJobNode(V1CronJob cronJob) => new(
        Id("cronjob", cronJob.Metadata),
        "CronJob",
        cronJob.Metadata.Name,
        new CronJobNodeData(
            cronJob.Metadata.NamespaceProperty,
            cronJob.Spec.Schedule,
            cronJob.Spec.TimeZone,
            cronJob.Spec.Suspend ?? false,
            cronJob.Spec.ConcurrencyPolicy ?? "Allow",
            cronJob.Status?.Active?.Count ?? 0,
            cronJob.Status?.LastScheduleTime,
            cronJob.Status?.LastSuccessfulTime,
            Images(cronJob.Spec.JobTemplate?.Spec?.Template),
            Labels(cronJob.Metadata),
            Annotations(cronJob.Metadata)));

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

        var volumeMounts = RelationshipResolver.AllContainers(pod.Spec)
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

    private static KubeNode BuildIngressRouteNode(IngressRoute route, IReadOnlyList<IngressRouteRuleInfo> rules) => new(
        Id("ingressroute", route.Metadata),
        "IngressRoute",
        route.Metadata.Name,
        new IngressRouteNodeData(
            route.Metadata.NamespaceProperty,
            (route.Spec?.EntryPoints ?? []).ToList(),
            rules,
            route.Spec?.Tls?.SecretName,
            route.Spec?.Tls?.CertResolver,
            Labels(route.Metadata),
            Annotations(route.Metadata)));

    private static KubeNode BuildGatewayNode(Gateway gateway)
    {
        var programmed = gateway.Status?.Conditions?.FirstOrDefault(c => c.Type == "Programmed")?.Status;

        return new KubeNode(
            Id("gateway", gateway.Metadata),
            "Gateway",
            gateway.Metadata.Name,
            new GatewayNodeData(
                gateway.Metadata.NamespaceProperty,
                gateway.Spec?.GatewayClassName,
                (gateway.Spec?.Listeners ?? [])
                    .Select(l => new GatewayListenerInfo(l.Name, l.Port, l.Protocol ?? "HTTP", l.Hostname))
                    .ToList(),
                (gateway.Status?.Addresses ?? []).Select(a => a.Value).Where(v => v is not null).Select(v => v!).ToList(),
                programmed is null ? null : programmed == "True",
                Labels(gateway.Metadata),
                Annotations(gateway.Metadata)));
    }

    private static KubeNode BuildHttpRouteNode(
        HttpRoute route, IReadOnlyList<HttpRouteParentInfo> parents, IReadOnlyList<HttpRouteRuleInfo> rules) => new(
        Id("httproute", route.Metadata),
        "HTTPRoute",
        route.Metadata.Name,
        new HttpRouteNodeData(
            route.Metadata.NamespaceProperty,
            (route.Spec?.Hostnames ?? []).ToList(),
            parents,
            rules,
            Labels(route.Metadata),
            Annotations(route.Metadata)));

    /// <summary>E.g. <c>PathPrefix /api</c> or <c>GET Exact /health</c>; a match without a path means every path.</summary>
    private static string DescribeMatch(HttpRouteMatch match)
    {
        var path = $"{match.Path?.Type ?? "PathPrefix"} {match.Path?.Value ?? "/"}";
        return match.Method is null ? path : $"{match.Method} {path}";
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
        var requested = StorageRequest(pvc.Spec);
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

    private static KubeNode BuildPersistentVolumeNode(V1PersistentVolume pv, IReadOnlyList<V1StorageClass> storageClasses)
    {
        var spec = pv.Spec;
        var capacity = spec?.Capacity is { } c && c.TryGetValue("storage", out var quantity) ? quantity.ToString() : null;
        var className = string.IsNullOrEmpty(spec?.StorageClassName) ? null : spec.StorageClassName;
        var storageClass = className is null ? null : storageClasses.FirstOrDefault(sc => sc.Metadata.Name == className);
        var (sourceType, sourceDetails) = DescribeSource(spec);

        return new KubeNode(
            IdBuilder.ClusterScoped("persistentvolume", pv.Metadata.Name),
            "PersistentVolume",
            pv.Metadata.Name,
            new PersistentVolumeNodeData(
                pv.Status?.Phase ?? "Unknown",
                capacity,
                (spec?.AccessModes ?? []).ToList(),
                spec?.PersistentVolumeReclaimPolicy ?? "Retain",
                spec?.VolumeMode ?? "Filesystem",
                className,
                storageClass is null
                    ? null
                    : new StorageClassInfo(
                        storageClass.Provisioner,
                        storageClass.ReclaimPolicy ?? "Delete",
                        storageClass.VolumeBindingMode ?? "Immediate",
                        storageClass.AllowVolumeExpansion ?? false,
                        storageClass.Metadata.Annotations?.TryGetValue("storageclass.kubernetes.io/is-default-class", out var isDefault) == true
                            && isDefault == "true"),
                sourceType,
                sourceDetails,
                spec?.ClaimRef?.NamespaceProperty,
                spec?.ClaimRef?.Name,
                RelationshipResolver.ScanPinnedNodeNames(pv).ToList(),
                Labels(pv.Metadata),
                Annotations(pv.Metadata)));
    }

    /// <summary>
    /// What backs a PersistentVolume, for the kinds of storage a homelab tends to run; any
    /// other volume plugin is reported as "Other" without details.
    /// </summary>
    private static (string Type, IReadOnlyDictionary<string, string> Details) DescribeSource(V1PersistentVolumeSpec? spec)
    {
        var details = new Dictionary<string, string>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) details[key] = value;
        }

        string type;
        if (spec?.Nfs is { } nfs)
        {
            type = "NFS";
            Add("server", nfs.Server);
            Add("path", nfs.Path);
        }
        else if (spec?.Csi is { } csi)
        {
            type = "CSI";
            Add("driver", csi.Driver);
            Add("volumeHandle", csi.VolumeHandle);
            Add("fsType", csi.FsType);
        }
        else if (spec?.HostPath is { } hostPath)
        {
            type = "HostPath";
            Add("path", hostPath.Path);
        }
        else if (spec?.Local is { } local)
        {
            type = "Local";
            Add("path", local.Path);
        }
        else if (spec?.Iscsi is { } iscsi)
        {
            type = "iSCSI";
            Add("targetPortal", iscsi.TargetPortal);
            Add("iqn", iscsi.Iqn);
            Add("lun", iscsi.Lun.ToString());
        }
        else
        {
            type = "Other";
        }

        return (type, details);
    }

    private static string Id(string kind, V1ObjectMeta meta) =>
        IdBuilder.Namespaced(kind, meta.NamespaceProperty, meta.Name);

    private static string? StorageRequest(V1PersistentVolumeClaimSpec? spec) =>
        spec?.Resources?.Requests is { } requests && requests.TryGetValue("storage", out var quantity)
            ? quantity.ToString()
            : null;

    private static IReadOnlyDictionary<string, string> MatchLabels(V1LabelSelector? selector) =>
        (IReadOnlyDictionary<string, string>?)selector?.MatchLabels ?? new Dictionary<string, string>();

    private static IReadOnlyList<string> Images(V1PodTemplateSpec? template) =>
        (template?.Spec?.Containers ?? new List<V1Container>()).Select(c => c.Image).Distinct().ToList();

    private static IReadOnlyDictionary<string, string> Labels(V1ObjectMeta meta) =>
        (IReadOnlyDictionary<string, string>?)meta.Labels ?? new Dictionary<string, string>();

    private static IReadOnlyDictionary<string, string> Annotations(V1ObjectMeta meta) =>
        (IReadOnlyDictionary<string, string>?)meta.Annotations ?? new Dictionary<string, string>();
}
