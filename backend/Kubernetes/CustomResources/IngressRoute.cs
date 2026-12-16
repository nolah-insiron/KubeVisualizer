using System.Text.Json;
using System.Text.Json.Serialization;

namespace KubeVisualizer.Api.Kubernetes.CustomResources;

/// <summary>Traefik's <c>traefik.io/v1alpha1</c> IngressRoute (HTTP routers; k3s ships Traefik).</summary>
public class IngressRoute : CustomResource<IngressRouteSpec>
{
    public const string Group = "traefik.io";
    public const string Version = "v1alpha1";
    public const string Plural = "ingressroutes";
}

public class IngressRouteSpec
{
    [JsonPropertyName("entryPoints")]
    public IList<string>? EntryPoints { get; set; }

    [JsonPropertyName("routes")]
    public IList<IngressRouteRule>? Routes { get; set; }

    [JsonPropertyName("tls")]
    public IngressRouteTls? Tls { get; set; }
}

public class IngressRouteRule
{
    /// <summary>Traefik's rule expression, e.g. <c>Host(`a.example`) &amp;&amp; PathPrefix(`/api`)</c>.</summary>
    [JsonPropertyName("match")]
    public string? Match { get; set; }

    [JsonPropertyName("priority")]
    public int? Priority { get; set; }

    [JsonPropertyName("services")]
    public IList<IngressRouteService>? Services { get; set; }

    [JsonPropertyName("middlewares")]
    public IList<IngressRouteMiddleware>? Middlewares { get; set; }
}

public class IngressRouteService
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = null!;

    /// <summary>Defaults to the IngressRoute's own namespace.</summary>
    [JsonPropertyName("namespace")]
    public string? Namespace { get; set; }

    /// <summary><c>Service</c> (the default) or <c>TraefikService</c>, which is not a Kubernetes Service.</summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    /// <summary>A port number or a port name.</summary>
    [JsonPropertyName("port")]
    public JsonElement? Port { get; set; }

    [JsonPropertyName("weight")]
    public int? Weight { get; set; }
}

public class IngressRouteMiddleware
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = null!;

    [JsonPropertyName("namespace")]
    public string? Namespace { get; set; }
}

public class IngressRouteTls
{
    [JsonPropertyName("secretName")]
    public string? SecretName { get; set; }

    [JsonPropertyName("certResolver")]
    public string? CertResolver { get; set; }
}
