using System.Text.Json.Serialization;
using k8s;
using k8s.Models;

namespace KubeVisualizer.Api.Kubernetes.CustomResources;

/// <summary>
/// Base for the few third-party kinds (Traefik, Gateway API) the graph shows. The
/// Kubernetes client has no models for them, so these are hand-written and hold only the
/// fields GraphBuilder reads - everything else in the object is ignored on deserialization.
/// </summary>
public abstract class CustomResource<TSpec> : IKubernetesObject<V1ObjectMeta>, ISpec<TSpec>
{
    [JsonPropertyName("apiVersion")]
    public string ApiVersion { get; set; } = null!;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = null!;

    [JsonPropertyName("metadata")]
    public V1ObjectMeta Metadata { get; set; } = null!;

    [JsonPropertyName("spec")]
    public TSpec Spec { get; set; } = default!;
}

/// <summary>The list envelope the API server wraps custom resources in.</summary>
public class CustomResourceList<TItem> : IItems<TItem>, IMetadata<V1ListMeta>
{
    [JsonPropertyName("metadata")]
    public V1ListMeta Metadata { get; set; } = null!;

    [JsonPropertyName("items")]
    public IList<TItem> Items { get; set; } = [];
}
