namespace KubeVisualizer.Api.Models.NodeData;

/// <param name="Status">Complete, Failed, Suspended, Running or Pending - derived from the Job's conditions and active pod count.</param>
/// <param name="Completions">Null for a work-queue Job, which is done as soon as one pod succeeds.</param>
public record JobNodeData(
    string Namespace,
    string Status,
    int? Completions,
    int Parallelism,
    int Active,
    int Succeeded,
    int Failed,
    DateTime? StartTime,
    DateTime? CompletionTime,
    string? OwnerCronJob,
    IReadOnlyList<string> Images,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);
