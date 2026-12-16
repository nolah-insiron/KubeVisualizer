import { Position } from '@xyflow/react'
import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { PersistentVolumeNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'
import { StatusBadge } from './shared/StatusBadge'

type PersistentVolumeFlowData = PersistentVolumeNodeData & { label: string; dimmed?: boolean }

export function PersistentVolumeNode({ data, selected }: KubeNodeProps<PersistentVolumeFlowData>) {
  const meta = RESOURCE_META.PersistentVolume
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="PV"
      title={data.label}
      subtitle={<StatusBadge status={data.phase} />}
      selected={selected}
      dimmed={data.dimmed}
      targetPosition={Position.Top}
      hasSource={false}
      width={220}
    >
      <FieldRow label="Capacity" value={data.capacity ?? '—'} />
      <FieldRow label="Storage class" value={data.storageClassName ?? '—'} />
      <FieldRow label="Source" value={data.sourceType} />
    </NodeShell>
  )
}
