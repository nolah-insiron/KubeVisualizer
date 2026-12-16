import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { CronJobNodeData } from '@/api/types'
import { formatDateTime } from '@/lib/time'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell, FieldRow } from './shared/NodeShell'
import { StatusBadge } from './shared/StatusBadge'

type CronJobFlowData = CronJobNodeData & { label: string; dimmed?: boolean }

export function CronJobNode({ data, selected }: KubeNodeProps<CronJobFlowData>) {
  const meta = RESOURCE_META.CronJob
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="CronJob"
      title={data.label}
      subtitle={<StatusBadge status={data.suspended ? 'Suspended' : 'Scheduled'} />}
      selected={selected}
      dimmed={data.dimmed}
    >
      <FieldRow label="Schedule" value={<span className="font-mono">{data.schedule}</span>} />
      <FieldRow label="Last run" value={formatDateTime(data.lastScheduleTime) ?? 'never'} />
      <FieldRow label="Active jobs" value={data.activeJobs} />
    </NodeShell>
  )
}
