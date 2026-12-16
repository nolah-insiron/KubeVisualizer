using k8s.Models;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Models.NodeData;

namespace KubeVisualizer.Api.Tests;

public class RelationshipResolverTests
{
    // ---- Label selector matching ----

    [Fact]
    public void Selector_matches_when_every_selector_label_is_on_the_object()
    {
        var selector = new Dictionary<string, string> { ["app"] = "web", ["tier"] = "frontend" };
        var labels = new Dictionary<string, string> { ["app"] = "web", ["tier"] = "frontend", ["pod-template-hash"] = "7d9" };

        Assert.True(RelationshipResolver.MatchesSelector(selector, labels));
    }

    [Fact]
    public void Selector_does_not_match_a_different_label_value()
    {
        var selector = new Dictionary<string, string> { ["app"] = "web" };
        var labels = new Dictionary<string, string> { ["app"] = "api" };

        Assert.False(RelationshipResolver.MatchesSelector(selector, labels));
    }

    [Fact]
    public void Selector_does_not_match_when_one_of_its_labels_is_missing()
    {
        var selector = new Dictionary<string, string> { ["app"] = "web", ["tier"] = "frontend" };
        var labels = new Dictionary<string, string> { ["app"] = "web" };

        Assert.False(RelationshipResolver.MatchesSelector(selector, labels));
    }

    [Fact]
    public void Selector_label_values_are_case_sensitive()
    {
        var selector = new Dictionary<string, string> { ["app"] = "web" };
        var labels = new Dictionary<string, string> { ["app"] = "Web" };

        Assert.False(RelationshipResolver.MatchesSelector(selector, labels));
    }

    /// <summary>
    /// A Service without a selector (ExternalName, manually managed Endpoints) selects
    /// nothing - it must not be read as "matches every pod".
    /// </summary>
    [Fact]
    public void Missing_or_empty_selector_matches_nothing()
    {
        var labels = new Dictionary<string, string> { ["app"] = "web" };

        Assert.False(RelationshipResolver.MatchesSelector(null, labels));
        Assert.False(RelationshipResolver.MatchesSelector(new Dictionary<string, string>(), labels));
    }

    [Fact]
    public void Selector_does_not_match_an_object_without_labels()
    {
        var selector = new Dictionary<string, string> { ["app"] = "web" };

        Assert.False(RelationshipResolver.MatchesSelector(selector, null));
        Assert.False(RelationshipResolver.MatchesSelector(selector, new Dictionary<string, string>()));
    }

    // ---- Owner resolution ----

    [Fact]
    public void Pod_owner_is_the_replica_set_its_owner_reference_points_at()
    {
        var owner = K8s.ReplicaSet("web-7d9");
        var other = K8s.ReplicaSet("api-5c4");
        var pod = K8s.Pod("web-7d9-abcde", owner: owner);

        Assert.Same(owner, RelationshipResolver.FindOwner(pod, [other, owner]));
    }

    [Fact]
    public void Pod_without_owner_references_has_no_owner()
    {
        var pod = K8s.Pod("standalone");

        Assert.Null(RelationshipResolver.FindOwner(pod, [K8s.ReplicaSet("web-7d9")]));
    }

    [Fact]
    public void Pod_owned_by_another_kind_has_no_replica_set_owner()
    {
        var replicaSet = K8s.ReplicaSet("web-7d9");
        var pod = K8s.Pod("db-0");
        // Same UID as the ReplicaSet on purpose: only the kind tells them apart.
        pod.Metadata.OwnerReferences = [K8s.OwnerRef("StatefulSet", replicaSet.Metadata)];

        Assert.Null(RelationshipResolver.FindOwner(pod, [replicaSet]));
    }

    /// <summary>
    /// A ReplicaSet deleted and recreated under the same name gets a new UID; a pod still
    /// pointing at the old UID must not be attached to the new one.
    /// </summary>
    [Fact]
    public void Pod_owner_is_matched_by_uid_not_by_name()
    {
        var recreated = K8s.ReplicaSet("web-7d9");
        var pod = K8s.Pod("web-7d9-abcde", owner: recreated);
        pod.Metadata.OwnerReferences[0].Uid = "uid-of-the-deleted-replicaset";

        Assert.Null(RelationshipResolver.FindOwner(pod, [recreated]));
    }

