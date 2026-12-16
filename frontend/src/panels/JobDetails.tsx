import type { JobNodeData } from '@/api/types'
import { formatDateTime } from '@/lib/time'
import { StatusBadge } from '@/nodes/shared/StatusBadge'
import { Section, Row, KeyValueList, TagList } from './shared'

export function JobDetails({ data }: { data: unknown }) {
  const d = data as JobNodeData
  return (
    <>
      <Section title="Status">
        <Row label="Status" value={<StatusBadge status={d.status} />} />
        <Row label="Started" value={formatDateTime(d.startTime)} />
        <Row label="Completed" value={formatDateTime(d.completionTime)} />
        <Row label="CronJob" value={d.ownerCronJob} />
      </Section>
      <Section title="Pods">
        <Row label="Completions" value={d.completions ?? 'any one pod'} />
        <Row label="Parallelism" value={d.parallelism} />
        <Row label="Active" value={d.active} />
        <Row label="Succeeded" value={d.succeeded} />
        <Row label="Failed" value={d.failed} />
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
