import type { PersistentVolumeNodeData } from '@/api/types'
import { StatusBadge } from '@/nodes/shared/StatusBadge'
import { Section, Row, KeyValueList, TagList } from './shared'

export function PersistentVolumeDetails({ data }: { data: unknown }) {
  const d = data as PersistentVolumeNodeData
  return (
    <>
      <Section title="Status">
        <Row label="Phase" value={<StatusBadge status={d.phase} />} />
        <Row label="Claim" value={d.claimName ? `${d.claimNamespace}/${d.claimName}` : null} />
      </Section>
      <Section title="Storage">
        <Row label="Capacity" value={d.capacity} />
        <Row label="Access modes" value={d.accessModes.join(', ') || '—'} />
        <Row label="Reclaim policy" value={d.reclaimPolicy} />
        <Row label="Volume mode" value={d.volumeMode} />
      </Section>
      <Section title="Storage class">
        <Row label="Name" value={d.storageClassName ?? 'none'} />
        {d.storageClass ? (
          <>
            <Row label="Provisioner" value={d.storageClass.provisioner} />
            <Row label="Binding mode" value={d.storageClass.volumeBindingMode} />
            <Row label="Class reclaim policy" value={d.storageClass.reclaimPolicy} />
            <Row label="Expansion" value={d.storageClass.allowVolumeExpansion ? 'allowed' : 'not allowed'} />
            <Row label="Default class" value={d.storageClass.isDefault ? 'yes' : 'no'} />
          </>
        ) : (
          d.storageClassName && <div className="text-sm text-muted-foreground">This class no longer exists.</div>
        )}
      </Section>
      <Section title={`Source: ${d.sourceType}`}>
        <KeyValueList entries={d.sourceDetails} />
      </Section>
      {d.nodeNames.length > 0 && (
        <Section title="Pinned to nodes">
          <TagList items={d.nodeNames} />
        </Section>
      )}
      <Section title="Labels">
        <KeyValueList entries={d.labels} />
      </Section>
    </>
  )
}
