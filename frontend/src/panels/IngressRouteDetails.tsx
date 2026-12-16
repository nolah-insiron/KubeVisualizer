import type { IngressRouteNodeData } from '@/api/types'
import { formatBackend } from '@/nodes/shared/routeFormat'
import { Section, Row, KeyValueList } from './shared'

export function IngressRouteDetails({ data }: { data: unknown }) {
  const d = data as IngressRouteNodeData
  return (
    <>
      <Section title="Overview">
        <Row label="Entry points" value={d.entryPoints.join(', ') || 'all'} />
        <Row label="TLS secret" value={d.tlsSecretName} />
        <Row label="Cert resolver" value={d.tlsCertResolver} />
      </Section>

      <Section title="Routes">
        <div className="space-y-2">
          {d.routes.map((route, i) => (
            <div key={i} className="rounded-lg border border-border p-2">
              <div className="mb-1 break-all font-mono text-xs font-semibold text-foreground">{route.match ?? '—'}</div>
              {route.services.map((service, j) => (
                <div key={j} className="break-all text-[11px] text-muted-foreground">
                  → {formatBackend(service, d.namespace)}
                  {service.weight !== null && ` · weight ${service.weight}`}
                </div>
              ))}
              {route.middlewares.length > 0 && (
                <div className="mt-1 break-all text-[11px] text-muted-foreground">
                  Middlewares: {route.middlewares.join(', ')}
                </div>
              )}
              {route.priority !== null && (
                <div className="text-[11px] text-muted-foreground">Priority: {route.priority}</div>
              )}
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
