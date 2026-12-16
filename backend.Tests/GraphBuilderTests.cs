using System.Text;
using System.Text.Json;
using k8s.Models;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Kubernetes.CustomResources;
using KubeVisualizer.Api.Models;
using KubeVisualizer.Api.Models.NodeData;

namespace KubeVisualizer.Api.Tests;

public class GraphBuilderTests
{
    [Fact]
    public void Empty_snapshot_builds_an_empty_graph()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot());

        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    /// <summary>The frontend picks node components and details panels by exactly these ids and type strings.</summary>
    [Fact]
    public void Every_kind_becomes_a_node_with_a_stable_id_and_type()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Namespace("shop"),
            K8s.Node("worker-1"),
            K8s.Deployment("web"),
            K8s.ReplicaSet("web-7d9"),
            K8s.StatefulSet("db"),
            K8s.DaemonSet("log-agent"),
            K8s.CronJob("backup"),
            K8s.Job("backup-29000000"),
            K8s.Pod("web-7d9-abcde"),
            K8s.Service("web"),
            K8s.Ingress("web"),
            K8s.IngressRoute("web"),
            K8s.Gateway("public"),
            K8s.HttpRoute("web"),
            K8s.ConfigMap("web-config"),
            K8s.Secret("web-secret"),
            K8s.Pvc("data"),
            K8s.Pv("pv-1"),
            // Only describes PersistentVolumes: no node of its own.
            K8s.StorageClass("local-path")));

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["namespace/shop"] = "Namespace",
                ["node/worker-1"] = "Node",
                ["deployment/shop/web"] = "Deployment",
                ["replicaset/shop/web-7d9"] = "ReplicaSet",
                ["statefulset/shop/db"] = "StatefulSet",
                ["daemonset/shop/log-agent"] = "DaemonSet",
                ["cronjob/shop/backup"] = "CronJob",
                ["job/shop/backup-29000000"] = "Job",
                ["pod/shop/web-7d9-abcde"] = "Pod",
                ["service/shop/web"] = "Service",
                ["ingress/shop/web"] = "Ingress",
                ["ingressroute/shop/web"] = "IngressRoute",
                ["gateway/shop/public"] = "Gateway",
                ["httproute/shop/web"] = "HTTPRoute",
                ["configmap/shop/web-config"] = "ConfigMap",
                ["secret/shop/web-secret"] = "Secret",
                ["persistentvolumeclaim/shop/data"] = "PersistentVolumeClaim",
                ["persistentvolume/pv-1"] = "PersistentVolume",
            },
            graph.Nodes.ToDictionary(n => n.Id, n => n.Type));
        Assert.Empty(graph.Edges);
    }

    // ---- Ownership ----

    [Fact]
    public void Deployment_owns_its_replica_sets_which_own_their_pods()
    {
        var deployment = K8s.Deployment("web");
        var replicaSet = K8s.ReplicaSet("web-7d9", owner: deployment);
        var graph = GraphBuilder.Build(K8s.Snapshot(
            deployment,
            replicaSet,
            K8s.Pod("web-7d9-aaaaa", owner: replicaSet),
            K8s.Pod("web-7d9-bbbbb", owner: replicaSet),
            K8s.ReplicaSet("orphan-rs"),
            K8s.Pod("standalone")));

        Assert.Equal(
            [
                new KubeEdge("deployment/shop/web", "replicaset/shop/web-7d9", "owns"),
                new KubeEdge("replicaset/shop/web-7d9", "pod/shop/web-7d9-aaaaa", "owns"),
                new KubeEdge("replicaset/shop/web-7d9", "pod/shop/web-7d9-bbbbb", "owns"),
            ],
            Sorted(graph.Edges));
        Assert.Equal("web", Data<ReplicaSetNodeData>(graph, "replicaset/shop/web-7d9").OwnerDeployment);
        Assert.Null(Data<ReplicaSetNodeData>(graph, "replicaset/shop/orphan-rs").OwnerDeployment);
    }

    /// <summary>Without revision annotations, creation time decides.</summary>
    [Fact]
    public void Deployment_reports_its_newest_replica_set_as_the_latest()
    {
        var web = K8s.Deployment("web");
        var api = K8s.Deployment("api");
        var graph = GraphBuilder.Build(K8s.Snapshot(
            web,
            api,
            K8s.ReplicaSet("web-old", owner: web, created: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            K8s.ReplicaSet("web-new", owner: web, created: new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)),
            K8s.ReplicaSet("web-mid", owner: web, created: new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
            // Newer than all of web's, but owned by nobody - must not be picked up.
            K8s.ReplicaSet("stray", created: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc))));

        Assert.Equal("web-new", Data<DeploymentNodeData>(graph, "deployment/shop/web").LatestReplicaSetName);
        Assert.Null(Data<DeploymentNodeData>(graph, "deployment/shop/api").LatestReplicaSetName);
    }

    /// <summary>
    /// #53: `kubectl rollout undo` scales the old ReplicaSet back up and gives it the next
    /// revision; no new ReplicaSet is created, so the newest one is no longer current.
    /// </summary>
    [Fact]
    public void Deployment_reports_the_highest_revision_as_the_latest_after_a_rollback()
    {
        var web = K8s.Deployment("web");
        var graph = GraphBuilder.Build(K8s.Snapshot(
            web,
            K8s.ReplicaSet("web-v1", owner: web, created: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), revision: 3),
            K8s.ReplicaSet("web-v2", owner: web, created: new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), revision: 2)));

        Assert.Equal("web-v1", Data<DeploymentNodeData>(graph, "deployment/shop/web").LatestReplicaSetName);
    }

    [Fact]
    public void Stateful_sets_daemon_sets_and_jobs_own_their_pods()
    {
        var statefulSet = K8s.StatefulSet("db");
        var daemonSet = K8s.DaemonSet("log-agent");
        var job = K8s.Job("migrate");
        var graph = GraphBuilder.Build(K8s.Snapshot(
            statefulSet,
            daemonSet,
            job,
            K8s.Pod("db-0", owner: statefulSet),
            K8s.Pod("db-1", owner: statefulSet),
            K8s.Pod("log-agent-x7k2p", owner: daemonSet),
            K8s.Pod("migrate-9zq4d", owner: job),
            // Its StatefulSet is gone from the snapshot (e.g. deleted with --cascade=orphan).
            K8s.Pod("orphan-0", owner: K8s.StatefulSet("orphan"))));

        Assert.Equal(
            [
                new KubeEdge("daemonset/shop/log-agent", "pod/shop/log-agent-x7k2p", "owns"),
                new KubeEdge("job/shop/migrate", "pod/shop/migrate-9zq4d", "owns"),
                new KubeEdge("statefulset/shop/db", "pod/shop/db-0", "owns"),
                new KubeEdge("statefulset/shop/db", "pod/shop/db-1", "owns"),
            ],
            Sorted(graph.Edges));
    }

    [Fact]
    public void Cron_job_owns_its_jobs_which_own_their_pods()
    {
        var cronJob = K8s.CronJob("backup");
        var scheduled = K8s.Job("backup-29000000", owner: cronJob);
        var graph = GraphBuilder.Build(K8s.Snapshot(
            cronJob,
            scheduled,
            K8s.Job("one-off"),
            K8s.Pod("backup-29000000-abcde", owner: scheduled)));

        Assert.Equal(
            [
                new KubeEdge("cronjob/shop/backup", "job/shop/backup-29000000", "owns"),
                new KubeEdge("job/shop/backup-29000000", "pod/shop/backup-29000000-abcde", "owns"),
            ],
            Sorted(graph.Edges));
        Assert.Equal("backup", Data<JobNodeData>(graph, "job/shop/backup-29000000").OwnerCronJob);
        Assert.Null(Data<JobNodeData>(graph, "job/shop/one-off").OwnerCronJob);
    }

    /// <summary>
    /// A StatefulSet's pods mount the PVCs created from its volumeClaimTemplates like any
    /// other claim, so the chain StatefulSet -> Pod -> PVC needs no edge of its own. The
    /// set also lists the claims per template - including one whose pod is gone after a
    /// scale-down, which nothing else in the graph would explain.
    /// </summary>
    [Fact]
    public void Stateful_set_pods_mount_the_claims_created_from_its_templates()
    {
        var statefulSet = K8s.StatefulSet("db", replicas: 1, claimTemplates: "data");
        var graph = GraphBuilder.Build(K8s.Snapshot(
            statefulSet,
            K8s.Pvc("data-db-0"),
            K8s.Pvc("data-db-1"),
            // Not this set's claims: another set's, another template's, another namespace's.
            K8s.Pvc("data-db-replica-0"),
            K8s.Pvc("data-db-old"),
            K8s.Pvc("wal-db-0"),
            K8s.Pvc("data-db-2", ns: "other"),
            K8s.Pod("db-0", owner: statefulSet, spec: new V1PodSpec
            {
                Containers = [K8s.Container()],
                Volumes = [new V1Volume { Name = "data", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "data-db-0" } }],
            })));

        Assert.Equal(
            [
                new KubeEdge("pod/shop/db-0", "persistentvolumeclaim/shop/data-db-0", "mounts"),
                new KubeEdge("statefulset/shop/db", "pod/shop/db-0", "owns"),
            ],
            Sorted(graph.Edges));

        var template = Assert.Single(Data<StatefulSetNodeData>(graph, "statefulset/shop/db").VolumeClaimTemplates);
        Assert.Equal("data", template.Name);
        Assert.Equal("1Gi", template.RequestedStorage);
        Assert.Equal("local-path", template.StorageClassName);
        Assert.Equal(["ReadWriteOnce"], template.AccessModes);
        Assert.Equal(["data-db-0", "data-db-1"], template.Claims);
    }

    // ---- Scheduling ----

    [Fact]
    public void Pod_is_linked_to_the_node_it_is_scheduled_on()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Node("worker-1"),
            K8s.Pod("scheduled", nodeName: "worker-1"),
            K8s.Pod("pending"),
            // The Node object is not (or no longer) in the snapshot: no dangling edge.
            K8s.Pod("on-unknown-node", nodeName: "worker-gone")));

        Assert.Equal([new KubeEdge("pod/shop/scheduled", "node/worker-1", "scheduled-on")], graph.Edges);
    }

    // ---- ConfigMap / Secret references ----

    [Fact]
    public void Pod_references_the_config_maps_and_secrets_it_uses()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.ConfigMap("app-config"),
            K8s.Secret("db"),
            K8s.Pod("web-1", spec: new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                        Image = "nginx:1.29",
                        EnvFrom = [new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "app-config" } }],
                        Env =
                        [
                            new V1EnvVar
                            {
                                Name = "DB_PASSWORD",
                                ValueFrom = new V1EnvVarSource { SecretKeyRef = new V1SecretKeySelector { Name = "db", Key = "password" } },
                            },
                        ],
                    },
                ],
            })));

        Assert.Equal(
            [
                new KubeEdge("pod/shop/web-1", "configmap/shop/app-config", "references"),
                new KubeEdge("pod/shop/web-1", "secret/shop/db", "references"),
            ],
            Sorted(graph.Edges));
    }

    [Fact]
    public void Pod_using_one_config_map_in_several_ways_gets_a_single_edge()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.ConfigMap("app-config"),
            K8s.Pod("web-1", spec: new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                        Image = "nginx:1.29",
                        EnvFrom = [new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "app-config" } }],
                    },
                ],
                Volumes = [new V1Volume { Name = "config", ConfigMap = new V1ConfigMapVolumeSource { Name = "app-config" } }],
            })));

        Assert.Equal([new KubeEdge("pod/shop/web-1", "configmap/shop/app-config", "references")], graph.Edges);
        // ...while the details panel still gets both usages.
        Assert.Equal(
            ["envFrom", "volume"],
            Data<PodNodeData>(graph, "pod/shop/web-1").ConfigReferences.Select(r => r.Via));
    }

    [Fact]
    public void Reference_to_a_missing_or_foreign_namespace_target_gets_no_edge()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            // Same names, but in another namespace: references never cross namespaces.
            K8s.ConfigMap("app-config", ns: "other"),
            K8s.Secret("db", ns: "other"),
            K8s.Pod("web-1", spec: new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                        Image = "nginx:1.29",
                        EnvFrom =
                        [
                            new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "app-config" } },
                            new V1EnvFromSource { SecretRef = new V1SecretEnvSource { Name = "db" } },
                            new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "does-not-exist" } },
                        ],
                    },
                ],
            })));

        Assert.Empty(graph.Edges);
    }

    // ---- Secrets ----

    [Fact]
    public void Helm_release_secrets_are_left_out_of_the_graph()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Secret("sh.helm.release.v1.web.v1", type: "helm.sh/release.v1"),
            K8s.Secret("sh.helm.release.v1.web.v2", type: "helm.sh/release.v1"),
            K8s.Secret("web-tls", type: "kubernetes.io/tls"),
            K8s.Secret("web-env"),
            // Even a pod that mounts a release Secret must not get an edge to a node that isn't there.
            K8s.Pod("helm-debug", spec: new V1PodSpec
            {
                Containers = [K8s.Container()],
                Volumes = [new V1Volume { Name = "release", Secret = new V1SecretVolumeSource { SecretName = "sh.helm.release.v1.web.v2" } }],
            })));

        Assert.Equal(
            ["secret/shop/web-env", "secret/shop/web-tls"],
            graph.Nodes.Where(n => n.Type == "Secret").Select(n => n.Id).Order(StringComparer.Ordinal));
        Assert.Empty(graph.Edges);
    }

    /// <summary>Guards the rule that Secret values only ever leave the backend through the reveal endpoint.</summary>
    [Fact]
    public void Secret_node_carries_key_names_but_never_values()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Secret("db", data: new Dictionary<string, byte[]>
            {
                ["username"] = Encoding.UTF8.GetBytes("s3cr3t-user"),
                ["password"] = Encoding.UTF8.GetBytes("s3cr3t-pass"),
            })));

        var data = Data<SecretNodeData>(graph, "secret/shop/db");
        Assert.Equal("Opaque", data.Type);
        Assert.Equal(["password", "username"], data.Keys.Order(StringComparer.Ordinal));

        var payload = JsonSerializer.Serialize(graph);
        Assert.DoesNotContain("s3cr3t", payload);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("s3cr3t-pass")), payload);
    }

    // ---- Volumes ----

    [Fact]
    public void EmptyDir_and_hostPath_volumes_become_volume_nodes_mounted_by_their_pod()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Pod("web-1", spec: new V1PodSpec
            {
                Containers =
                [
                    new V1Container { Name = "app", Image = "nginx:1.29", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/cache" }] },
                    new V1Container { Name = "sidecar", Image = "busybox:1.37", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/shared" }] },
                ],
                Volumes =
                [
                    new V1Volume { Name = "cache", EmptyDir = new V1EmptyDirVolumeSource() },
                    new V1Volume { Name = "host-logs", HostPath = new V1HostPathVolumeSource { Path = "/var/log" } },
                ],
            })));

        Assert.Equal(
            [
                new KubeEdge("pod/shop/web-1", "volume/shop/web-1/cache", "mounts"),
                new KubeEdge("pod/shop/web-1", "volume/shop/web-1/host-logs", "mounts"),
            ],
            Sorted(graph.Edges));

        var cache = Assert.Single(graph.Nodes, n => n.Id == "volume/shop/web-1/cache");
        Assert.Equal("Volume", cache.Type);
        Assert.Equal("cache", cache.Name);
        var cacheData = Assert.IsType<VolumeNodeData>(cache.Data);
        Assert.Equal("EmptyDir", cacheData.VolumeType);
        Assert.Null(cacheData.SourceName);
        Assert.Equal(["app", "sidecar"], cacheData.MountedByContainers);

        var hostLogs = Data<VolumeNodeData>(graph, "volume/shop/web-1/host-logs");
        Assert.Equal("HostPath", hostLogs.VolumeType);
        Assert.Equal("/var/log", hostLogs.SourceName);
        Assert.Empty(hostLogs.MountedByContainers);
    }

    /// <summary>
    /// Regression for #32: with '-' between pod and volume name both of these were
    /// "volume/shop/web-cache-tmp", and GraphDiff (which keys by ID) threw on the duplicate.
    /// </summary>
    [Fact]
    public void Volumes_of_pods_whose_names_extend_each_other_get_distinct_ids()
    {
        static V1PodSpec WithEmptyDir(string volumeName) => new()
        {
            Containers = [K8s.Container()],
            Volumes = [new V1Volume { Name = volumeName, EmptyDir = new V1EmptyDirVolumeSource() }],
        };

        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Pod("web", spec: WithEmptyDir("cache-tmp")),
            K8s.Pod("web-cache", spec: WithEmptyDir("tmp"))));

        Assert.Equal(
            ["volume/shop/web-cache/tmp", "volume/shop/web/cache-tmp"],
            graph.Nodes.Where(n => n.Type == "Volume").Select(n => n.Id).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                new KubeEdge("pod/shop/web", "volume/shop/web/cache-tmp", "mounts"),
                new KubeEdge("pod/shop/web-cache", "volume/shop/web-cache/tmp", "mounts"),
            ],
            Sorted(graph.Edges));
        // Threw ArgumentException (duplicate dictionary key) before the fix.
        Assert.True(GraphDiff.Compute(graph, graph).IsEmpty);
    }

    /// <summary>
    /// Node IDs are the frontend's React Flow keys and GraphDiff's dictionary keys, so a
    /// duplicate anywhere breaks both. Builds one object of every kind, plus the synthetic
    /// Volume nodes, all sharing the same name, and checks no two nodes share an ID.
    /// </summary>
    [Fact]
    public void Node_ids_are_unique_even_when_every_object_has_the_same_name()
    {
        const string name = "app";
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Namespace(name),
            K8s.Node(name),
            K8s.Deployment(name),
            K8s.ReplicaSet(name),
            K8s.StatefulSet(name),
            K8s.DaemonSet(name),
            K8s.CronJob(name),
            K8s.Job(name),
            K8s.Pod(name, spec: new V1PodSpec
            {
                Containers = [K8s.Container()],
                Volumes =
                [
                    new V1Volume { Name = name, EmptyDir = new V1EmptyDirVolumeSource() },
                    new V1Volume { Name = "logs", HostPath = new V1HostPathVolumeSource { Path = "/var/log" } },
                ],
            }),
            K8s.Pod(name, ns: "other", spec: new V1PodSpec
            {
                Containers = [K8s.Container()],
                Volumes = [new V1Volume { Name = name, EmptyDir = new V1EmptyDirVolumeSource() }],
            }),
            K8s.Service(name),
            K8s.Ingress(name),
            K8s.IngressRoute(name),
            K8s.Gateway(name),
            K8s.HttpRoute(name),
            K8s.ConfigMap(name),
            K8s.Secret(name),
            K8s.Pvc(name),
            K8s.Pv(name),
            K8s.StorageClass(name)));

        // 19 objects with a node (the StorageClass has none) + 3 synthetic Volume nodes.
        Assert.Equal(22, graph.Nodes.Count);
        Assert.Equal(graph.Nodes.Count, graph.Nodes.Select(n => n.Id).Distinct().Count());
    }

    /// <summary>#53: an ephemeral volume's claim ({pod}-{volume}) used to show up as an orphan.</summary>
    [Fact]
    public void Pod_mounts_the_claim_of_its_ephemeral_volume()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Pvc("web-1-scratch"),
            K8s.Pod("web-1", spec: new V1PodSpec
            {
                Containers = [new V1Container { Name = "app", Image = "nginx:1.29", VolumeMounts = [new V1VolumeMount { Name = "scratch", MountPath = "/scratch" }] }],
                Volumes = [new V1Volume { Name = "scratch", Ephemeral = new V1EphemeralVolumeSource { VolumeClaimTemplate = new V1PersistentVolumeClaimTemplate() } }],
            })));

        Assert.Equal([new KubeEdge("pod/shop/web-1", "persistentvolumeclaim/shop/web-1-scratch", "mounts")], graph.Edges);
        Assert.DoesNotContain(graph.Nodes, n => n.Type == "Volume");
    }

    /// <summary>#53: init containers' config references and mounts were ignored.</summary>
    [Fact]
    public void Init_containers_reference_config_and_mount_volumes()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Secret("db-credentials"),
            K8s.Pod("web-1", spec: new V1PodSpec
            {
                InitContainers =
                [
                    new V1Container
                    {
                        Name = "migrate",
                        Image = "migrate:1",
                        EnvFrom = [new V1EnvFromSource { SecretRef = new V1SecretEnvSource { Name = "db-credentials" } }],
                        VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/seed" }],
                    },
                ],
                Containers = [new V1Container { Name = "app", Image = "nginx:1.29", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/cache" }] }],
                Volumes = [new V1Volume { Name = "cache", EmptyDir = new V1EmptyDirVolumeSource() }],
            })));

        Assert.Contains(new KubeEdge("pod/shop/web-1", "secret/shop/db-credentials", "references"), graph.Edges);
        var pod = Data<PodNodeData>(graph, "pod/shop/web-1");
        Assert.Equal(["db-credentials"], pod.ConfigReferences.Select(r => r.Name));
        Assert.Equal([("cache", "migrate"), ("cache", "app")], pod.Volumes.Select(v => (v.VolumeName, v.ContainerName)));
        Assert.Equal(["migrate", "app"], Data<VolumeNodeData>(graph, "volume/shop/web-1/cache").MountedByContainers);
    }

    [Fact]
    public void Pod_mounts_the_persistent_volume_claims_that_exist_in_its_namespace()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Pvc("data"),
            K8s.Pvc("elsewhere", ns: "other"),
            K8s.Pod("db-0", spec: new V1PodSpec
            {
                Containers = [K8s.Container()],
                Volumes =
                [
                    new V1Volume { Name = "data", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "data" } },
                    new V1Volume { Name = "elsewhere", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "elsewhere" } },
                    new V1Volume { Name = "missing", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "missing" } },
                ],
            })));

        Assert.Equal([new KubeEdge("pod/shop/db-0", "persistentvolumeclaim/shop/data", "mounts")], graph.Edges);
        // A claim is a real resource, so it must not also show up as a synthetic Volume node.
        Assert.DoesNotContain(graph.Nodes, n => n.Type == "Volume");
    }

    // ---- PersistentVolumes ----

    [Fact]
    public void Claim_binds_the_persistent_volume_it_is_bound_to()
    {
        var bound = K8s.Pvc("data", volumeName: "pv-data");
        var graph = GraphBuilder.Build(K8s.Snapshot(
            bound,
            K8s.Pv("pv-data", claim: bound),
            K8s.Pv("pv-spare"),
            K8s.Pvc("pending"),
            // Bound to a volume that is not (or no longer) in the snapshot: no dangling edge.
            K8s.Pvc("lost", volumeName: "pv-gone")));

        Assert.Equal([new KubeEdge("persistentvolumeclaim/shop/data", "persistentvolume/pv-data", "binds")], graph.Edges);

        var pv = Data<PersistentVolumeNodeData>(graph, "persistentvolume/pv-data");
        Assert.Equal(("Bound", "shop", "data"), (pv.Phase, pv.ClaimNamespace, pv.ClaimName));
        var spare = Data<PersistentVolumeNodeData>(graph, "persistentvolume/pv-spare");
        Assert.Equal(("Available", null, null), (spare.Phase, spare.ClaimNamespace, spare.ClaimName));
    }

    [Fact]
    public void Persistent_volume_node_reports_capacity_policy_and_storage_class()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Pv("pv-1", storageClass: "local-path"),
            K8s.Pv("pv-static"),
            K8s.Pv("pv-orphan", storageClass: "deleted-class"),
            K8s.StorageClass("local-path", isDefault: true),
            K8s.StorageClass("nfs", provisioner: "nfs.csi.k8s.io")));

        var data = Data<PersistentVolumeNodeData>(graph, "persistentvolume/pv-1");
        Assert.Equal("1Gi", data.Capacity);
        Assert.Equal(["ReadWriteOnce"], data.AccessModes);
        Assert.Equal("Delete", data.ReclaimPolicy);
        Assert.Equal("Filesystem", data.VolumeMode);
        Assert.Equal("local-path", data.StorageClassName);
        // Unset fields of the class read as the API server's defaults.
        Assert.Equal(new StorageClassInfo("rancher.io/local-path", "Delete", "Immediate", false, true), data.StorageClass);

        // A statically provisioned volume has no class; a class can also be deleted from under its volumes.
        var staticPv = Data<PersistentVolumeNodeData>(graph, "persistentvolume/pv-static");
        Assert.Null(staticPv.StorageClassName);
        Assert.Null(staticPv.StorageClass);
        var orphan = Data<PersistentVolumeNodeData>(graph, "persistentvolume/pv-orphan");
        Assert.Equal("deleted-class", orphan.StorageClassName);
        Assert.Null(orphan.StorageClass);
    }

    [Fact]
    public void Persistent_volume_node_describes_what_backs_it()
    {
        static V1PersistentVolume With(string name, Action<V1PersistentVolumeSpec> configure)
        {
            var pv = K8s.Pv(name);
            pv.Spec.HostPath = null;
            configure(pv.Spec);
            return pv;
        }

        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Pv("host"),
            With("nfs", s => s.Nfs = new V1NFSVolumeSource { Server = "nas.lan", Path = "/export/media" }),
            With("csi", s => s.Csi = new V1CSIPersistentVolumeSource { Driver = "driver.longhorn.io", VolumeHandle = "pvc-123", FsType = "ext4" }),
            With("local", s =>
            {
                s.Local = new V1LocalVolumeSource { Path = "/mnt/disk1" };
                s.NodeAffinity = new V1VolumeNodeAffinity
                {
                    Required = new V1NodeSelector
                    {
                        NodeSelectorTerms =
                        [
                            new V1NodeSelectorTerm
                            {
                                MatchExpressions =
                                [
                                    new V1NodeSelectorRequirement { Key = "kubernetes.io/hostname", OperatorProperty = "In", Values = ["worker-1"] },
                                    new V1NodeSelectorRequirement { Key = "topology.kubernetes.io/zone", OperatorProperty = "In", Values = ["rack-a"] },
                                ],
                            },
                        ],
                    },
                };
            }),
            With("iscsi", s => s.Iscsi = new V1ISCSIPersistentVolumeSource { TargetPortal = "10.0.0.5:3260", Iqn = "iqn.2026-01.lan.nas:data", Lun = 2 }),
            With("exotic", s => s.Cephfs = new V1CephFSPersistentVolumeSource { Monitors = ["10.0.0.6"] })));

        void AssertSource(string name, string type, Dictionary<string, string> details)
        {
            var data = Data<PersistentVolumeNodeData>(graph, $"persistentvolume/{name}");
            Assert.Equal(type, data.SourceType);
            Assert.Equal(details, data.SourceDetails);
        }

        AssertSource("host", "HostPath", new() { ["path"] = "/data/host" });
        AssertSource("nfs", "NFS", new() { ["server"] = "nas.lan", ["path"] = "/export/media" });
        AssertSource("csi", "CSI", new() { ["driver"] = "driver.longhorn.io", ["volumeHandle"] = "pvc-123", ["fsType"] = "ext4" });
        AssertSource("local", "Local", new() { ["path"] = "/mnt/disk1" });
        AssertSource("iscsi", "iSCSI", new() { ["targetPortal"] = "10.0.0.5:3260", ["iqn"] = "iqn.2026-01.lan.nas:data", ["lun"] = "2" });
        AssertSource("exotic", "Other", new());

        // Only the hostname requirement says which node holds the data.
        Assert.Equal(["worker-1"], Data<PersistentVolumeNodeData>(graph, "persistentvolume/local").NodeNames);
        Assert.Empty(Data<PersistentVolumeNodeData>(graph, "persistentvolume/nfs").NodeNames);
    }

    // ---- Services ----

    [Fact]
    public void Service_selects_matching_pods_in_its_own_namespace_only()
    {
        var app = new Dictionary<string, string> { ["app"] = "web" };
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Service("web", selector: app),
            K8s.Pod("web-1", labels: new() { ["app"] = "web", ["pod-template-hash"] = "7d9" }),
            K8s.Pod("web-2", labels: new() { ["app"] = "web" }),
            K8s.Pod("api-1", labels: new() { ["app"] = "api" }),
            K8s.Pod("unlabeled"),
            K8s.Pod("web-1", ns: "other", labels: new() { ["app"] = "web" })));

        Assert.Equal(
            ["pod/shop/web-1", "pod/shop/web-2"],
            graph.Edges
                .Where(e => e is { Relation: "selects", Source: "service/shop/web" })
                .Select(e => e.Target)
                .Order(StringComparer.Ordinal));
        Assert.Equal(2, graph.Edges.Count);
    }

    [Fact]
    public void Service_without_a_selector_selects_nothing()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Service("external-db"),
            K8s.Service("empty-selector", selector: []),
            K8s.Pod("web-1", labels: new() { ["app"] = "web" })));

        Assert.Empty(graph.Edges);
        Assert.Empty(Data<ServiceNodeData>(graph, "service/shop/external-db").EndpointPodIps);
    }

    /// <summary>The edge payload is read as-is by the frontend's edge details, so its exact JSON shape is the contract.</summary>
    [Fact]
    public void Selects_edge_carries_the_resolved_port_mapping()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Service(
                "web",
                selector: new() { ["app"] = "web" },
                ports:
                [
                    new V1ServicePort { Name = "http", Port = 80, TargetPort = "http" },
                    new V1ServicePort { Name = "metrics", Port = 9113, TargetPort = 9113, Protocol = "TCP" },
                    new V1ServicePort { Name = "dns", Port = 53, TargetPort = "dns", Protocol = "UDP" },
                ]),
            K8s.Pod("web-1", labels: new() { ["app"] = "web" }, spec: new V1PodSpec
            {
                Containers =
                [
                    K8s.Container("app", "nginx:1.29", K8s.Port(8080, "http")),
                    K8s.Container("exporter", "nginx-exporter:1.4", K8s.Port(9113, "metrics")),
                ],
            })));

        var edge = Assert.Single(graph.Edges);
        Assert.Equal(("service/shop/web", "pod/shop/web-1", "selects"), (edge.Source, edge.Target, edge.Relation));
        Assert.Equal(
            """{"ports":[""" +
            """{"servicePort":80,"targetPort":"http","resolvedContainerPort":8080,"containerName":"app","protocol":"TCP"},""" +
            """{"servicePort":9113,"targetPort":"9113","resolvedContainerPort":9113,"containerName":"exporter","protocol":"TCP"},""" +
            """{"servicePort":53,"targetPort":"dns","resolvedContainerPort":null,"containerName":null,"protocol":"UDP"}""" +
            """]}""",
            JsonSerializer.Serialize(edge.Data));
    }

    [Fact]
    public void Service_node_lists_its_ports_and_the_ips_of_the_pods_it_selects()
    {
        var ready = K8s.Pod("web-1", labels: new() { ["app"] = "web" });
        ready.Status.PodIP = "10.42.0.7";
        var starting = K8s.Pod("web-2", labels: new() { ["app"] = "web" });
        var service = K8s.Service(
            "web",
            selector: new() { ["app"] = "web" },
            ports: [new V1ServicePort { Name = "http", Port = 80, TargetPort = "http", NodePort = 30080 }, new V1ServicePort { Port = 443 }]);
        service.Spec.Type = "NodePort";
        service.Spec.ClusterIP = "10.43.1.1";

        var data = Data<ServiceNodeData>(GraphBuilder.Build(K8s.Snapshot(service, ready, starting)), "service/shop/web");

        Assert.Equal("NodePort", data.Type);
        Assert.Equal("10.43.1.1", data.ClusterIP);
        Assert.Equal(
            [
                new ServicePortInfo("http", 80, "http", "TCP", 30080),
                // No targetPort: Kubernetes sends traffic to the same port number.
                new ServicePortInfo(null, 443, "443", "TCP", null),
            ],
            data.Ports);
        Assert.Equal(["10.42.0.7"], data.EndpointPodIps);
    }

    // ---- Ingresses ----

    [Fact]
    public void Ingress_routes_to_its_rule_and_default_backends_once_each()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Service("web"),
            K8s.Service("api"),
            K8s.Service("fallback"),
            K8s.Service("unrelated"),
            K8s.Ingress("shop", defaultBackend: "fallback", backendServices: ["web", "api", "web"])));

        Assert.Equal(
            [
                new KubeEdge("ingress/shop/shop", "service/shop/api", "routes"),
                new KubeEdge("ingress/shop/shop", "service/shop/fallback", "routes"),
                new KubeEdge("ingress/shop/shop", "service/shop/web", "routes"),
            ],
            Sorted(graph.Edges));

        var rule = Assert.Single(Data<IngressNodeData>(graph, "ingress/shop/shop").Rules);
        Assert.Equal("shop.example.test", rule.Host);
        Assert.Equal(
            [
                new IngressPathInfo("/web", "Prefix", "web", "80"),
                new IngressPathInfo("/api", "Prefix", "api", "80"),
                new IngressPathInfo("/web", "Prefix", "web", "80"),
            ],
            rule.Paths);
    }

    [Fact]
    public void Ingress_backend_that_is_missing_or_in_another_namespace_gets_no_edge()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Service("web", ns: "other"),
            K8s.Ingress("shop", defaultBackend: "missing", backendServices: ["web"]),
            K8s.Ingress("no-rules")));

        Assert.Empty(graph.Edges);
    }

    // ---- Traefik IngressRoutes ----

    [Fact]
    public void Ingress_route_routes_to_its_services_once_each_also_across_namespaces()
    {
        var route = K8s.IngressRoute("web", services:
        [
            K8s.RouteService("web"),
            K8s.RouteService("api", ns: "backend"),
            // Not Kubernetes Services, or not there.
            K8s.RouteService("api@internal", kind: "TraefikService"),
            K8s.RouteService("missing"),
            K8s.RouteService("web", ns: "elsewhere"),
        ]);
        route.Spec.Routes!.Add(new IngressRouteRule { Match = "PathPrefix(`/again`)", Services = [K8s.RouteService("web", port: 8080)] });

        var graph = GraphBuilder.Build(K8s.Snapshot(
            route,
            K8s.Service("web"),
            K8s.Service("api", ns: "backend"),
            // A Service that happens to be named like the TraefikService must not be linked.
            K8s.Service("api@internal")));

        Assert.Equal(
            [
                new KubeEdge("ingressroute/shop/web", "service/backend/api", "routes"),
                new KubeEdge("ingressroute/shop/web", "service/shop/web", "routes"),
            ],
            Sorted(graph.Edges));

        var data = Data<IngressRouteNodeData>(graph, "ingressroute/shop/web");
        Assert.Equal(["websecure"], data.EntryPoints);
        Assert.Equal(["Host(`web.example.test`)", "PathPrefix(`/again`)"], data.Routes.Select(r => r.Match));
        Assert.Equal(
            [
                new RouteBackendInfo("Service", "shop", "web", "80", null),
                new RouteBackendInfo("Service", "backend", "api", "80", null),
                new RouteBackendInfo("TraefikService", "shop", "api@internal", "80", null),
                new RouteBackendInfo("Service", "shop", "missing", "80", null),
                new RouteBackendInfo("Service", "elsewhere", "web", "80", null),
            ],
            data.Routes[0].Services);
        Assert.Equal([new RouteBackendInfo("Service", "shop", "web", "8080", null)], data.Routes[1].Services);
    }

    [Fact]
    public void Ingress_route_node_reports_tls_and_middlewares()
    {
        var route = K8s.IngressRoute("web", services: K8s.RouteService("web"));
        route.Spec.Tls = new IngressRouteTls { SecretName = "web-tls", CertResolver = "letsencrypt" };
        route.Spec.Routes![0].Priority = 10;
        route.Spec.Routes[0].Middlewares = [new IngressRouteMiddleware { Name = "auth" }, new IngressRouteMiddleware { Name = "compress", Namespace = "traefik" }];

        var data = Data<IngressRouteNodeData>(GraphBuilder.Build(K8s.Snapshot(route)), "ingressroute/shop/web");

        Assert.Equal(("web-tls", "letsencrypt"), (data.TlsSecretName, data.TlsCertResolver));
        Assert.Equal(10, data.Routes[0].Priority);
        Assert.Equal(["auth", "compress"], data.Routes[0].Middlewares);
    }

    /// <summary>A custom resource is only as well-formed as its CRD schema demands: nothing but metadata must still build.</summary>
    [Fact]
    public void Route_kinds_without_a_spec_become_bare_nodes()
    {
        var ingressRoute = K8s.IngressRoute("empty");
        ingressRoute.Spec = null!;
        var gateway = K8s.Gateway("empty");
        gateway.Spec = null!;
        var httpRoute = K8s.HttpRoute("empty");
        httpRoute.Spec = null!;

        var graph = GraphBuilder.Build(K8s.Snapshot(ingressRoute, gateway, httpRoute));

        Assert.Equal(3, graph.Nodes.Count);
        Assert.Empty(graph.Edges);
        Assert.Empty(Data<IngressRouteNodeData>(graph, "ingressroute/shop/empty").Routes);
        Assert.Empty(Data<GatewayNodeData>(graph, "gateway/shop/empty").Listeners);
        Assert.Empty(Data<HttpRouteNodeData>(graph, "httproute/shop/empty").Rules);
    }

    // ---- Gateway API ----

    [Fact]
    public void Gateway_routes_to_its_http_routes_which_route_to_their_services()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Gateway("public", ns: "infra"),
            K8s.Gateway("internal"),
            K8s.Service("web"),
            K8s.Service("api", ns: "backend"),
            K8s.HttpRoute("web",
                parents: [K8s.Ref("public", ns: "infra"), K8s.Ref("internal")],
                backends: [K8s.Ref("web", port: 80), K8s.Ref("api", ns: "backend", port: 8080), K8s.Ref("web", port: 81)])));

        Assert.Equal(
            [
                new KubeEdge("gateway/infra/public", "httproute/shop/web", "routes"),
                new KubeEdge("gateway/shop/internal", "httproute/shop/web", "routes"),
                new KubeEdge("httproute/shop/web", "service/backend/api", "routes"),
                new KubeEdge("httproute/shop/web", "service/shop/web", "routes"),
            ],
            Sorted(graph.Edges));

        var data = Data<HttpRouteNodeData>(graph, "httproute/shop/web");
        Assert.Equal(["web.example.test"], data.Hostnames);
        Assert.Equal(
            [new HttpRouteParentInfo("Gateway", "infra", "public", null), new HttpRouteParentInfo("Gateway", "shop", "internal", null)],
            data.Parents);
        var rule = Assert.Single(data.Rules);
        Assert.Equal(["PathPrefix /"], rule.Matches);
        Assert.Equal(
            [
                new RouteBackendInfo("Service", "shop", "web", "80", null),
                new RouteBackendInfo("Service", "backend", "api", "8080", null),
                new RouteBackendInfo("Service", "shop", "web", "81", null),
            ],
            rule.Backends);
    }

    [Fact]
    public void Http_route_gets_no_edge_to_a_parent_or_backend_that_is_missing_or_of_another_kind()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Gateway("public"),
            K8s.Service("web"),
            K8s.HttpRoute("web",
                parents:
                [
                    K8s.Ref("gone"),
                    K8s.Ref("public", ns: "elsewhere"),
                    // A mesh route attached to a Service that is named like the Gateway.
                    K8s.Ref("public", kind: "Service", group: ""),
                ],
                backends:
                [
                    K8s.Ref("gone"),
                    K8s.Ref("web", ns: "elsewhere"),
                    // Another API group's backend that is named like the Service.
                    K8s.Ref("web", kind: "ServiceImport", group: "multicluster.x-k8s.io"),
                ])));

        Assert.Empty(graph.Edges);
        var data = Data<HttpRouteNodeData>(graph, "httproute/shop/web");
        Assert.Equal(["Gateway", "Gateway", "Service.core"], data.Parents.Select(p => p.Kind));
        Assert.Equal(["Service", "Service", "ServiceImport.multicluster.x-k8s.io"], data.Rules[0].Backends.Select(b => b.Kind));
    }

    [Fact]
    public void Gateway_node_reports_its_listeners_addresses_and_programmed_state()
    {
        var programmed = K8s.Gateway("public");
        programmed.Spec.Listeners!.Add(new GatewayListener { Name = "websecure", Port = 8443, Protocol = "HTTPS", Hostname = "*.example.test" });
        programmed.Status = new GatewayStatus
        {
            Addresses = [new GatewayAddress { Value = "192.168.1.240" }],
            Conditions = [new GatewayCondition { Type = "Accepted", Status = "True" }, new GatewayCondition { Type = "Programmed", Status = "True" }],
        };
        var rejected = K8s.Gateway("rejected");
        rejected.Status = new GatewayStatus { Conditions = [new GatewayCondition { Type = "Programmed", Status = "False" }] };

        var graph = GraphBuilder.Build(K8s.Snapshot(programmed, rejected, K8s.Gateway("new")));

        var data = Data<GatewayNodeData>(graph, "gateway/shop/public");
        Assert.Equal("traefik", data.GatewayClassName);
        Assert.Equal(
            [new GatewayListenerInfo("web", 8000, "HTTP", null), new GatewayListenerInfo("websecure", 8443, "HTTPS", "*.example.test")],
            data.Listeners);
        Assert.Equal(["192.168.1.240"], data.Addresses);
        Assert.True(data.Programmed);
        Assert.False(Data<GatewayNodeData>(graph, "gateway/shop/rejected").Programmed);
        // No controller has picked it up yet.
        Assert.Null(Data<GatewayNodeData>(graph, "gateway/shop/new").Programmed);
    }

    [Fact]
    public void Http_route_matches_are_described_with_method_and_path()
    {
        var route = K8s.HttpRoute("web");
        route.Spec.Rules![0].Matches =
        [
            new HttpRouteMatch { Path = new HttpRoutePathMatch { Type = "Exact", Value = "/health" }, Method = "GET" },
            new HttpRouteMatch { Path = new HttpRoutePathMatch { Type = "PathPrefix", Value = "/api" } },
            // Header-only match: every path.
            new HttpRouteMatch(),
        ];

        var data = Data<HttpRouteNodeData>(GraphBuilder.Build(K8s.Snapshot(route)), "httproute/shop/web");

        Assert.Equal(["GET Exact /health", "PathPrefix /api", "PathPrefix /"], data.Rules[0].Matches);
    }

    // ---- Node data ----

    [Fact]
    public void Pod_node_reports_container_states_and_total_restarts()
    {
        var pod = K8s.Pod("web-1", spec: new V1PodSpec
        {
            Containers =
            [
                K8s.Container("running", "nginx:1.29", K8s.Port(8080, "http")),
                K8s.Container("crashing"),
                K8s.Container("finished"),
                K8s.Container("not-reported-yet"),
            ],
        });
        pod.Status = new V1PodStatus
        {
            Phase = "Running",
            PodIP = "10.42.0.7",
            ContainerStatuses =
            [
                new V1ContainerStatus { Name = "running", Ready = true, RestartCount = 1, State = new V1ContainerState { Running = new V1ContainerStateRunning() } },
                new V1ContainerStatus { Name = "crashing", Ready = false, RestartCount = 4, State = new V1ContainerState { Waiting = new V1ContainerStateWaiting { Reason = "CrashLoopBackOff" } } },
                new V1ContainerStatus { Name = "finished", Ready = false, RestartCount = 0, State = new V1ContainerState { Terminated = new V1ContainerStateTerminated { Reason = "Completed" } } },
            ],
        };

        var data = Data<PodNodeData>(GraphBuilder.Build(K8s.Snapshot(pod)), "pod/shop/web-1");

        Assert.Equal("Running", data.Phase);
        Assert.Equal("10.42.0.7", data.PodIP);
        Assert.Equal(5, data.RestartCount);
        Assert.Equal(
            [("running", "Running", true, 1), ("crashing", "CrashLoopBackOff", false, 4), ("finished", "Completed", false, 0), ("not-reported-yet", "Unknown", false, 0)],
            data.Containers.Select(c => (c.Name, c.State, c.Ready, c.RestartCount)));
        Assert.Equal([new ContainerPortInfo("http", 8080, "TCP")], data.Containers[0].Ports);
    }

    [Fact]
    public void Worker_node_reports_readiness_and_roles()
    {
        var graph = GraphBuilder.Build(K8s.Snapshot(
            K8s.Node("cp-1", labels: new() { ["node-role.kubernetes.io/control-plane"] = "", ["kubernetes.io/os"] = "linux" }),
            K8s.Node("worker-1", ready: false)));

        var controlPlane = Data<WorkerNodeData>(graph, "node/cp-1");
        Assert.True(controlPlane.Ready);
        Assert.Equal(["control-plane"], controlPlane.Roles);
        Assert.Equal("10.0.0.10", controlPlane.InternalIP);

        var worker = Data<WorkerNodeData>(graph, "node/worker-1");
        Assert.False(worker.Ready);
        // Nodes without a role label are plain workers.
        Assert.Equal(["worker"], worker.Roles);
    }

    [Fact]
    public void Stateful_set_and_daemon_set_nodes_report_their_rollout_state()
    {
        var statefulSet = K8s.StatefulSet("db", replicas: 3);
        statefulSet.Status = new V1StatefulSetStatus { Replicas = 3, ReadyReplicas = 2, AvailableReplicas = 2, UpdatedReplicas = 3 };
        var daemonSet = K8s.DaemonSet("log-agent");
        daemonSet.Status = new V1DaemonSetStatus
        {
            DesiredNumberScheduled = 4,
            CurrentNumberScheduled = 4,
            NumberReady = 3,
            NumberAvailable = 3,
            UpdatedNumberScheduled = 2,
            NumberMisscheduled = 1,
        };

        var graph = GraphBuilder.Build(K8s.Snapshot(statefulSet, daemonSet));

        var sts = Data<StatefulSetNodeData>(graph, "statefulset/shop/db");
        Assert.Equal((3, 2, 2, 3), (sts.DesiredReplicas, sts.ReadyReplicas, sts.AvailableReplicas, sts.UpdatedReplicas));
        Assert.Equal("db", sts.ServiceName);
        Assert.Equal("RollingUpdate", sts.UpdateStrategy);
        Assert.Equal("OrderedReady", sts.PodManagementPolicy);
        Assert.Equal(["nginx:1.29"], sts.Images);
        Assert.Empty(sts.VolumeClaimTemplates);

        var ds = Data<DaemonSetNodeData>(graph, "daemonset/shop/log-agent");
        Assert.Equal(
            (4, 4, 3, 3, 2, 1),
            (ds.DesiredScheduled, ds.CurrentScheduled, ds.Ready, ds.Available, ds.UpToDate, ds.Misscheduled));
        Assert.Equal(new Dictionary<string, string> { ["app"] = "log-agent" }, ds.Selector);
    }

    [Fact]
    public void Job_status_follows_its_conditions_then_its_active_pods()
    {
        static V1Job WithCondition(string name, string type) => With(name, j =>
            j.Status = new V1JobStatus { Conditions = [new V1JobCondition { Type = type, Status = "True" }], Succeeded = 1 });
        static V1Job With(string name, Action<V1Job> configure)
        {
            var job = K8s.Job(name);
            configure(job);
            return job;
        }

        var graph = GraphBuilder.Build(K8s.Snapshot(
            WithCondition("done", "Complete"),
            WithCondition("broken", "Failed"),
            With("paused", j => j.Spec.Suspend = true),
            With("working", j => j.Status = new V1JobStatus { Active = 2, Failed = 1 }),
            // A condition that is present but not True does not count.
            With("retrying", j => j.Status = new V1JobStatus
            {
                Active = 1,
                Conditions = [new V1JobCondition { Type = "Failed", Status = "False" }],
            }),
            K8s.Job("new")));

        string Status(string name) => Data<JobNodeData>(graph, $"job/shop/{name}").Status;
        Assert.Equal("Complete", Status("done"));
        Assert.Equal("Failed", Status("broken"));
        Assert.Equal("Suspended", Status("paused"));
        Assert.Equal("Running", Status("working"));
        Assert.Equal("Running", Status("retrying"));
        Assert.Equal("Pending", Status("new"));

        var working = Data<JobNodeData>(graph, "job/shop/working");
        Assert.Equal((2, 0, 1), (working.Active, working.Succeeded, working.Failed));
        Assert.Null(working.Completions);
        Assert.Equal(1, working.Parallelism);
    }

    [Fact]
    public void Cron_job_node_reports_its_schedule_and_last_runs()
    {
        var lastRun = new DateTime(2026, 12, 16, 3, 0, 0, DateTimeKind.Utc);
        var cronJob = K8s.CronJob("backup", schedule: "0 3 * * *");
        cronJob.Spec.Suspend = true;
        cronJob.Spec.ConcurrencyPolicy = "Forbid";
        cronJob.Status = new V1CronJobStatus
        {
            Active = [new V1ObjectReference { Name = "backup-29000000" }],
            LastScheduleTime = lastRun,
        };

        var graph = GraphBuilder.Build(K8s.Snapshot(cronJob, K8s.CronJob("report")));

        var backup = Data<CronJobNodeData>(graph, "cronjob/shop/backup");
        Assert.Equal("0 3 * * *", backup.Schedule);
        Assert.True(backup.Suspended);
        Assert.Equal("Forbid", backup.ConcurrencyPolicy);
        Assert.Equal(1, backup.ActiveJobs);
        Assert.Equal(lastRun, backup.LastScheduleTime);
        Assert.Null(backup.LastSuccessfulTime);
        Assert.Equal(["nginx:1.29"], backup.Images);

        // Never ran yet: the API server's defaults apply.
        var report = Data<CronJobNodeData>(graph, "cronjob/shop/report");
        Assert.False(report.Suspended);
        Assert.Equal("Allow", report.ConcurrencyPolicy);
        Assert.Equal(0, report.ActiveJobs);
        Assert.Null(report.LastScheduleTime);
    }

    private static T Data<T>(KubeGraph graph, string nodeId) =>
        Assert.IsType<T>(Assert.Single(graph.Nodes, n => n.Id == nodeId).Data);

    /// <summary>
    /// ClusterSnapshot is dictionary-backed, so the builder's output order is not part of
    /// its contract - compare edges in a fixed (ordinal) order instead.
    /// </summary>
    private static IEnumerable<KubeEdge> Sorted(IEnumerable<KubeEdge> edges) =>
        edges
            .OrderBy(e => e.Source, StringComparer.Ordinal)
            .ThenBy(e => e.Target, StringComparer.Ordinal)
            .ThenBy(e => e.Relation, StringComparer.Ordinal);
}
