import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { HttpRouteNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell } from './shared/NodeShell'
import { RouteRule } from './shared/RouteRule'

type HttpRouteFlowData = HttpRouteNodeData & { label: string; dimmed?: boolean }

export function HttpRouteNode({ data, selected }: KubeNodeProps<HttpRouteFlowData>) {
  const meta = RESOURCE_META.HTTPRoute
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="HTTPRoute"
      title={data.label}
      subtitle={data.hostnames.join(', ') || '*'}
      selected={selected}
      dimmed={data.dimmed}
    >
      {data.rules.map((rule, i) => (
        <RouteRule
          key={i}
          match={rule.matches.join(' | ') || 'PathPrefix /'}
          backends={rule.backends}
          routeNamespace={data.namespace}
        />
      ))}
    </NodeShell>
  )
}
