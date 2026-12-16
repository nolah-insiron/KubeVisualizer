// Mirrors backend/Models/KubeGraph.cs and backend/Models/NodeData/*.cs.
// The frontend never inspects raw Kubernetes objects - only this flat shape.

export type KubeNodeType =
  | 'Namespace'
  | 'Deployment'
  | 'ReplicaSet'
  | 'StatefulSet'
  | 'DaemonSet'
  | 'CronJob'
  | 'Job'
  | 'Pod'
  | 'Service'
  | 'Ingress'
  | 'IngressRoute'
  | 'Gateway'
  | 'HTTPRoute'
  | 'ConfigMap'
  | 'Secret'
  | 'Node'
  | 'Volume'
  | 'PersistentVolumeClaim'
  | 'PersistentVolume'

export interface KubeGraph {
  nodes: KubeNode[]
  edges: KubeEdge[]
}

export interface KubeNode {
  id: string
  type: KubeNodeType
  name: string
  data: unknown
}

export type EdgeRelation = 'owns' | 'selects' | 'routes' | 'references' | 'mounts' | 'binds' | 'scheduled-on'

export interface ServicePortMapping {
  servicePort: number
  targetPort: string
  resolvedContainerPort: number | null
  containerName: string | null
  protocol: string
}

export interface KubeEdge {
  source: string
  target: string
  relation: EdgeRelation
  data?: { ports: ServicePortMapping[] } | null
}

export interface ContainerPortInfo {
  name: string | null
  containerPort: number
  protocol: string
}

export interface ContainerInfo {
  name: string
  image: string
  ready: boolean
  restartCount: number
  state: string
  ports: ContainerPortInfo[]
}

export interface ConfigReference {
  kind: 'ConfigMap' | 'Secret'
  name: string
  key: string | null
  via: 'envFrom' | 'env' | 'volume'
}

export interface VolumeMountInfo {
  volumeName: string
  containerName: string
  mountPath: string
  readOnly: boolean
}

export interface ServicePortInfo {
  name: string | null
  port: number
  targetPort: string
  protocol: string
  nodePort: number | null
}

export interface IngressPathInfo {
  path: string | null
  pathType: string | null
  serviceName: string
  servicePort: string
}

export interface IngressRuleInfo {
  host: string | null
  paths: IngressPathInfo[]
}

export interface NamespaceNodeData {
  status: string
  labels: Record<string, string>
}

export interface WorkerNodeData {
  ready: boolean
  roles: string[]
  kubeletVersion: string
  internalIP: string | null
  osImage: string
  cpuAllocatable: string | null
  memoryAllocatable: string | null
  podsAllocatable: string | null
  labels: Record<string, string>
}

