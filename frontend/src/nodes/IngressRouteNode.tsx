import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { IngressRouteNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell } from './shared/NodeShell'
import { RouteRule } from './shared/RouteRule'

type IngressRouteFlowData = IngressRouteNodeData & { label: string; dimmed?: boolean }

export function IngressRouteNode({ data, selected }: KubeNodeProps<IngressRouteFlowData>) {
  const meta = RESOURCE_META.IngressRoute
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="IngressRoute"
      title={data.label}
      subtitle={data.entryPoints.join(', ') || 'all entry points'}
      selected={selected}
      dimmed={data.dimmed}
      hasTarget={false}
    >
      {data.routes.map((route, i) => (
        <RouteRule key={i} match={route.match ?? '—'} backends={route.services} routeNamespace={data.namespace} />
      ))}
    </NodeShell>
  )
}
