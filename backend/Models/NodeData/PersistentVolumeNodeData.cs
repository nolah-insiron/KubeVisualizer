namespace KubeVisualizer.Api.Models.NodeData;

/// <summary>
/// A PersistentVolume (cluster-scoped, so no Namespace - the claim it is bound to has one).
/// </summary>
/// <param name="StorageClass">The PV's StorageClass object; null for a class-less PV or when that class no longer exists.</param>
/// <param name="SourceType">What backs the volume: NFS, HostPath, Local, CSI, iSCSI or Other.</param>
/// <param name="SourceDetails">Where exactly, e.g. server + path for NFS, driver + volumeHandle for CSI.</param>
/// <param name="NodeNames">The nodes the volume is pinned to by its node affinity (local and hostPath-style volumes).</param>
public record PersistentVolumeNodeData(
    string Phase,
    string? Capacity,
    IReadOnlyList<string> AccessModes,
    string ReclaimPolicy,
    string VolumeMode,
    string? StorageClassName,
    StorageClassInfo? StorageClass,
    string SourceType,
    IReadOnlyDictionary<string, string> SourceDetails,
    string? ClaimNamespace,
    string? ClaimName,
    IReadOnlyList<string> NodeNames,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);

public record StorageClassInfo(
    string Provisioner,
    string ReclaimPolicy,
    string VolumeBindingMode,
    bool AllowVolumeExpansion,
    bool IsDefault);
