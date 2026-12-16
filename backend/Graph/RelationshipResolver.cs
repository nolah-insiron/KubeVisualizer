using k8s;
using k8s.Models;
using KubeVisualizer.Api.Kubernetes.CustomResources;
using KubeVisualizer.Api.Models.NodeData;

namespace KubeVisualizer.Api.Graph;

/// <summary>
/// Pure, stateless helpers that compute Kubernetes relationships (owner references,
/// label-selector matching, config/secret/volume reference scanning) from plain
/// k8s client model objects. No I/O, no k8s API calls - just data in, data out.
/// </summary>
public static class RelationshipResolver
{
    public static bool MatchesSelector(IDictionary<string, string>? selector, IDictionary<string, string>? labels)
    {
        if (selector is null || selector.Count == 0) return false;
        if (labels is null) return false;
        foreach (var (key, value) in selector)
        {
            if (!labels.TryGetValue(key, out var labelValue) || labelValue != value) return false;
        }
        return true;
    }

    public static V1ReplicaSet? FindOwner(V1Pod pod, IEnumerable<V1ReplicaSet> replicaSets) =>
        FindOwner(pod.Metadata, "ReplicaSet", replicaSets);

    public static V1StatefulSet? FindOwner(V1Pod pod, IEnumerable<V1StatefulSet> statefulSets) =>
        FindOwner(pod.Metadata, "StatefulSet", statefulSets);

    public static V1DaemonSet? FindOwner(V1Pod pod, IEnumerable<V1DaemonSet> daemonSets) =>
        FindOwner(pod.Metadata, "DaemonSet", daemonSets);

    public static V1Job? FindOwner(V1Pod pod, IEnumerable<V1Job> jobs) =>
        FindOwner(pod.Metadata, "Job", jobs);

    public static V1Deployment? FindOwner(V1ReplicaSet replicaSet, IEnumerable<V1Deployment> deployments) =>
        FindOwner(replicaSet.Metadata, "Deployment", deployments);

    public static V1CronJob? FindOwner(V1Job job, IEnumerable<V1CronJob> cronJobs) =>
        FindOwner(job.Metadata, "CronJob", cronJobs);

    /// <summary>
    /// Follows the child's ownerReference of the given kind to the owner object. Matched
    /// by UID, not name: an owner deleted and recreated under the same name is a
    /// different object, which does not own the old one's children.
    /// </summary>
    private static TOwner? FindOwner<TOwner>(V1ObjectMeta child, string ownerKind, IEnumerable<TOwner> candidates)
        where TOwner : class, IMetadata<V1ObjectMeta>
    {
        var ownerUid = child.OwnerReferences?.FirstOrDefault(o => o.Kind == ownerKind)?.Uid;
        if (ownerUid is null) return null;
        return candidates.FirstOrDefault(c => c.Metadata.Uid == ownerUid);
    }

    /// <summary>
    /// The PVCs a StatefulSet's controller created from one of its volumeClaimTemplates:
    /// <c>{template}-{statefulset}-{ordinal}</c> in the set's namespace. They carry no
    /// ownerReference by default, so the name is the only link.
    /// </summary>
    public static IEnumerable<V1PersistentVolumeClaim> FindTemplateClaims(
        V1StatefulSet statefulSet, string templateName, IEnumerable<V1PersistentVolumeClaim> claims)
    {
        var prefix = $"{templateName}-{statefulSet.Metadata.Name}-";
        return claims.Where(c =>
            c.Metadata.NamespaceProperty == statefulSet.Metadata.NamespaceProperty
            && c.Metadata.Name.StartsWith(prefix, StringComparison.Ordinal)
            && c.Metadata.Name.Length > prefix.Length
            && c.Metadata.Name[prefix.Length..].All(char.IsAsciiDigit));
    }

    /// <summary>
    /// A Deployment-owned ReplicaSet's <c>deployment.kubernetes.io/revision</c>, set by the
    /// Deployment controller; 0 when it is missing or not a number.
    /// </summary>
    public static long DeploymentRevision(V1ReplicaSet replicaSet) =>
        replicaSet.Metadata.Annotations?.TryGetValue("deployment.kubernetes.io/revision", out var value) == true
        && long.TryParse(value, out var revision)
            ? revision
            : 0;

    /// <summary>
    /// Init containers (native sidecars included - they are init containers with
    /// <c>restartPolicy: Always</c>) followed by the regular containers. A migration
    /// init container may be the only user of a Secret, or the only writer of an emptyDir.
    /// </summary>
    public static IEnumerable<V1Container> AllContainers(V1PodSpec spec) =>
        (spec.InitContainers ?? []).Concat(spec.Containers ?? []);

