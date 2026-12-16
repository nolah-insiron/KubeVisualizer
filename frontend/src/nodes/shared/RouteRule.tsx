import type { RouteBackendInfo } from '@/api/types'
import { formatBackend } from './routeFormat'

/** One rule on a route card: what it matches, then one line per backend it sends traffic to. */
export function RouteRule({
  match,
  backends,
  routeNamespace,
}: {
  match: string
  backends: RouteBackendInfo[]
  routeNamespace: string
}) {
  return (
    <div className="text-xs">
      <div className="truncate font-mono text-[11px] text-muted-foreground" title={match}>
        {match}
      </div>
      {backends.map((backend, i) => {
        const target = formatBackend(backend, routeNamespace)
        return (
          <div key={i} className="truncate font-medium text-foreground" title={target}>
            <span className="text-muted-foreground">→ </span>
            {target}
          </div>
        )
      })}
    </div>
  )
}