    [Fact]
    public void Pod_owner_is_found_among_several_owner_references()
    {
        var owner = K8s.ReplicaSet("web-7d9");
        var pod = K8s.Pod("web-7d9-abcde", owner: owner);
        pod.Metadata.OwnerReferences.Insert(0, new V1OwnerReference { ApiVersion = "v1", Kind = "Node", Name = "worker-1", Uid = "node-uid" });

        Assert.Same(owner, RelationshipResolver.FindOwner(pod, [owner]));
    }

    [Fact]
    public void Replica_set_owner_is_the_deployment_its_owner_reference_points_at()
    {
        var owner = K8s.Deployment("web");
        var other = K8s.Deployment("api");
        var replicaSet = K8s.ReplicaSet("web-7d9", owner: owner);

        Assert.Same(owner, RelationshipResolver.FindOwner(replicaSet, [other, owner]));
    }

    [Fact]
    public void Replica_set_without_a_known_deployment_has_no_owner()
    {
        var orphan = K8s.ReplicaSet("orphan-1");
        var stale = K8s.ReplicaSet("web-7d9", owner: K8s.Deployment("web"));

        Assert.Null(RelationshipResolver.FindOwner(orphan, [K8s.Deployment("web")]));
        // The owning Deployment is gone from the snapshot (e.g. being garbage-collected).
        Assert.Null(RelationshipResolver.FindOwner(stale, [K8s.Deployment("api")]));
    }

    [Fact]
    public void Pod_owner_can_be_a_stateful_set_a_daemon_set_or_a_job()
    {
        var statefulSet = K8s.StatefulSet("db");
        var daemonSet = K8s.DaemonSet("log-agent");
        var job = K8s.Job("migrate");

        Assert.Same(statefulSet, RelationshipResolver.FindOwner(K8s.Pod("db-0", owner: statefulSet), [K8s.StatefulSet("other"), statefulSet]));
        Assert.Same(daemonSet, RelationshipResolver.FindOwner(K8s.Pod("log-agent-x7k2p", owner: daemonSet), [K8s.DaemonSet("other"), daemonSet]));
        Assert.Same(job, RelationshipResolver.FindOwner(K8s.Pod("migrate-9zq4d", owner: job), [K8s.Job("other"), job]));
    }

    /// <summary>Each lookup only follows an ownerReference of its own kind, whatever UID that reference carries.</summary>
    [Fact]
    public void Pod_owned_by_one_kind_is_not_owned_by_the_others()
    {
        var statefulSet = K8s.StatefulSet("db");
        var pod = K8s.Pod("db-0", owner: statefulSet);
        var daemonSet = K8s.DaemonSet("db");
        daemonSet.Metadata.Uid = statefulSet.Metadata.Uid;
        var job = K8s.Job("db");
        job.Metadata.Uid = statefulSet.Metadata.Uid;

        Assert.Null(RelationshipResolver.FindOwner(pod, [daemonSet]));
        Assert.Null(RelationshipResolver.FindOwner(pod, [job]));
    }

    [Fact]
    public void Job_owner_is_the_cron_job_its_owner_reference_points_at()
    {
        var owner = K8s.CronJob("backup");
        var job = K8s.Job("backup-29000000", owner: owner);

        Assert.Same(owner, RelationshipResolver.FindOwner(job, [K8s.CronJob("report"), owner]));
        Assert.Null(RelationshipResolver.FindOwner(K8s.Job("one-off"), [owner]));
        // The owning CronJob is gone from the snapshot.
        Assert.Null(RelationshipResolver.FindOwner(job, [K8s.CronJob("report")]));
    }

    // ---- StatefulSet volume claim templates ----

