import type { DaemonSetNodeData } from '@/api/types'
import { Section, Row, KeyValueList, TagList } from './shared'

export function DaemonSetDetails({ data }: { data: unknown }) {
  const d = data as DaemonSetNodeData
  return (
    <>
      <Section title="Pods">
        <Row label="Desired" value={d.desiredScheduled} />
        <Row label="Current" value={d.currentScheduled} />
        <Row label="Ready" value={d.ready} />
        <Row label="Available" value={d.available} />
        <Row label="Up to date" value={d.upToDate} />
        <Row label="Misscheduled" value={d.misscheduled} />
      </Section>
      <Section title="Rollout">
        <Row label="Update strategy" value={d.updateStrategy} />
      </Section>
      <Section title="Images">
        <TagList items={d.images} />
      </Section>
      <Section title="Selector">
        <KeyValueList entries={d.selector} />
      </Section>
      <Section title="Labels">
        <KeyValueList entries={d.labels} />
      </Section>
    </>
  )
}
