import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { PersistentVolumeClaimNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'
import { StatusBadge } from './shared/StatusBadge'

type PersistentVolumeClaimFlowData = PersistentVolumeClaimNodeData & { label: string; dimmed?: boolean }

export function PersistentVolumeClaimNode({ data, selected }: KubeNodeProps<PersistentVolumeClaimFlowData>) {
  const meta = RESOURCE_META.PersistentVolumeClaim
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="PVC"
      title={data.label}
      subtitle={<StatusBadge status={data.phase} />}
      selected={selected}
      dimmed={data.dimmed}
      width={220}
    >
      <FieldRow label="Capacity" value={data.capacityStorage ?? data.requestedStorage ?? '—'} />
      <FieldRow label="Storage class" value={data.storageClassName ?? 'default'} />
      {data.accessModes.length > 0 && <FieldRow label="Access" value={data.accessModes.join(', ')} />}
    </NodeShell>
  )
}
