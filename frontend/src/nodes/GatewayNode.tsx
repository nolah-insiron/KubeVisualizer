import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { GatewayNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'
import { gatewayStatus } from './shared/routeFormat'
import { StatusBadge } from './shared/StatusBadge'

type GatewayFlowData = GatewayNodeData & { label: string; dimmed?: boolean }

export function GatewayNode({ data, selected }: KubeNodeProps<GatewayFlowData>) {
  const meta = RESOURCE_META.Gateway
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Gateway"
      title={data.label}
      subtitle={<StatusBadge status={gatewayStatus(data.programmed)} />}
      selected={selected}
      dimmed={data.dimmed}
      hasTarget={false}
    >
      <FieldRow label="Class" value={data.gatewayClassName ?? '—'} />
      {data.listeners.map((listener) => (
        <FieldRow key={listener.name} label={listener.name} value={`${listener.protocol} :${listener.port}`} />
      ))}
    </NodeShell>
  )
}