    [Fact]
    public void Template_claims_are_the_ordinal_named_claims_in_the_sets_namespace()
    {
        var statefulSet = K8s.StatefulSet("db");
        V1PersistentVolumeClaim[] claims =
        [
            K8s.Pvc("data-db-0"),
            K8s.Pvc("data-db-12"),
            K8s.Pvc("data-db-0", ns: "other"),
            K8s.Pvc("wal-db-0"),
            // Belongs to the StatefulSet "db-replica", whose name merely starts the same.
            K8s.Pvc("data-db-replica-0"),
            K8s.Pvc("data-db-"),
            K8s.Pvc("data-db-0a"),
            K8s.Pvc("data-db"),
        ];

        Assert.Equal(
            ["data-db-0", "data-db-12"],
            RelationshipResolver.FindTemplateClaims(statefulSet, "data", claims).Select(c => c.Metadata.Name));
        Assert.All(
            RelationshipResolver.FindTemplateClaims(statefulSet, "data", claims),
            c => Assert.Equal(K8s.Ns, c.Metadata.NamespaceProperty));
        Assert.Empty(RelationshipResolver.FindTemplateClaims(statefulSet, "logs", claims));
    }

    // ---- PersistentVolume binding ----

    [Fact]
    public void Bound_volume_is_the_one_the_claim_names()
    {
        var claim = K8s.Pvc("data", volumeName: "pv-data");
        var volume = K8s.Pv("pv-data", claim: claim);

        Assert.Same(volume, RelationshipResolver.FindBoundVolume(claim, [K8s.Pv("pv-other"), volume]));
        Assert.Null(RelationshipResolver.FindBoundVolume(K8s.Pvc("pending"), [volume]));
        Assert.Null(RelationshipResolver.FindBoundVolume(claim, [K8s.Pv("pv-other")]));
    }

    /// <summary>A pre-bound claim names its volume before the controller has written the volume's claimRef (or its UID).</summary>
    [Fact]
    public void Bound_volume_is_matched_while_its_claim_ref_is_still_missing_or_has_no_uid()
    {
        var claim = K8s.Pvc("data", volumeName: "pv-data");
        var unclaimed = K8s.Pv("pv-data");
        var reserved = K8s.Pv("pv-data", claim: claim);
        reserved.Spec.ClaimRef.Uid = null;

        Assert.Same(unclaimed, RelationshipResolver.FindBoundVolume(claim, [unclaimed]));
        Assert.Same(reserved, RelationshipResolver.FindBoundVolume(claim, [reserved]));
    }

    /// <summary>
    /// spec.volumeName is only the claim's side of the story. A volume that says it belongs
    /// to someone else is not bound to this claim: another claim, the same name in another
    /// namespace, or - a Released volume - a deleted claim this one was recreated after.
    /// </summary>
    [Fact]
    public void Volume_claimed_by_someone_else_is_not_bound_to_the_claim_that_names_it()
    {
        var claim = K8s.Pvc("data", volumeName: "pv-data");
        var takenByAnotherClaim = K8s.Pv("pv-data", claim: K8s.Pvc("other"));
        var takenInAnotherNamespace = K8s.Pv("pv-data", claim: K8s.Pvc("data", ns: "other"));
        var releasedByPreviousClaim = K8s.Pv("pv-data", claim: claim);
        releasedByPreviousClaim.Spec.ClaimRef.Uid = "uid-of-the-deleted-claim";

        Assert.Null(RelationshipResolver.FindBoundVolume(claim, [takenByAnotherClaim]));
        Assert.Null(RelationshipResolver.FindBoundVolume(claim, [takenInAnotherNamespace]));
        Assert.Null(RelationshipResolver.FindBoundVolume(claim, [releasedByPreviousClaim]));
    }

