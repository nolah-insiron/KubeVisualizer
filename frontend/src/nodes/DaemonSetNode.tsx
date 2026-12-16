import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { DaemonSetNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'

type DaemonSetFlowData = DaemonSetNodeData & { label: string; dimmed?: boolean }

export function DaemonSetNode({ data, selected }: KubeNodeProps<DaemonSetFlowData>) {
  const meta = RESOURCE_META.DaemonSet
  // A DaemonSet whose node selector matches no node wants 0 pods - that is not a failure.
  const healthy = data.ready >= data.desiredScheduled

  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="DaemonSet"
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
            {data.ready} / {data.desiredScheduled}
          </span>
        }
      />
      <FieldRow label="Up to date" value={data.upToDate} />
      <FieldRow label="Available" value={data.available} />
    </NodeShell>
  )
}
