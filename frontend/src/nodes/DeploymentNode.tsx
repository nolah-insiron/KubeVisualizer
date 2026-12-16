import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { DeploymentNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'

type DeploymentFlowData = DeploymentNodeData & { label: string; dimmed?: boolean }

export function DeploymentNode({ data, selected }: KubeNodeProps<DeploymentFlowData>) {
  const meta = RESOURCE_META.Deployment
  const healthy = data.readyReplicas >= data.desiredReplicas && data.desiredReplicas > 0

  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Deployment"
      title={data.label}
      subtitle={data.images[0]}
      selected={selected}
      dimmed={data.dimmed}
    >
      <FieldRow
        label="Ready"
        value={
          <span className={healthy ? 'text-emerald-400' : 'text-amber-400'}>
            {data.readyReplicas} / {data.desiredReplicas}
          </span>
        }
      />
      <FieldRow label="Available" value={data.availableReplicas} />
      {data.latestReplicaSetName && <FieldRow label="ReplicaSet" value={data.latestReplicaSetName} />}
    </NodeShell>
  )
}
