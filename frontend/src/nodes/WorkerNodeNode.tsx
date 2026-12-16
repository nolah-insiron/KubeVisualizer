import { Position } from '@xyflow/react'
import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { WorkerNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'
import { StatusBadge } from './shared/StatusBadge'

type WorkerNodeFlowData = WorkerNodeData & { label: string; dimmed?: boolean }

export function WorkerNodeNode({ data, selected }: KubeNodeProps<WorkerNodeFlowData>) {
  const meta = RESOURCE_META.Node
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind={data.roles.join(', ') || 'Node'}
      title={data.label}
      subtitle={<StatusBadge status={data.ready ? 'Ready' : 'NotReady'} />}
      selected={selected}
      dimmed={data.dimmed}
      targetPosition={Position.Top}
      hasSource={false}
    >
      <FieldRow label="Internal IP" value={data.internalIP ?? '—'} />
      <FieldRow label="Kubelet" value={data.kubeletVersion} />
      <FieldRow label="Pods" value={data.podsAllocatable ?? '—'} />
    </NodeShell>
  )
}
