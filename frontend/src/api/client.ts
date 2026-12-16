import { useAuthStore } from '@/auth/authStore'
import type { KubeGraph } from './types'

export class HttpError extends Error {
  readonly status: number

  constructor(url: string, status: number) {
    super(`${url} -> ${status}`)
    this.status = status
  }
}

async function getJson<T>(url: string): Promise<T> {
  const res = await fetch(url)
  // Session expired or revoked: re-check, which swaps the graph for the login page.
  if (res.status === 401) void useAuthStore.getState().refresh()
  if (!res.ok) throw new HttpError(url, res.status)
  return res.json() as Promise<T>
}

/** Optional backend features (configuration `Features:*`). Changing one needs a backend restart. */
export interface Features {
  /** Features:SecretReveal - off by default; without it the reveal endpoint answers 404. */
  secretReveal: boolean
}

export function fetchFeatures(): Promise<Features> {
  return getJson<Features>('/api/features')
}

export function fetchClusterGraph(): Promise<KubeGraph> {
  return getJson<KubeGraph>('/api/cluster')
}

export interface NamespaceSummary {
  name: string
  podCount: number
}

export function fetchNamespaces(): Promise<NamespaceSummary[]> {
  return getJson<NamespaceSummary[]>('/api/namespaces')
}

export function revealSecret(namespace: string, name: string): Promise<{ keys: Record<string, string> }> {
  return getJson(`/api/resources/secret/${encodeURIComponent(namespace)}/${encodeURIComponent(name)}/reveal`)
}