    [Fact]
    public void Pinned_node_names_come_from_hostname_expressions_and_name_fields()
    {
        static V1NodeSelectorRequirement Requirement(string key, string op, params string[] values) =>
            new() { Key = key, OperatorProperty = op, Values = values };

        var volume = K8s.Pv("pv-local");
        volume.Spec.NodeAffinity = new V1VolumeNodeAffinity
        {
            Required = new V1NodeSelector
            {
                NodeSelectorTerms =
                [
                    new V1NodeSelectorTerm
                    {
                        MatchExpressions =
                        [
                            Requirement("kubernetes.io/hostname", "In", "worker-1", "worker-2"),
                            Requirement("kubernetes.io/arch", "In", "arm64"),
                            // Says where the volume is not, which names no node.
                            Requirement("kubernetes.io/hostname", "NotIn", "worker-9"),
                        ],
                    },
                    new V1NodeSelectorTerm { MatchFields = [Requirement("metadata.name", "In", "worker-2", "worker-3")] },
                ],
            },
        };

        Assert.Equal(["worker-1", "worker-2", "worker-3"], RelationshipResolver.ScanPinnedNodeNames(volume));
        Assert.Empty(RelationshipResolver.ScanPinnedNodeNames(K8s.Pv("pv-anywhere")));
    }

    // ---- ConfigMap / Secret reference scanning ----

