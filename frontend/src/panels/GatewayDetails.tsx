import type { GatewayNodeData } from '@/api/types'
import { gatewayStatus } from '@/nodes/shared/routeFormat'
import { StatusBadge } from '@/nodes/shared/StatusBadge'
import { Section, Row, KeyValueList } from './shared'

export function GatewayDetails({ data }: { data: unknown }) {
  const d = data as GatewayNodeData
  return (
    <>
      <Section title="Overview">
        <Row label="Status" value={<StatusBadge status={gatewayStatus(d.programmed)} />} />
        <Row label="Class" value={d.gatewayClassName} />
        <Row label="Addresses" value={d.addresses.join(', ') || null} />
      </Section>

      <Section title="Listeners">
        <div className="space-y-2">
          {d.listeners.map((listener) => (
            <div key={listener.name} className="rounded-lg border border-border p-2">
              <div className="mb-1 text-xs font-semibold text-foreground">{listener.name}</div>
              <div className="text-[11px] text-muted-foreground">
                {listener.protocol} :{listener.port} · {listener.hostname ?? 'any hostname'}
              </div>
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
