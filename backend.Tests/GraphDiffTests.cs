using k8s.Models;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Models;

namespace KubeVisualizer.Api.Tests;

public class GraphDiffTests
{
    /// <summary>
    /// The regression this class exists for: every rebuild creates fresh lists and
    /// dictionaries inside the node data, so comparing records with == would report the
    /// whole graph as changed on every debounce tick and re-push it over SignalR.
    /// </summary>
    [Fact]
    public void Rebuilding_an_unchanged_snapshot_produces_an_empty_delta()
    {
        var snapshot = SampleApp();

        var previous = GraphBuilder.Build(snapshot);
        var next = GraphBuilder.Build(snapshot);

        // Guard: the fixture really has what record equality trips over, plus edge payloads.
        var podBefore = previous.Nodes.Single(n => n.Id == "pod/shop/web-7d9-aaaaa");
        var podAfter = next.Nodes.Single(n => n.Id == "pod/shop/web-7d9-aaaaa");
        Assert.False(podBefore.Equals(podAfter));
        Assert.Contains(next.Edges, e => e.Data is not null);

        var delta = GraphDiff.Compute(previous, next);

        Assert.Empty(delta.NodesUpserted);
        Assert.Empty(delta.NodesRemoved);
        Assert.Empty(delta.EdgesUpserted);
        Assert.Empty(delta.EdgesRemoved);
        Assert.True(delta.IsEmpty);
    }

    [Fact]
    public void Changed_node_is_the_only_thing_upserted()
    {
        var snapshot = SampleApp();
        var previous = GraphBuilder.Build(snapshot);

        Pod(snapshot, "web-7d9-aaaaa").Status.Phase = "Failed";
        var delta = GraphDiff.Compute(previous, GraphBuilder.Build(snapshot));

        var upserted = Assert.Single(delta.NodesUpserted);
        Assert.Equal("pod/shop/web-7d9-aaaaa", upserted.Id);
        Assert.Empty(delta.NodesRemoved);
        Assert.Empty(delta.EdgesUpserted);
        Assert.Empty(delta.EdgesRemoved);
        Assert.False(delta.IsEmpty);
    }

    [Fact]
    public void Change_inside_a_nested_collection_is_detected()
    {
        var snapshot = SampleApp();
        var previous = GraphBuilder.Build(snapshot);

        // A watch event delivers a freshly deserialized object, so swap the dictionary
        // instead of mutating it: node data shares the label dictionary with the k8s
        // model, and an in-place edit would change the previous graph too.
        var pod = Pod(snapshot, "web-7d9-aaaaa");
        pod.Metadata.Labels = new Dictionary<string, string>(pod.Metadata.Labels) { ["version"] = "v2" };
        var delta = GraphDiff.Compute(previous, GraphBuilder.Build(snapshot));

        Assert.Equal(["pod/shop/web-7d9-aaaaa"], delta.NodesUpserted.Select(n => n.Id));
    }

