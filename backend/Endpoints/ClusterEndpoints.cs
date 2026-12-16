using System.Text;
using k8s;
using k8s.Autorest;
using KubeVisualizer.Api.Graph;

namespace KubeVisualizer.Api.Endpoints;

public static class ClusterEndpoints
{
    public static void MapClusterEndpoints(this WebApplication app)
    {
        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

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
            var namespacedTypes = new HashSet<string> { "Namespace", "Deployment", "ReplicaSet", "Pod", "Service", "Ingress", "ConfigMap", "Secret", "Volume", "PersistentVolumeClaim" };

            bool BelongsToNamespace(Models.KubeNode n)
            {
                if (!namespacedTypes.Contains(n.Type)) return true; // cluster-scoped, always included
                if (n.Type == "Namespace") return n.Name == ns;
                var namespaceProp = n.Data.GetType().GetProperty("Namespace")?.GetValue(n.Data) as string;
                return namespaceProp == ns;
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

        // The only endpoint that ever returns secret values. Never included in the graph
        // payload or GraphBuilder output - only reachable via an explicit user action
        // (the "Reveal" button), decoding straight from the live cluster on demand.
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
