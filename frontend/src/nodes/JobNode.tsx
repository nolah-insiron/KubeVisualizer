import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { JobNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'
import { StatusBadge } from './shared/StatusBadge'

type JobFlowData = JobNodeData & { label: string; dimmed?: boolean }

export function JobNode({ data, selected }: KubeNodeProps<JobFlowData>) {
  const meta = RESOURCE_META.Job
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Job"
      title={data.label}
      subtitle={<StatusBadge status={data.status} />}
      selected={selected}
      dimmed={data.dimmed}
    >
      <FieldRow
        label="Succeeded"
        value={data.completions === null ? data.succeeded : `${data.succeeded} / ${data.completions}`}
      />
      <FieldRow label="Active" value={data.active} />
      <FieldRow label="Failed" value={<span className={data.failed > 0 ? 'text-red-400' : undefined}>{data.failed}</span>} />
    </NodeShell>
  )
}
