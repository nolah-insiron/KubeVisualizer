using k8s;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Kubernetes.CustomResources;
using KubeVisualizer.Api.Models.NodeData;

namespace KubeVisualizer.Api.Tests;

/// <summary>
/// The Traefik and Gateway API models are hand-written, so nothing but these tests ties
/// their property names to the real manifests. Each one deserializes a list the way the
/// informer does (the Kubernetes client's own JSON settings) and checks what the graph
/// makes of it.
/// </summary>
public class CustomResourceTests
{
    [Fact]
    public void Ingress_route_list_is_read_as_the_api_server_returns_it()
    {
        var list = KubernetesJson.Deserialize<CustomResourceList<IngressRoute>>("""
            {
              "apiVersion": "traefik.io/v1alpha1",
              "kind": "IngressRouteList",
              "metadata": { "resourceVersion": "4711" },
              "items": [
                {
                  "apiVersion": "traefik.io/v1alpha1",
                  "kind": "IngressRoute",
                  "metadata": {
                    "name": "web", "namespace": "shop", "uid": "uid-1", "resourceVersion": "4700",
                    "labels": { "app": "web" }
                  },
                  "spec": {
                    "entryPoints": ["web", "websecure"],
                    "routes": [
                      {
                        "kind": "Rule",
                        "match": "Host(`shop.example.test`) && PathPrefix(`/api`)",
                        "priority": 20,
                        "middlewares": [{ "name": "strip-api" }],
                        "services": [
                          { "name": "api", "port": 8080, "weight": 3 },
                          { "name": "legacy", "namespace": "old", "port": "http", "kind": "Service" }
                        ]
                      }
                    ],
                    "tls": { "secretName": "shop-tls", "options": { "name": "ignored" } }
                  }
                }
              ]
            }
            """);

        Assert.Equal("4711", list.Metadata.ResourceVersion);
        var route = Assert.Single(list.Items);
        Assert.Equal(("web", "shop", "uid-1", "4700"), (route.Metadata.Name, route.Metadata.NamespaceProperty, route.Metadata.Uid, route.Metadata.ResourceVersion));

        var data = Assert.IsType<IngressRouteNodeData>(Assert.Single(GraphBuilder.Build(K8s.Snapshot(route)).Nodes).Data);
        Assert.Equal(["web", "websecure"], data.EntryPoints);
        Assert.Equal("shop-tls", data.TlsSecretName);
        Assert.Equal(new Dictionary<string, string> { ["app"] = "web" }, data.Labels);
        var rule = Assert.Single(data.Routes);
        Assert.Equal(("Host(`shop.example.test`) && PathPrefix(`/api`)", 20), (rule.Match, rule.Priority));
        Assert.Equal(["strip-api"], rule.Middlewares);
        // The port is a number or a name; both arrive as text.
        Assert.Equal(
            [new RouteBackendInfo("Service", "shop", "api", "8080", 3), new RouteBackendInfo("Service", "old", "legacy", "http", null)],
            rule.Services);
    }

    [Fact]
    public void Gateway_and_http_route_are_read_as_the_api_server_returns_them()
    {
        var gateway = KubernetesJson.Deserialize<Gateway>("""
            {
              "apiVersion": "gateway.networking.k8s.io/v1",
              "kind": "Gateway",
              "metadata": { "name": "public", "namespace": "infra", "uid": "uid-gw" },
              "spec": {
                "gatewayClassName": "traefik",
                "listeners": [
                  { "name": "websecure", "port": 8443, "protocol": "HTTPS", "hostname": "*.example.test",
                    "allowedRoutes": { "namespaces": { "from": "All" } } }
                ]
              },
              "status": {
                "addresses": [{ "type": "IPAddress", "value": "192.168.1.240" }],
                "conditions": [
                  { "type": "Programmed", "status": "True", "reason": "Programmed", "lastTransitionTime": "2026-12-16T10:00:00Z" }
                ]
              }
            }
            """);
        var route = KubernetesJson.Deserialize<HttpRoute>("""
            {
              "apiVersion": "gateway.networking.k8s.io/v1",
              "kind": "HTTPRoute",
              "metadata": { "name": "web", "namespace": "shop", "uid": "uid-route" },
              "spec": {
                "parentRefs": [
                  { "group": "gateway.networking.k8s.io", "kind": "Gateway", "name": "public", "namespace": "infra", "sectionName": "websecure" }
                ],
                "hostnames": ["shop.example.test"],
                "rules": [
                  {
                    "matches": [{ "path": { "type": "PathPrefix", "value": "/api" }, "method": "GET" }],
                    "backendRefs": [{ "group": "", "kind": "Service", "name": "api", "port": 8080, "weight": 1 }]
                  }
                ]
              }
            }
            """);

        var graph = GraphBuilder.Build(K8s.Snapshot(gateway, route, K8s.Service("api")));

        Assert.Equal(
            ["gateway/infra/public->httproute/shop/web", "httproute/shop/web->service/shop/api"],
            graph.Edges.Select(e => $"{e.Source}->{e.Target}").Order(StringComparer.Ordinal));

        var gatewayData = Assert.IsType<GatewayNodeData>(graph.Nodes.Single(n => n.Type == "Gateway").Data);
        Assert.Equal([new GatewayListenerInfo("websecure", 8443, "HTTPS", "*.example.test")], gatewayData.Listeners);
        Assert.Equal(["192.168.1.240"], gatewayData.Addresses);
        Assert.True(gatewayData.Programmed);

        var routeData = Assert.IsType<HttpRouteNodeData>(graph.Nodes.Single(n => n.Type == "HTTPRoute").Data);
        Assert.Equal([new HttpRouteParentInfo("Gateway", "infra", "public", "websecure")], routeData.Parents);
        Assert.Equal(["GET PathPrefix /api"], routeData.Rules[0].Matches);
        Assert.Equal([new RouteBackendInfo("Service", "shop", "api", "8080", 1)], routeData.Rules[0].Backends);
    }
}
