import { X } from 'lucide-react'
import { ScrollArea } from '@/components/ui/scroll-area'
import { useGraphStore } from '@/graph/graphStore'
import { RESOURCE_META } from '@/nodes/resourceMeta'
import type { KubeNodeType } from '@/api/types'
import { NamespaceDetails } from './NamespaceDetails'
import { DeploymentDetails } from './DeploymentDetails'
import { ReplicaSetDetails } from './ReplicaSetDetails'
import { StatefulSetDetails } from './StatefulSetDetails'
import { DaemonSetDetails } from './DaemonSetDetails'
import { CronJobDetails } from './CronJobDetails'
import { JobDetails } from './JobDetails'
import { PodDetails } from './PodDetails'
import { ServiceDetails } from './ServiceDetails'
import { IngressDetails } from './IngressDetails'
import { IngressRouteDetails } from './IngressRouteDetails'
import { GatewayDetails } from './GatewayDetails'
import { HttpRouteDetails } from './HttpRouteDetails'
import { ConfigMapDetails } from './ConfigMapDetails'
import { SecretDetails } from './SecretDetails'
import { WorkerNodeDetails } from './WorkerNodeDetails'
import { VolumeDetails } from './VolumeDetails'
import { PersistentVolumeClaimDetails } from './PersistentVolumeClaimDetails'
import { PersistentVolumeDetails } from './PersistentVolumeDetails'

const DETAIL_COMPONENTS: Record<KubeNodeType, React.ComponentType<{ data: unknown }>> = {
  Namespace: NamespaceDetails,
  Deployment: DeploymentDetails,
  ReplicaSet: ReplicaSetDetails,
  StatefulSet: StatefulSetDetails,
  DaemonSet: DaemonSetDetails,
  CronJob: CronJobDetails,
  Job: JobDetails,
  Pod: PodDetails,
  Service: ServiceDetails,
  Ingress: IngressDetails,
  IngressRoute: IngressRouteDetails,
  Gateway: GatewayDetails,
  HTTPRoute: HttpRouteDetails,
  ConfigMap: ConfigMapDetails,
  Secret: SecretDetails,
  Node: WorkerNodeDetails,
  Volume: VolumeDetails,
  PersistentVolumeClaim: PersistentVolumeClaimDetails,
  PersistentVolume: PersistentVolumeDetails,
}

export function DetailsPanel() {
  const selectedNodeId = useGraphStore((s) => s.selectedNodeId)
  const setSelectedNodeId = useGraphStore((s) => s.setSelectedNodeId)
  const node = useGraphStore((s) => s.nodes.find((n) => n.id === s.selectedNodeId))

  if (!selectedNodeId || !node) return null

  const kubeType = node.type as KubeNodeType
  const meta = RESOURCE_META[kubeType]
  const Detail = DETAIL_COMPONENTS[kubeType]

  return (
    <div className="absolute right-3 top-3 bottom-3 z-20 flex w-[340px] flex-col overflow-hidden rounded-xl border border-border bg-card/95 shadow-2xl backdrop-blur-sm">
      <div
        className="flex items-center gap-2 border-b border-border px-4 py-3"
        style={{ background: `color-mix(in oklch, ${meta.accent} 12%, transparent)` }}
      >
        <meta.icon size={16} strokeWidth={2.25} style={{ color: meta.accent }} />
        <div className="min-w-0 flex-1">
          <div className="text-[10px] font-medium uppercase tracking-wide text-muted-foreground">{meta.label}</div>
          <div className="truncate text-sm font-semibold text-foreground">{node.data.label}</div>
        </div>
        <button
          onClick={() => setSelectedNodeId(null)}
          className="rounded-md p-1 text-muted-foreground hover:bg-accent hover:text-foreground"
        >
          <X size={16} />
        </button>
      </div>
      <ScrollArea className="flex-1">
        <div className="p-4">
          {/* Keyed by node: switching resources must not carry a panel's state (e.g. revealed
              Secret values) over to the next one of the same kind. */}
          <Detail key={node.id} data={node.data} />
        </div>
      </ScrollArea>
    </div>
  )
}
