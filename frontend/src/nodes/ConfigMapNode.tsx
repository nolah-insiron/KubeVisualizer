import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { ConfigMapNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell } from './shared/NodeShell'

type ConfigMapFlowData = ConfigMapNodeData & { label: string; dimmed?: boolean }

export function ConfigMapNode({ data, selected }: KubeNodeProps<ConfigMapFlowData>) {
  const meta = RESOURCE_META.ConfigMap
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="ConfigMap"
      title={data.label}
      subtitle={`${data.keys.length} key${data.keys.length === 1 ? '' : 's'}`}
      selected={selected}
      dimmed={data.dimmed}
      hasSource={false}
      width={200}
    >
      <div className="truncate text-xs text-muted-foreground">{data.keys.join(', ') || '—'}</div>
    </NodeShell>
  )
}
