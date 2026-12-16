import { create } from 'zustand'
import type { KubeNodeType } from '@/api/types'

export const TOGGLEABLE_TYPES: KubeNodeType[] = [
  'Deployment',
  'StatefulSet',
  'DaemonSet',
  'CronJob',
  'Job',
  'Pod',
  'Service',
  'Ingress',
  'IngressRoute',
  'Gateway',
  'HTTPRoute',
  'ConfigMap',
  'Secret',
  'PersistentVolumeClaim',
  'PersistentVolume',
  'ReplicaSet',
  'Node',
  'Volume',
]

const DEFAULT_VISIBILITY: Record<KubeNodeType, boolean> = {
  Namespace: true,
  Deployment: true,
  StatefulSet: true,
  DaemonSet: true,
  CronJob: true,
  Job: true,
  Pod: true,
  Service: true,
  Ingress: true,
  IngressRoute: true,
  Gateway: true,
  HTTPRoute: true,
  ConfigMap: true,
  Secret: true,
  PersistentVolumeClaim: true,
  PersistentVolume: true,
  ReplicaSet: false,
  Node: true,
  Volume: false,
}

interface UiState {
  namespaceFilter: string | 'all'
  resourceTypeVisibility: Record<KubeNodeType, boolean>
  searchQuery: string
  live: boolean

  setNamespaceFilter: (ns: string | 'all') => void
  toggleResourceType: (type: KubeNodeType) => void
  setSearchQuery: (q: string) => void
  setLive: (live: boolean) => void
}

export const useUiStore = create<UiState>((set, get) => ({
  namespaceFilter: 'all',
  resourceTypeVisibility: DEFAULT_VISIBILITY,
  searchQuery: '',
  live: false,

  setNamespaceFilter: (ns) => set({ namespaceFilter: ns }),
  toggleResourceType: (type) =>
    set({ resourceTypeVisibility: { ...get().resourceTypeVisibility, [type]: !get().resourceTypeVisibility[type] } }),
  setSearchQuery: (q) => set({ searchQuery: q }),
  setLive: (live) => set({ live }),
}))
