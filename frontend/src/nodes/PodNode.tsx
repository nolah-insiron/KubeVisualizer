import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { PodNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'
import { StatusBadge } from './shared/StatusBadge'

type PodFlowData = PodNodeData & { label: string; dimmed?: boolean }

export function PodNode({ data, selected }: KubeNodeProps<PodFlowData>) {
  const meta = RESOURCE_META.Pod
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Pod"
      title={data.label}
      subtitle={<StatusBadge status={data.phase} />}
      selected={selected}
      dimmed={data.dimmed}
    >
      <FieldRow label="IP" value={data.podIP ?? '—'} />
      <FieldRow label="Node" value={data.nodeName ?? '—'} />
      <FieldRow label="Restarts" value={data.restartCount} />
      {data.containers.length > 0 && (
        <div className="mt-1.5 border-t border-border pt-1.5">
          <div className="mb-1 text-[10px] font-medium uppercase tracking-wide text-muted-foreground">
            Containers
          </div>
          {data.containers.map((c) => (
            <div key={c.name} className="flex items-center justify-between text-xs">
              <span className="truncate text-foreground">
                <span className="text-muted-foreground">└─ </span>
                {c.name}
              </span>
              <span className="shrink-0 text-muted-foreground">
                {c.ports.map((p) => `:${p.containerPort}`).join(' ') || '—'}
              </span>
            </div>
          ))}
        </div>
      )}
    </NodeShell>
  )
}
