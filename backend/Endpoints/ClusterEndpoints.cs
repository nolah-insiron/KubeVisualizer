using System.Text;
using k8s;
using k8s.Autorest;
using KubeVisualizer.Api.Features;
using KubeVisualizer.Api.Graph;

namespace KubeVisualizer.Api.Endpoints;

public static class ClusterEndpoints
{
    public static void MapClusterEndpoints(this IEndpointRouteBuilder app, FeatureFlags features)
    {
        app.MapGet("/api/cluster", (GraphCache cache) => Results.Ok(cache.Current));

        app.MapGet("/api/namespaces", (ClusterSnapshot snapshot) =>
        {
            var result = snapshot.Namespaces.Values
                .Select(ns => new
                {
                    name = ns.Metadata.Name,
                    podCount = snapshot.Pods.Values.Count(p => p.Metadata.NamespaceProperty == ns.Metadata.Name),
                })
                .OrderBy(n => n.name);
            return Results.Ok(result);
        });

        app.MapGet("/api/namespaces/{ns}/graph", (string ns, GraphCache cache) =>
        {
            var graph = cache.Current;

            bool BelongsToNamespace(Models.KubeNode n)
            {
                if (n.Type == "Namespace") return n.Name == ns;
                // Every namespaced kind's data record has a Namespace; cluster-scoped
                // kinds (Node) have none and are always included.
                var namespaceProp = n.Data.GetType().GetProperty("Namespace");
                return namespaceProp is null || namespaceProp.GetValue(n.Data) as string == ns;
            }

            var nodes = graph.Nodes.Where(BelongsToNamespace).ToList();
            var nodeIds = nodes.Select(n => n.Id).ToHashSet();
            var edges = graph.Edges.Where(e => nodeIds.Contains(e.Source) && nodeIds.Contains(e.Target)).ToList();

            return Results.Ok(new Models.KubeGraph(nodes, edges));
        });

        app.MapGet("/api/resources/{kind}/{ns}/{name}", (string kind, string ns, string name, GraphCache cache) =>
        {
            var id = ns == "_" ? $"{kind}/{name}" : $"{kind}/{ns}/{name}";
            var node = cache.Current.Nodes.FirstOrDefault(n => n.Id == id);
            return node is not null ? Results.Ok(node) : Results.NotFound();
        });

        // Optional features the UI adapts to (e.g. whether to offer the "Reveal" button).
        app.MapGet("/api/features", () => Results.Ok(features));

        // The only endpoint that ever returns secret values, and only when
        // Features:SecretReveal is on. Off (the default), it is not mapped at all: the path
        // answers 404 and nothing in the app reads a Secret's values from the cluster.
        if (!features.SecretReveal) return;

        // Never included in the graph payload or GraphBuilder output - only reachable via
        // an explicit user action (the "Reveal" button), decoding straight from the live
        // cluster on demand.
        app.MapGet("/api/resources/secret/{ns}/{name}/reveal", async (string ns, string name, IKubernetes client) =>
        {
            try
            {
                var secret = await client.CoreV1.ReadNamespacedSecretAsync(name, ns);
                var values = (secret.Data ?? new Dictionary<string, byte[]>())
                    .ToDictionary(kv => kv.Key, kv => Encoding.UTF8.GetString(kv.Value));
                return Results.Ok(new { keys = values });
            }
            catch (HttpOperationException ex) when (ex.Response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return Results.NotFound();
            }
        });
    }
}