export interface DeploymentNodeData {
  namespace: string
  desiredReplicas: number
  readyReplicas: number
  availableReplicas: number
  updatedReplicas: number
  strategy: string
  selector: Record<string, string>
  images: string[]
  latestReplicaSetName: string | null
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface ReplicaSetNodeData {
  namespace: string
  desiredReplicas: number
  readyReplicas: number
  availableReplicas: number
  ownerDeployment: string | null
  labels: Record<string, string>
}

export interface VolumeClaimTemplateInfo {
  name: string
  requestedStorage: string | null
  storageClassName: string | null
  accessModes: string[]
  /** PVCs created from this template so far ({template}-{statefulset}-{ordinal}). */
  claims: string[]
}

export interface StatefulSetNodeData {
  namespace: string
  desiredReplicas: number
  readyReplicas: number
  availableReplicas: number
  updatedReplicas: number
  serviceName: string | null
  updateStrategy: string
  podManagementPolicy: string
  selector: Record<string, string>
  images: string[]
  volumeClaimTemplates: VolumeClaimTemplateInfo[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface DaemonSetNodeData {
  namespace: string
  desiredScheduled: number
  currentScheduled: number
  ready: number
  available: number
  upToDate: number
  misscheduled: number
  updateStrategy: string
  selector: Record<string, string>
  images: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface JobNodeData {
  namespace: string
  status: 'Complete' | 'Failed' | 'Suspended' | 'Running' | 'Pending'
  /** null for a work-queue Job, which is done as soon as one pod succeeds. */
  completions: number | null
  parallelism: number
  active: number
  succeeded: number
  failed: number
  startTime: string | null
  completionTime: string | null
  ownerCronJob: string | null
  images: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface CronJobNodeData {
  namespace: string
  schedule: string
  timeZone: string | null
  suspended: boolean
  concurrencyPolicy: string
  activeJobs: number
  lastScheduleTime: string | null
  lastSuccessfulTime: string | null
  images: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface PodNodeData {
  namespace: string
  phase: string
  podIP: string | null
  hostIP: string | null
  nodeName: string | null
  restartCount: number
  containers: ContainerInfo[]
  configReferences: ConfigReference[]
  volumes: VolumeMountInfo[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface ServiceNodeData {
  namespace: string
  type: string
  clusterIP: string | null
  ports: ServicePortInfo[]
  selector: Record<string, string>
  endpointPodIps: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface IngressNodeData {
  namespace: string
  ingressClass: string | null
  rules: IngressRuleInfo[]
  loadBalancerIngressIps: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

/** Where a route sends traffic. `kind` is `Service` unless it is something the graph has no node for. */
export interface RouteBackendInfo {
  kind: string
  namespace: string
  name: string
  port: string | null
  weight: number | null
}

export interface IngressRouteRuleInfo {
  match: string | null
  priority: number | null
  services: RouteBackendInfo[]
  middlewares: string[]
}

/** Traefik IngressRoute (traefik.io/v1alpha1). */
export interface IngressRouteNodeData {
  namespace: string
  entryPoints: string[]
  routes: IngressRouteRuleInfo[]
  tlsSecretName: string | null
  tlsCertResolver: string | null
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface GatewayListenerInfo {
  name: string
  port: number
  protocol: string
  hostname: string | null
}

/** Gateway API Gateway (gateway.networking.k8s.io/v1). */
export interface GatewayNodeData {
  namespace: string
  gatewayClassName: string | null
  listeners: GatewayListenerInfo[]
  addresses: string[]
  /** null while no controller has reported a Programmed condition. */
  programmed: boolean | null
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface HttpRouteParentInfo {
  kind: string
  namespace: string
  name: string
  sectionName: string | null
}

export interface HttpRouteRuleInfo {
  /** One entry per match, e.g. "PathPrefix /api" or "GET Exact /health". */
  matches: string[]
  backends: RouteBackendInfo[]
}

/** Gateway API HTTPRoute (gateway.networking.k8s.io/v1). */
export interface HttpRouteNodeData {
  namespace: string
  hostnames: string[]
  parents: HttpRouteParentInfo[]
  rules: HttpRouteRuleInfo[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface ConfigMapNodeData {
  namespace: string
  keys: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface SecretNodeData {
  namespace: string
  type: string
  keys: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}

export interface VolumeNodeData {
  namespace: string
  volumeType: string
  sourceName: string | null
  mountedByContainers: string[]
}

export interface PersistentVolumeClaimNodeData {
  namespace: string
  phase: string
  requestedStorage: string | null
  capacityStorage: string | null
  storageClassName: string | null
  accessModes: string[]
  boundVolumeName: string | null
  labels: Record<string, string>
}

/** The StorageClass a PersistentVolume was provisioned from. */
export interface StorageClassInfo {
  provisioner: string
  reclaimPolicy: string
  volumeBindingMode: string
  allowVolumeExpansion: boolean
  isDefault: boolean
}

/** Cluster-scoped, so no `namespace` - the claim it is bound to has one. */
export interface PersistentVolumeNodeData {
  phase: string
  capacity: string | null
  accessModes: string[]
  reclaimPolicy: string
  volumeMode: string
  storageClassName: string | null
  /** null for a class-less volume or when that class no longer exists. */
  storageClass: StorageClassInfo | null
  /** NFS, HostPath, Local, CSI, iSCSI or Other. */
  sourceType: string
  /** e.g. server + path for NFS, driver + volumeHandle for CSI. */
  sourceDetails: Record<string, string>
  claimNamespace: string | null
  claimName: string | null
  /** Nodes the volume's node affinity pins it to (node-local storage). */
  nodeNames: string[]
  labels: Record<string, string>
  annotations: Record<string, string>
}
