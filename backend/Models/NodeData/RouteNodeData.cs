namespace KubeVisualizer.Api.Models.NodeData;

/// <summary>
/// Where a route sends traffic. <paramref name="Kind"/> is usually <c>Service</c>; other
/// kinds (e.g. a TraefikService) are listed here but get no edge, as they are no graph nodes.
/// </summary>
public record RouteBackendInfo(string Kind, string Namespace, string Name, string? Port, int? Weight);

/// <summary>Traefik IngressRoute (<c>traefik.io/v1alpha1</c>).</summary>
public record IngressRouteNodeData(
    string Namespace,
    IReadOnlyList<string> EntryPoints,
    IReadOnlyList<IngressRouteRuleInfo> Routes,
    string? TlsSecretName,
    string? TlsCertResolver,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);

public record IngressRouteRuleInfo(
    string? Match,
    int? Priority,
    IReadOnlyList<RouteBackendInfo> Services,
    IReadOnlyList<string> Middlewares);

/// <summary>Gateway API Gateway (<c>gateway.networking.k8s.io/v1</c>).</summary>
/// <param name="Programmed">The Gateway's Programmed condition; null while its controller has not reported one.</param>
public record GatewayNodeData(
    string Namespace,
    string? GatewayClassName,
    IReadOnlyList<GatewayListenerInfo> Listeners,
    IReadOnlyList<string> Addresses,
    bool? Programmed,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);

public record GatewayListenerInfo(string Name, int Port, string Protocol, string? Hostname);

/// <summary>Gateway API HTTPRoute (<c>gateway.networking.k8s.io/v1</c>).</summary>
public record HttpRouteNodeData(
    string Namespace,
    IReadOnlyList<string> Hostnames,
    IReadOnlyList<HttpRouteParentInfo> Parents,
    IReadOnlyList<HttpRouteRuleInfo> Rules,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations);

public record HttpRouteParentInfo(string Kind, string Namespace, string Name, string? SectionName);

/// <param name="Matches">One entry per match, e.g. <c>PathPrefix /api</c> or <c>GET Exact /health</c>.</param>
public record HttpRouteRuleInfo(IReadOnlyList<string> Matches, IReadOnlyList<RouteBackendInfo> Backends);
