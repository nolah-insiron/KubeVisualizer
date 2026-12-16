import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { IngressNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'

type IngressFlowData = IngressNodeData & { label: string; dimmed?: boolean }

export function IngressNode({ data, selected }: KubeNodeProps<IngressFlowData>) {
  const meta = RESOURCE_META.Ingress
  const firstRule = data.rules[0]

  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Ingress"
      title={data.label}
      subtitle={firstRule?.host ?? '*'}
      selected={selected}
      dimmed={data.dimmed}
      hasTarget={false}
    >
      {data.rules.flatMap((r) =>
        r.paths.map((p, i) => (
          <FieldRow key={`${r.host}-${i}`} label={p.path ?? '/'} value={`${p.serviceName}:${p.servicePort}`} />
        )),
      )}
    </NodeShell>
  )
}