    [Fact]
    public void Removed_pod_takes_its_node_and_edges_with_it()
    {
        var snapshot = SampleApp();
        var previous = GraphBuilder.Build(snapshot);

        Assert.True(snapshot.Pods.TryRemove(K8s.Uid("Pod", K8s.Ns, "web-7d9-bbbbb"), out _));
        var delta = GraphDiff.Compute(previous, GraphBuilder.Build(snapshot));

        // Its emptyDir volume is a synthetic node that only exists alongside the pod.
        Assert.Equal(
            ["pod/shop/web-7d9-bbbbb", "volume/shop/web-7d9-bbbbb-cache"],
            delta.NodesRemoved.Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                new EdgeKey("pod/shop/web-7d9-bbbbb", "configmap/shop/web-config", "references"),
                new EdgeKey("pod/shop/web-7d9-bbbbb", "node/worker-1", "scheduled-on"),
                new EdgeKey("pod/shop/web-7d9-bbbbb", "volume/shop/web-7d9-bbbbb-cache", "mounts"),
                new EdgeKey("replicaset/shop/web-7d9", "pod/shop/web-7d9-bbbbb", "owns"),
                new EdgeKey("service/shop/web", "pod/shop/web-7d9-bbbbb", "selects"),
            ],
            delta.EdgesRemoved.OrderBy(e => e.Source, StringComparer.Ordinal).ThenBy(e => e.Target, StringComparer.Ordinal));
        Assert.Empty(delta.NodesUpserted);
        Assert.Empty(delta.EdgesUpserted);
    }

    [Fact]
    public void Added_pod_brings_its_node_and_edges()
    {
        var snapshot = SampleApp();
        var previous = GraphBuilder.Build(snapshot);

        var replicaSet = snapshot.ReplicaSets[K8s.Uid("ReplicaSet", K8s.Ns, "web-7d9")];
        var added = K8s.Pod("web-7d9-ccccc", labels: new() { ["app"] = "web" }, owner: replicaSet);
        snapshot.Pods[added.Metadata.Uid] = added;
        var delta = GraphDiff.Compute(previous, GraphBuilder.Build(snapshot));

        Assert.Equal(["pod/shop/web-7d9-ccccc"], delta.NodesUpserted.Select(n => n.Id));
        Assert.Equal(
            [
                new EdgeKey("replicaset/shop/web-7d9", "pod/shop/web-7d9-ccccc", "owns"),
                new EdgeKey("service/shop/web", "pod/shop/web-7d9-ccccc", "selects"),
            ],
            delta.EdgesUpserted
                .Select(e => new EdgeKey(e.Source, e.Target, e.Relation))
                .OrderBy(e => e.Source, StringComparer.Ordinal));
        Assert.Empty(delta.NodesRemoved);
        Assert.Empty(delta.EdgesRemoved);
    }

    [Fact]
    public void Edge_whose_payload_changed_is_upserted()
    {
        var snapshot = SampleApp();
        var previous = GraphBuilder.Build(snapshot);

        snapshot.Services[K8s.Uid("Service", K8s.Ns, "web")].Spec.Ports[0].Port = 8000;
        var delta = GraphDiff.Compute(previous, GraphBuilder.Build(snapshot));

        Assert.Equal(["service/shop/web"], delta.NodesUpserted.Select(n => n.Id));
        Assert.Equal(
            ["pod/shop/web-7d9-aaaaa", "pod/shop/web-7d9-bbbbb"],
            delta.EdgesUpserted.Select(e => e.Target).Order(StringComparer.Ordinal));
        Assert.All(delta.EdgesUpserted, e => Assert.Equal(("service/shop/web", "selects"), (e.Source, e.Relation)));
        Assert.Empty(delta.EdgesRemoved);
    }

    [Fact]
    public void Edges_between_the_same_nodes_are_told_apart_by_relation()
    {
        var node = new KubeNode("pod/shop/a", "Pod", "a", new { });
        var previous = new KubeGraph([node], [new KubeEdge("pod/shop/a", "pod/shop/b", "owns"), new KubeEdge("pod/shop/a", "pod/shop/b", "selects")]);
        var next = new KubeGraph([node], [new KubeEdge("pod/shop/a", "pod/shop/b", "owns"), new KubeEdge("pod/shop/a", "pod/shop/b", "references")]);

        var delta = GraphDiff.Compute(previous, next);

        Assert.Equal([new KubeEdge("pod/shop/a", "pod/shop/b", "references")], delta.EdgesUpserted);
        Assert.Equal([new EdgeKey("pod/shop/a", "pod/shop/b", "selects")], delta.EdgesRemoved);
    }

    [Fact]
    public void Diff_from_an_empty_graph_upserts_everything()
    {
        var graph = GraphBuilder.Build(SampleApp());

        var delta = GraphDiff.Compute(new KubeGraph([], []), graph);

        Assert.Equal(graph.Nodes, delta.NodesUpserted);
        Assert.Equal(graph.Edges, delta.EdgesUpserted);
        Assert.Empty(delta.NodesRemoved);
        Assert.Empty(delta.EdgesRemoved);
    }

    private static V1Pod Pod(ClusterSnapshot snapshot, string name) => snapshot.Pods[K8s.Uid("Pod", K8s.Ns, name)];

    /// <summary>
    /// A small but complete app touching every relation: Ingress -> Service -> 2 Pods,
    /// Deployment -> ReplicaSet -> Pods, ConfigMap/Secret references, an emptyDir volume,
    /// a PVC mount and node scheduling.
    /// </summary>
    private static ClusterSnapshot SampleApp()
    {
        var deployment = K8s.Deployment("web", replicas: 2);
        var replicaSet = K8s.ReplicaSet("web-7d9", owner: deployment, created: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        V1Pod WebPod(string name) => K8s.Pod(
            name,
            labels: new() { ["app"] = "web", ["pod-template-hash"] = "7d9" },
            owner: replicaSet,
            nodeName: "worker-1",
            spec: new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                        Image = "nginx:1.29",
                        Ports = [K8s.Port(8080, "http")],
                        EnvFrom = [new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "web-config" } }],
                        VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/cache" }],
                    },
                ],
                Volumes = [new V1Volume { Name = "cache", EmptyDir = new V1EmptyDirVolumeSource() }],
            });

        var database = K8s.Pod("db-0", labels: new() { ["app"] = "db" }, nodeName: "worker-1", spec: new V1PodSpec
        {
            Containers =
            [
                new V1Container
                {
                    Name = "postgres",
                    Image = "postgres:18",
                    Env =
                    [
                        new V1EnvVar
                        {
                            Name = "POSTGRES_PASSWORD",
                            ValueFrom = new V1EnvVarSource { SecretKeyRef = new V1SecretKeySelector { Name = "db", Key = "password" } },
                        },
                    ],
                },
            ],
            Volumes = [new V1Volume { Name = "data", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "db-data" } }],
        });

        return K8s.Snapshot(
            K8s.Namespace("shop"),
            K8s.Node("worker-1"),
            deployment,
            replicaSet,
            WebPod("web-7d9-aaaaa"),
            WebPod("web-7d9-bbbbb"),
            database,
            K8s.Service("web", selector: new() { ["app"] = "web" }, ports: [new V1ServicePort { Name = "http", Port = 80, TargetPort = "http" }]),
            K8s.Ingress("web", backendServices: ["web"]),
            K8s.ConfigMap("web-config", keys: ["LOG_LEVEL"]),
            K8s.Secret("db", data: new() { ["password"] = [1, 2, 3] }),
            K8s.Pvc("db-data"));
    }
}
