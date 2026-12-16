import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { StatefulSetNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'

type StatefulSetFlowData = StatefulSetNodeData & { label: string; dimmed?: boolean }

export function StatefulSetNode({ data, selected }: KubeNodeProps<StatefulSetFlowData>) {
  const meta = RESOURCE_META.StatefulSet
  const healthy = data.readyReplicas >= data.desiredReplicas && data.desiredReplicas > 0

  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="StatefulSet"
      title={data.label}
      subtitle={data.images[0]}
      selected={selected}
      dimmed={data.dimmed}
      width={260}
    >
      <FieldRow
        label="Ready"
        value={
          <span className={healthy ? 'text-emerald-400' : 'text-amber-400'}>
            {data.readyReplicas} / {data.desiredReplicas}
          </span>
        }
      />
      <FieldRow label="Service" value={data.serviceName || '—'} />
      <FieldRow
        label="Claim templates"
        value={data.volumeClaimTemplates.map((t) => t.name).join(', ') || '—'}
      />
    </NodeShell>
  )
}
