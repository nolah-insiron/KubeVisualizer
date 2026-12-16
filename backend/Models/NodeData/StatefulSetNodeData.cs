namespace KubeVisualizer.Api.Models.NodeData;

public record StatefulSetNodeData(
    string Namespace,
    int DesiredReplicas,
    int ReadyReplicas,
    int AvailableReplicas,
    int UpdatedReplicas,
    string? ServiceName,
    string UpdateStrategy,
    string PodManagementPolicy,
    IReadOnlyDictionary<string, string> Selector,
    IReadOnlyList<string> Images,
    IReadOnlyList<VolumeClaimTemplateInfo> VolumeClaimTemplates,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);

/// <summary>
/// One of a StatefulSet's volumeClaimTemplates, with the PVCs created from it so far
/// (<c>{template}-{statefulset}-{ordinal}</c>). Those outlive their pod, so a
/// scaled-down set still lists claims that no pod mounts any more.
/// </summary>
public record VolumeClaimTemplateInfo(
    string Name,
    string? RequestedStorage,
    string? StorageClassName,
    IReadOnlyList<string> AccessModes,
    IReadOnlyList<string> Claims);
