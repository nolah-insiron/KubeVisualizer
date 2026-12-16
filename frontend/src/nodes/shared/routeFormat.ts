import type { RouteBackendInfo } from '@/api/types'

/** `name:port`, with the namespace when it is not the route's own and the kind when it is not a Service. */
export function formatBackend(backend: RouteBackendInfo, routeNamespace: string): string {
  const namespace = backend.namespace === routeNamespace ? '' : `${backend.namespace}/`
  const port = backend.port ? `:${backend.port}` : ''
  const kind = backend.kind === 'Service' ? '' : ` (${backend.kind})`
  return `${namespace}${backend.name}${port}${kind}`
}

/** A Gateway nobody has reported on yet has no controller (or a slow one) - neither good nor bad. */
export function gatewayStatus(programmed: boolean | null): string {
  if (programmed === null) return 'Pending'
  return programmed ? 'Programmed' : 'Not programmed'
}
