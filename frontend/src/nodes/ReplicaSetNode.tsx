import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { ReplicaSetNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'

type ReplicaSetFlowData = ReplicaSetNodeData & { label: string; dimmed?: boolean }

export function ReplicaSetNode({ data, selected }: KubeNodeProps<ReplicaSetFlowData>) {
  const meta = RESOURCE_META.ReplicaSet
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="ReplicaSet"
      title={data.label}
      subtitle={data.ownerDeployment ? `owned by ${data.ownerDeployment}` : undefined}
      selected={selected}
      dimmed={data.dimmed}
    >
      <FieldRow label="Ready" value={`${data.readyReplicas} / ${data.desiredReplicas}`} />
    </NodeShell>
  )
}
