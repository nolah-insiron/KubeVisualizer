import type { HttpRouteNodeData } from '@/api/types'
import { formatBackend } from '@/nodes/shared/routeFormat'
import { Section, KeyValueList, TagList } from './shared'

export function HttpRouteDetails({ data }: { data: unknown }) {
  const d = data as HttpRouteNodeData
  return (
    <>
      <Section title="Hostnames">
        {d.hostnames.length > 0 ? <TagList items={d.hostnames} /> : <div className="text-sm text-muted-foreground">Any</div>}
      </Section>

      <Section title="Parents">
        {d.parents.length === 0 && <div className="text-sm text-muted-foreground">None</div>}
        {d.parents.map((parent, i) => (
          <div key={i} className="break-all text-sm text-foreground">
            {parent.kind} {parent.namespace}/{parent.name}
            {parent.sectionName && <span className="text-muted-foreground"> · listener {parent.sectionName}</span>}
          </div>
        ))}
      </Section>

      <Section title="Rules">
        <div className="space-y-2">
          {d.rules.map((rule, i) => (
            <div key={i} className="rounded-lg border border-border p-2">
              <div className="mb-1 break-all font-mono text-xs font-semibold text-foreground">
                {rule.matches.join(' | ') || 'PathPrefix /'}
              </div>
              {rule.backends.map((backend, j) => (
                <div key={j} className="break-all text-[11px] text-muted-foreground">
                  → {formatBackend(backend, d.namespace)}
                  {backend.weight !== null && ` · weight ${backend.weight}`}
                </div>
              ))}
            </div>
          ))}
        </div>
      </Section>

      <Section title="Labels">
        <KeyValueList entries={d.labels} />
      </Section>
    </>
  )
}
