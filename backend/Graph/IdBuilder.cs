namespace KubeVisualizer.Api.Graph;

/// <summary>
/// Builds stable, human-readable node IDs from kind/namespace/name rather than UID,
/// since the frontend cares about a resource's logical identity across rebuilds
/// (a Pod recreated with a new UID is still "the same slot" visually only if it
/// keeps the same name - which StatefulSet pods do; a ReplicaSet's replacement pods get a
/// new random suffix, so they show up as new nodes).
/// </summary>
public static class IdBuilder
{
    public static string Namespaced(string kind, string @namespace, string name) =>
        $"{kind}/{@namespace}/{name}";

    public static string ClusterScoped(string kind, string name) =>
        $"{kind}/{name}";

    /// <summary>
    /// A pod's emptyDir/hostPath volume, which has no k8s object (and so no name) of its
    /// own. Pod and volume name are separated by '/', which neither can contain - with
    /// '-' pod "web" + volume "cache-tmp" and pod "web-cache" + volume "tmp" collided.
    /// </summary>
    public static string PodVolume(string @namespace, string podName, string volumeName) =>
        $"volume/{@namespace}/{podName}/{volumeName}";
}
