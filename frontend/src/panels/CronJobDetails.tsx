import type { CronJobNodeData } from '@/api/types'
import { formatDateTime } from '@/lib/time'
import { StatusBadge } from '@/nodes/shared/StatusBadge'
import { Section, Row, KeyValueList, TagList } from './shared'

export function CronJobDetails({ data }: { data: unknown }) {
  const d = data as CronJobNodeData
  return (
    <>
      <Section title="Schedule">
        <Row label="Schedule" value={<span className="font-mono">{d.schedule}</span>} />
        <Row label="Time zone" value={d.timeZone ?? 'controller default'} />
        <Row label="Status" value={<StatusBadge status={d.suspended ? 'Suspended' : 'Scheduled'} />} />
        <Row label="Concurrency" value={d.concurrencyPolicy} />
      </Section>
      <Section title="Runs">
        <Row label="Active jobs" value={d.activeJobs} />
        <Row label="Last scheduled" value={formatDateTime(d.lastScheduleTime) ?? 'never'} />
        <Row label="Last successful" value={formatDateTime(d.lastSuccessfulTime) ?? 'never'} />
      </Section>
      <Section title="Images">
        <TagList items={d.images} />
      </Section>
      <Section title="Labels">
        <KeyValueList entries={d.labels} />
      </Section>
    </>
  )
}
