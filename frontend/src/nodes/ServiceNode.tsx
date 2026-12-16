import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { ServiceNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'

type ServiceFlowData = ServiceNodeData & { label: string; dimmed?: boolean }

export function ServiceNode({ data, selected }: KubeNodeProps<ServiceFlowData>) {
  const meta = RESOURCE_META.Service
  const selectorText = Object.entries(data.selector)
    .map(([k, v]) => `${k}=${v}`)
    .join(', ')

  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Service"
      title={data.label}
      subtitle={data.type}
      selected={selected}
      dimmed={data.dimmed}
    >
      {data.ports.map((p, i) => (
        <FieldRow key={i} label={p.name ?? 'port'} value={`${p.port} → ${p.targetPort}`} />
      ))}
      {selectorText && (
        <div className="mt-1.5 border-t border-border pt-1.5">
          <div className="mb-0.5 text-[10px] font-medium uppercase tracking-wide text-muted-foreground">
            Selector
          </div>
          <div className="truncate text-xs text-foreground">{selectorText}</div>
        </div>
      )}
    </NodeShell>
  )
}