    public static IEnumerable<ConfigReference> ScanConfigReferences(V1PodSpec spec)
    {
        foreach (var container in AllContainers(spec))
        {
            if (container.EnvFrom is not null)
            {
                foreach (var envFrom in container.EnvFrom)
                {
                    if (envFrom.ConfigMapRef?.Name is { } cmName)
                        yield return new ConfigReference("ConfigMap", cmName, null, "envFrom");
                    if (envFrom.SecretRef?.Name is { } secretName)
                        yield return new ConfigReference("Secret", secretName, null, "envFrom");
                }
            }

            if (container.Env is not null)
            {
                foreach (var env in container.Env)
                {
                    if (env.ValueFrom?.ConfigMapKeyRef is { } cmKeyRef)
                        yield return new ConfigReference("ConfigMap", cmKeyRef.Name, cmKeyRef.Key, "env");
                    if (env.ValueFrom?.SecretKeyRef is { } secretKeyRef)
                        yield return new ConfigReference("Secret", secretKeyRef.Name, secretKeyRef.Key, "env");
                }
            }
        }

        if (spec.Volumes is not null)
        {
            foreach (var volume in spec.Volumes)
            {
                if (volume.ConfigMap?.Name is { } cmVolName)
                    yield return new ConfigReference("ConfigMap", cmVolName, null, "volume");
                if (volume.Secret?.SecretName is { } secretVolName)
                    yield return new ConfigReference("Secret", secretVolName, null, "volume");
            }
        }
    }

    /// <summary>
    /// Volumes that aren't already covered by a ConfigMap/Secret "references" edge or a
    /// PersistentVolumeClaim "mounts" edge (EmptyDir, HostPath, etc.) - these get their
    /// own synthetic Volume node, since there's no real k8s resource behind them.
    /// </summary>
    public static IEnumerable<(V1Volume Volume, string Type, string? SourceName)> ScanStandaloneVolumes(V1PodSpec spec)
    {
        if (spec.Volumes is null) yield break;
        foreach (var volume in spec.Volumes)
        {
            if (volume.ConfigMap is not null || volume.Secret is not null || volume.PersistentVolumeClaim is not null) continue;
            if (volume.EmptyDir is not null)
                yield return (volume, "EmptyDir", null);
            else if (volume.HostPath is not null)
                yield return (volume, "HostPath", volume.HostPath.Path);
        }
    }

    /// <summary>
    /// PersistentVolumeClaim-backed volumes, which get a "mounts" edge straight to the real
    /// PVC node. A generic ephemeral volume counts too: Kubernetes creates its claim as
    /// <c>{pod}-{volume}</c> and deletes it with the pod.
    /// </summary>
    public static IEnumerable<string> ScanPersistentVolumeClaimNames(V1PodSpec spec, string podName) =>
        (spec.Volumes ?? new List<V1Volume>())
            .Select(v => v.PersistentVolumeClaim?.ClaimName ?? (v.Ephemeral is not null ? $"{podName}-{v.Name}" : null))
            .OfType<string>()
            .Distinct();

    /// <summary>
    /// The PersistentVolume a claim is bound to: the one <c>spec.volumeName</c> names,
    /// unless that volume's claimRef says it belongs to a different claim - another one,
    /// or an earlier claim of the same name (same namespace and name, different UID),
    /// which is what a Released volume still points at after its claim was recreated.
    /// </summary>
    public static V1PersistentVolume? FindBoundVolume(V1PersistentVolumeClaim claim, IEnumerable<V1PersistentVolume> volumes)
    {
        var volumeName = claim.Spec?.VolumeName;
        if (string.IsNullOrEmpty(volumeName)) return null;

        var volume = volumes.FirstOrDefault(v => v.Metadata.Name == volumeName);
        if (volume?.Spec?.ClaimRef is not { } claimRef) return volume;

        var sameClaim = claimRef.NamespaceProperty == claim.Metadata.NamespaceProperty
            && claimRef.Name == claim.Metadata.Name
            && (string.IsNullOrEmpty(claimRef.Uid) || claimRef.Uid == claim.Metadata.Uid);
        return sameClaim ? volume : null;
    }

