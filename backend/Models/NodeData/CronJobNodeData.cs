namespace KubeVisualizer.Api.Models.NodeData;

public record CronJobNodeData(
    string Namespace,
    string Schedule,
    string? TimeZone,
    bool Suspended,
    string ConcurrencyPolicy,
    int ActiveJobs,
    DateTime? LastScheduleTime,
    DateTime? LastSuccessfulTime,
    IReadOnlyList<string> Images,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);
