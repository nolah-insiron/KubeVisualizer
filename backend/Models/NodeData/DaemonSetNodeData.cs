namespace KubeVisualizer.Api.Models.NodeData;

public record DaemonSetNodeData(
    string Namespace,
    int DesiredScheduled,
    int CurrentScheduled,
    int Ready,
    int Available,
    int UpToDate,
    int Misscheduled,
    string UpdateStrategy,
    IReadOnlyDictionary<string, string> Selector,
    IReadOnlyList<string> Images,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);
