using System.Text.Json.Serialization;

namespace KubeVisualizer.Api.Kubernetes.CustomResources;

/// <summary>Gateway API's <c>gateway.networking.k8s.io/v1</c> Gateway.</summary>
public class Gateway : CustomResource<GatewaySpec>
{
    public const string Group = "gateway.networking.k8s.io";
    public const string Version = "v1";
    public const string Plural = "gateways";

    [JsonPropertyName("status")]
    public GatewayStatus? Status { get; set; }
}

public class GatewaySpec
{
    [JsonPropertyName("gatewayClassName")]
    public string? GatewayClassName { get; set; }

    [JsonPropertyName("listeners")]
    public IList<GatewayListener>? Listeners { get; set; }
}

public class GatewayListener
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = null!;

    [JsonPropertyName("hostname")]
    public string? Hostname { get; set; }

    [JsonPropertyName("port")]
    public int Port { get; set; }

    [JsonPropertyName("protocol")]
    public string? Protocol { get; set; }
}

public class GatewayStatus
{
    [JsonPropertyName("addresses")]
    public IList<GatewayAddress>? Addresses { get; set; }

    [JsonPropertyName("conditions")]
    public IList<GatewayCondition>? Conditions { get; set; }
}

public class GatewayCondition
{
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }
}

public class GatewayAddress
{
    [JsonPropertyName("value")]
    public string? Value { get; set; }
}

/// <summary>Gateway API's <c>gateway.networking.k8s.io/v1</c> HTTPRoute.</summary>
public class HttpRoute : CustomResource<HttpRouteSpec>
{
    public const string Group = Gateway.Group;
    public const string Version = "v1";
    public const string Plural = "httproutes";
}

public class HttpRouteSpec
{
    [JsonPropertyName("parentRefs")]
    public IList<GatewayApiReference>? ParentRefs { get; set; }

    [JsonPropertyName("hostnames")]
    public IList<string>? Hostnames { get; set; }

    [JsonPropertyName("rules")]
    public IList<HttpRouteRule>? Rules { get; set; }
}

/// <summary>
/// A parentRef or backendRef. Group and kind default to a Gateway for parents and to a
/// core Service for backends, the namespace to the route's own.
/// </summary>
public class GatewayApiReference
{
    [JsonPropertyName("group")]
    public string? Group { get; set; }

    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("namespace")]
    public string? Namespace { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = null!;

    /// <summary>parentRefs only: the Gateway listener the route attaches to.</summary>
    [JsonPropertyName("sectionName")]
    public string? SectionName { get; set; }

    /// <summary>backendRefs only.</summary>
    [JsonPropertyName("port")]
    public int? Port { get; set; }

    /// <summary>backendRefs only.</summary>
    [JsonPropertyName("weight")]
    public int? Weight { get; set; }
}

public class HttpRouteRule
{
    [JsonPropertyName("matches")]
    public IList<HttpRouteMatch>? Matches { get; set; }

    [JsonPropertyName("backendRefs")]
    public IList<GatewayApiReference>? BackendRefs { get; set; }
}

public class HttpRouteMatch
{
    [JsonPropertyName("path")]
    public HttpRoutePathMatch? Path { get; set; }

    [JsonPropertyName("method")]
    public string? Method { get; set; }
}

public class HttpRoutePathMatch
{
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("value")]
    public string? Value { get; set; }
}