    /// <summary>
    /// The nodes a PersistentVolume's required node affinity pins it to by name
    /// (<c>kubernetes.io/hostname In [...]</c> or a <c>metadata.name</c> field match) - how
    /// local-path, Longhorn-local and other node-local volumes say where the data lives.
    /// </summary>
    public static IEnumerable<string> ScanPinnedNodeNames(V1PersistentVolume volume) =>
        (volume.Spec?.NodeAffinity?.Required?.NodeSelectorTerms ?? [])
            .SelectMany(term =>
                (term.MatchExpressions ?? []).Where(e => e.Key == "kubernetes.io/hostname")
                    .Concat((term.MatchFields ?? []).Where(f => f.Key == "metadata.name")))
            .Where(requirement => requirement.OperatorProperty == "In")
            .SelectMany(requirement => requirement.Values ?? [])
            .Distinct();

    public static IEnumerable<string> MountingContainers(V1PodSpec spec, string volumeName) =>
        AllContainers(spec)
            .Where(c => c.VolumeMounts?.Any(vm => vm.Name == volumeName) == true)
            .Select(c => c.Name);

    /// <summary>
    /// What one route of a Traefik IngressRoute sends traffic to, in the order written. A
    /// service without a namespace is in the route's own; without a kind it is a
    /// Kubernetes Service (the alternative, TraefikService, is Traefik's own object).
    /// </summary>
    public static IEnumerable<RouteBackendInfo> ScanBackends(IngressRoute route, IngressRouteRule rule) =>
        (rule.Services ?? []).Select(s => new RouteBackendInfo(
            string.IsNullOrEmpty(s.Kind) ? "Service" : s.Kind,
            string.IsNullOrEmpty(s.Namespace) ? route.Metadata.NamespaceProperty : s.Namespace,
            s.Name,
            s.Port?.ToString(),
            s.Weight));

    /// <summary>
    /// What one rule of a Gateway API HTTPRoute sends traffic to. A backendRef defaults to
    /// a core Service in the route's own namespace; a backend of another API group (a mesh
    /// or cloud backend) is reported as <c>Kind.group</c>, so it is never taken for a Service.
    /// </summary>
    public static IEnumerable<RouteBackendInfo> ScanBackends(HttpRoute route, HttpRouteRule rule) =>
        (rule.BackendRefs ?? []).Select(b => new RouteBackendInfo(
            QualifiedKind(b.Kind, b.Group, defaultKind: "Service", defaultGroup: ""),
            string.IsNullOrEmpty(b.Namespace) ? route.Metadata.NamespaceProperty : b.Namespace,
            b.Name,
            b.Port?.ToString(),
            b.Weight));

    /// <summary>
    /// What an HTTPRoute attaches to. A parentRef defaults to a Gateway in the route's own
    /// namespace; any other parent (e.g. a Service, for a mesh) is reported as
    /// <c>Kind.group</c>, so it is never taken for a Gateway.
    /// </summary>
    public static IEnumerable<HttpRouteParentInfo> ScanParents(HttpRoute route) =>
        (route.Spec?.ParentRefs ?? []).Select(p => new HttpRouteParentInfo(
            QualifiedKind(p.Kind, p.Group, defaultKind: "Gateway", defaultGroup: Gateway.Group),
            string.IsNullOrEmpty(p.Namespace) ? route.Metadata.NamespaceProperty : p.Namespace,
            p.Name,
            p.SectionName));

    /// <summary>The bare kind when it is in the reference's default API group, <c>Kind.group</c> otherwise.</summary>
    private static string QualifiedKind(string? kind, string? group, string defaultKind, string defaultGroup)
    {
        kind = string.IsNullOrEmpty(kind) ? defaultKind : kind;
        group ??= defaultGroup;
        return group == defaultGroup ? kind : $"{kind}.{(group.Length == 0 ? "core" : group)}";
    }

    /// <summary>Resolves a Service's targetPort (numeric or named) against a selected pod's container ports.</summary>
    public static (int? ContainerPort, string? ContainerName) ResolveTargetPort(V1ServicePort port, V1Pod pod)
    {
        var targetPortStr = port.TargetPort?.ToString();
        if (int.TryParse(targetPortStr, out var numericPort))
        {
            var container = pod.Spec.Containers.FirstOrDefault(c =>
                c.Ports?.Any(p => p.ContainerPort == numericPort) == true);
            return (numericPort, container?.Name);
        }

        if (!string.IsNullOrEmpty(targetPortStr))
        {
            foreach (var container in pod.Spec.Containers)
            {
                var match = container.Ports?.FirstOrDefault(p => p.Name == targetPortStr);
                if (match is not null) return (match.ContainerPort, container.Name);
            }
        }

        return (null, null);
    }
}
