import type { NodeTypes } from '@xyflow/react'
import { NamespaceGroupNode } from './NamespaceGroupNode'
import { DeploymentNode } from './DeploymentNode'
import { ReplicaSetNode } from './ReplicaSetNode'
import { StatefulSetNode } from './StatefulSetNode'
import { DaemonSetNode } from './DaemonSetNode'
import { CronJobNode } from './CronJobNode'
import { JobNode } from './JobNode'
import { PodNode } from './PodNode'
import { ServiceNode } from './ServiceNode'
import { IngressNode } from './IngressNode'
import { IngressRouteNode } from './IngressRouteNode'
import { GatewayNode } from './GatewayNode'
import { HttpRouteNode } from './HttpRouteNode'
import { ConfigMapNode } from './ConfigMapNode'
import { SecretNode } from './SecretNode'
import { WorkerNodeNode } from './WorkerNodeNode'
import { VolumeNode } from './VolumeNode'
import { PersistentVolumeClaimNode } from './PersistentVolumeClaimNode'
import { PersistentVolumeNode } from './PersistentVolumeNode'

export const nodeTypes: NodeTypes = {
  Namespace: NamespaceGroupNode,
  Deployment: DeploymentNode,
  ReplicaSet: ReplicaSetNode,
  StatefulSet: StatefulSetNode,
  DaemonSet: DaemonSetNode,
  CronJob: CronJobNode,
  Job: JobNode,
  Pod: PodNode,
  Service: ServiceNode,
  Ingress: IngressNode,
  IngressRoute: IngressRouteNode,
  Gateway: GatewayNode,
  HTTPRoute: HttpRouteNode,
  ConfigMap: ConfigMapNode,
  Secret: SecretNode,
  Node: WorkerNodeNode,
  Volume: VolumeNode,
  PersistentVolumeClaim: PersistentVolumeClaimNode,
  PersistentVolume: PersistentVolumeNode,
}