    [Fact]
    public void Config_references_cover_envFrom_env_and_volumes()
    {
        var spec = new V1PodSpec
        {
            Containers =
            [
                new V1Container
                {
                    Name = "app",
                    EnvFrom =
                    [
                        new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "app-config" } },
                        new V1EnvFromSource { SecretRef = new V1SecretEnvSource { Name = "app-secrets" } },
                    ],
                    Env =
                    [
                        new V1EnvVar { Name = "PLAIN", Value = "not-a-reference" },
                        new V1EnvVar
                        {
                            Name = "LOG_LEVEL",
                            ValueFrom = new V1EnvVarSource { ConfigMapKeyRef = new V1ConfigMapKeySelector { Name = "logging", Key = "level" } },
                        },
                        new V1EnvVar
                        {
                            Name = "DB_PASSWORD",
                            ValueFrom = new V1EnvVarSource { SecretKeyRef = new V1SecretKeySelector { Name = "db", Key = "password" } },
                        },
                        new V1EnvVar
                        {
                            Name = "POD_NAME",
                            ValueFrom = new V1EnvVarSource { FieldRef = new V1ObjectFieldSelector { FieldPath = "metadata.name" } },
                        },
                    ],
                },
            ],
            Volumes =
            [
                new V1Volume { Name = "config", ConfigMap = new V1ConfigMapVolumeSource { Name = "nginx-conf" } },
                new V1Volume { Name = "tls", Secret = new V1SecretVolumeSource { SecretName = "tls-cert" } },
                new V1Volume { Name = "scratch", EmptyDir = new V1EmptyDirVolumeSource() },
            ],
        };

        Assert.Equal(
            [
                new ConfigReference("ConfigMap", "app-config", null, "envFrom"),
                new ConfigReference("Secret", "app-secrets", null, "envFrom"),
                new ConfigReference("ConfigMap", "logging", "level", "env"),
                new ConfigReference("Secret", "db", "password", "env"),
                new ConfigReference("ConfigMap", "nginx-conf", null, "volume"),
                new ConfigReference("Secret", "tls-cert", null, "volume"),
            ],
            RelationshipResolver.ScanConfigReferences(spec));
    }

    [Fact]
    public void Config_references_are_collected_from_every_container()
    {
        var spec = new V1PodSpec
        {
            Containers =
            [
                new V1Container { Name = "app", EnvFrom = [new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "app-config" } }] },
                new V1Container { Name = "sidecar", EnvFrom = [new V1EnvFromSource { SecretRef = new V1SecretEnvSource { Name = "sidecar-token" } }] },
            ],
        };

        Assert.Equal(
            ["app-config", "sidecar-token"],
            RelationshipResolver.ScanConfigReferences(spec).Select(r => r.Name));
    }

    /// <summary>#53: a migration init container may be the only user of a Secret.</summary>
    [Fact]
    public void Config_references_include_init_containers_first()
    {
        var spec = new V1PodSpec
        {
            InitContainers =
            [
                new V1Container { Name = "migrate", EnvFrom = [new V1EnvFromSource { SecretRef = new V1SecretEnvSource { Name = "db-credentials" } }] },
            ],
            Containers =
            [
                new V1Container { Name = "app", EnvFrom = [new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "app-config" } }] },
            ],
        };

        Assert.Equal(
            ["db-credentials", "app-config"],
            RelationshipResolver.ScanConfigReferences(spec).Select(r => r.Name));
    }

    /// <summary>
    /// The details panel lists every way a pod uses a ConfigMap, so the scan itself does
    /// not de-duplicate (GraphBuilder does, when it turns references into edges).
    /// </summary>
    [Fact]
    public void Config_reference_used_in_two_ways_is_reported_twice()
    {
        var spec = new V1PodSpec
        {
            Containers =
            [
                new V1Container { Name = "app", EnvFrom = [new V1EnvFromSource { ConfigMapRef = new V1ConfigMapEnvSource { Name = "app-config" } }] },
            ],
            Volumes = [new V1Volume { Name = "config", ConfigMap = new V1ConfigMapVolumeSource { Name = "app-config" } }],
        };

        Assert.Equal(
            ["envFrom", "volume"],
            RelationshipResolver.ScanConfigReferences(spec).Select(r => r.Via));
    }

    [Fact]
    public void Pod_without_env_or_volumes_has_no_config_references()
    {
        var spec = new V1PodSpec { Containers = [K8s.Container()] };

        Assert.Empty(RelationshipResolver.ScanConfigReferences(spec));
    }

    // ---- Volume scanning ----

    [Fact]
    public void Standalone_volumes_are_emptyDir_and_hostPath_only()
    {
        var spec = new V1PodSpec
        {
            Containers = [K8s.Container()],
            Volumes =
            [
                new V1Volume { Name = "cache", EmptyDir = new V1EmptyDirVolumeSource() },
                new V1Volume { Name = "logs", HostPath = new V1HostPathVolumeSource { Path = "/var/log" } },
                new V1Volume { Name = "config", ConfigMap = new V1ConfigMapVolumeSource { Name = "app-config" } },
                new V1Volume { Name = "tls", Secret = new V1SecretVolumeSource { SecretName = "tls-cert" } },
                new V1Volume { Name = "data", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "data" } },
                new V1Volume { Name = "token", Projected = new V1ProjectedVolumeSource() },
            ],
        };

        Assert.Equal(
            [("cache", "EmptyDir", null), ("logs", "HostPath", "/var/log")],
            RelationshipResolver.ScanStandaloneVolumes(spec).Select(v => (v.Volume.Name, v.Type, v.SourceName)));
    }

    [Fact]
    public void Pod_without_volumes_has_no_standalone_volumes_or_claims()
    {
        var spec = new V1PodSpec { Containers = [K8s.Container()] };

        Assert.Empty(RelationshipResolver.ScanStandaloneVolumes(spec));
        Assert.Empty(RelationshipResolver.ScanPersistentVolumeClaimNames(spec, "web-1"));
    }

    [Fact]
    public void Persistent_volume_claim_names_are_listed_once_each()
    {
        var spec = new V1PodSpec
        {
            Containers = [K8s.Container()],
            Volumes =
            [
                new V1Volume { Name = "data", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "data" } },
                new V1Volume { Name = "data-again", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "data" } },
                new V1Volume { Name = "backup", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "backup" } },
                new V1Volume { Name = "cache", EmptyDir = new V1EmptyDirVolumeSource() },
            ],
        };

        Assert.Equal(["data", "backup"], RelationshipResolver.ScanPersistentVolumeClaimNames(spec, "db-0"));
    }

    /// <summary>#53: Kubernetes creates a generic ephemeral volume's claim as {pod}-{volume}.</summary>
    [Fact]
    public void Ephemeral_volume_claim_is_named_after_the_pod_and_the_volume()
    {
        var spec = new V1PodSpec
        {
            Containers = [K8s.Container()],
            Volumes =
            [
                new V1Volume { Name = "data", PersistentVolumeClaim = new V1PersistentVolumeClaimVolumeSource { ClaimName = "data" } },
                new V1Volume { Name = "scratch", Ephemeral = new V1EphemeralVolumeSource { VolumeClaimTemplate = new V1PersistentVolumeClaimTemplate() } },
            ],
        };

        Assert.Equal(["data", "web-1-scratch"], RelationshipResolver.ScanPersistentVolumeClaimNames(spec, "web-1"));
        Assert.Empty(RelationshipResolver.ScanStandaloneVolumes(spec));
    }

    /// <summary>#53: an emptyDir that only an init container (or a native sidecar) writes.</summary>
    [Fact]
    public void Mounting_containers_include_init_containers()
    {
        var spec = new V1PodSpec
        {
            InitContainers =
            [
                new V1Container { Name = "seed", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/seed" }] },
                new V1Container { Name = "log-shipper", RestartPolicy = "Always", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/logs" }] },
            ],
            Containers = [new V1Container { Name = "app", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/cache" }] }],
        };

        Assert.Equal(["seed", "log-shipper", "app"], RelationshipResolver.MountingContainers(spec, "cache"));
    }

    [Fact]
    public void Mounting_containers_are_those_with_a_mount_of_that_volume()
    {
        var spec = new V1PodSpec
        {
            Containers =
            [
                new V1Container { Name = "app", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/cache" }] },
                new V1Container { Name = "sidecar", VolumeMounts = [new V1VolumeMount { Name = "logs", MountPath = "/logs" }] },
                new V1Container { Name = "exporter", VolumeMounts = [new V1VolumeMount { Name = "cache", MountPath = "/data", ReadOnlyProperty = true }] },
                new V1Container { Name = "no-mounts" },
            ],
        };

        Assert.Equal(["app", "exporter"], RelationshipResolver.MountingContainers(spec, "cache"));
        Assert.Empty(RelationshipResolver.MountingContainers(spec, "unmounted"));
    }

    // ---- targetPort resolution ----

    [Fact]
    public void Numeric_target_port_resolves_to_the_container_declaring_it()
    {
        var pod = TwoContainerPod();
        var port = new V1ServicePort { Port = 80, TargetPort = 9113 };

        Assert.Equal((9113, "exporter"), RelationshipResolver.ResolveTargetPort(port, pod));
    }

    /// <summary>
    /// Declaring containerPort is optional in Kubernetes: the port still works, we just
    /// cannot tell which container listens on it.
    /// </summary>
    [Fact]
    public void Numeric_target_port_no_container_declares_keeps_the_port_without_a_container()
    {
        var pod = TwoContainerPod();
        var port = new V1ServicePort { Port = 80, TargetPort = 3000 };

        Assert.Equal((3000, null), RelationshipResolver.ResolveTargetPort(port, pod));
    }

    [Fact]
    public void Named_target_port_resolves_to_the_matching_container_port()
    {
        var pod = TwoContainerPod();

        Assert.Equal((8080, "app"), RelationshipResolver.ResolveTargetPort(new V1ServicePort { Port = 80, TargetPort = "http" }, pod));
        Assert.Equal((9113, "exporter"), RelationshipResolver.ResolveTargetPort(new V1ServicePort { Port = 9113, TargetPort = "metrics" }, pod));
    }

    [Fact]
    public void Named_target_port_no_container_declares_is_unresolved()
    {
        var pod = TwoContainerPod();
        var port = new V1ServicePort { Port = 80, TargetPort = "grpc" };

        Assert.Equal((null, null), RelationshipResolver.ResolveTargetPort(port, pod));
    }

    [Fact]
    public void Missing_target_port_is_unresolved()
    {
        var pod = TwoContainerPod();
        var port = new V1ServicePort { Port = 80 };

        Assert.Equal((null, null), RelationshipResolver.ResolveTargetPort(port, pod));
    }

    private static V1Pod TwoContainerPod() => K8s.Pod("web-1", spec: new V1PodSpec
    {
        Containers =
        [
            K8s.Container("app", "nginx:1.29", K8s.Port(8080, "http")),
            K8s.Container("exporter", "nginx-exporter:1.4", K8s.Port(9113, "metrics")),
            K8s.Container("no-ports", "busybox:1.37"),
        ],
    });
}
