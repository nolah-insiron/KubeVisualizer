import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { NamespaceNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'

type NamespaceFlowData = NamespaceNodeData & { label: string; dimmed?: boolean }

export function NamespaceGroupNode({ data, selected }: KubeNodeProps<NamespaceFlowData>) {
  const meta = RESOURCE_META.Namespace
  return (
    <div
      className="h-full w-full rounded-2xl border border-dashed bg-secondary/20 backdrop-blur-[1px] transition-opacity duration-200"
      style={{
        borderColor: selected ? meta.accent : 'color-mix(in oklch, var(--color-border) 150%, transparent)',
        opacity: data.dimmed ? 0.35 : 1,
      }}
    >
      <div
        className="flex items-center gap-2 rounded-t-2xl px-3 py-1.5"
        style={{ background: `color-mix(in oklch, ${meta.accent} 10%, transparent)` }}
      >
        <meta.icon size={14} strokeWidth={2} style={{ color: meta.accent }} />
        <span className="text-xs font-semibold tracking-wide text-foreground">namespace: {data.label}</span>
        <span className="ml-auto text-[10px] uppercase tracking-wide text-muted-foreground">{data.status}</span>
      </div>
    </div>
  )
}
