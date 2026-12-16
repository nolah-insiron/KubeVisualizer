import type { StatefulSetNodeData } from '@/api/types'
import { Section, Row, KeyValueList, TagList } from './shared'

export function StatefulSetDetails({ data }: { data: unknown }) {
  const d = data as StatefulSetNodeData
  return (
    <>
      <Section title="Replicas">
        <Row label="Desired" value={d.desiredReplicas} />
        <Row label="Ready" value={d.readyReplicas} />
        <Row label="Available" value={d.availableReplicas} />
        <Row label="Updated" value={d.updatedReplicas} />
      </Section>
      <Section title="Rollout">
        <Row label="Update strategy" value={d.updateStrategy} />
        <Row label="Pod management" value={d.podManagementPolicy} />
        <Row label="Governing Service" value={d.serviceName || null} />
      </Section>
      <Section title="Images">
        <TagList items={d.images} />
      </Section>
      {d.volumeClaimTemplates.length > 0 && (
        <Section title="Volume claim templates">
          <div className="space-y-2">
            {d.volumeClaimTemplates.map((template) => (
              <div key={template.name} className="rounded-lg border border-border p-2">
                <div className="mb-1 text-xs font-semibold text-foreground">{template.name}</div>
                <div className="mb-1.5 text-[11px] text-muted-foreground">
                  {[template.requestedStorage, template.storageClassName ?? 'default class', template.accessModes.join(', ')]
                    .filter(Boolean)
                    .join(' · ')}
                </div>
                {/* One PVC per pod ordinal; they outlive a scale-down, so there can be more claims than pods. */}
                <TagList items={template.claims} />
              </div>
            ))}
          </div>
        </Section>
      )}
      <Section title="Selector">
        <KeyValueList entries={d.selector} />
      </Section>
      <Section title="Labels">
        <KeyValueList entries={d.labels} />
      </Section>
    </>
  )
}
