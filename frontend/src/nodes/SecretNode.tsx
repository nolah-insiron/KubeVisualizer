import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { SecretNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell } from './shared/NodeShell'

type SecretFlowData = SecretNodeData & { label: string; dimmed?: boolean }

export function SecretNode({ data, selected }: KubeNodeProps<SecretFlowData>) {
  const meta = RESOURCE_META.Secret
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Secret"
      title={data.label}
      subtitle={`${data.keys.length} key${data.keys.length === 1 ? '' : 's'} · Values hidden`}
      selected={selected}
      dimmed={data.dimmed}
      hasSource={false}
      width={200}
    >
      <div className="truncate text-xs text-muted-foreground">{data.keys.join(', ') || '—'}</div>
    </NodeShell>
  )
}
