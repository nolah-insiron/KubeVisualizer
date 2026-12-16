import { useMemo } from 'react'
import { Layers } from 'lucide-react'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useGraphStore } from '@/graph/graphStore'
import { useUiStore } from '@/graph/uiStore'

interface NamespaceOption {
  name: string
  podCount: number
}

/**
 * Derived from the live graph, so namespaces created or deleted later show up here, and
 * a page opened while the backend was still starting fills in once the graph arrives.
 */
function useNamespaceOptions(): NamespaceOption[] {
  // The store replaces this map on every change, so it is a stable memo key.
  const kubeNodes = useGraphStore((s) => s.kubeNodes)

  return useMemo(() => {
    const podCounts = new Map<string, number>()
    for (const node of kubeNodes.values()) {
      if (node.type !== 'Pod') continue
      const ns = (node.data as { namespace: string }).namespace
      podCounts.set(ns, (podCounts.get(ns) ?? 0) + 1)
    }
    return [...kubeNodes.values()]
      .filter((node) => node.type === 'Namespace')
      .map((node) => ({ name: node.name, podCount: podCounts.get(node.name) ?? 0 }))
      .sort((a, b) => a.name.localeCompare(b.name))
  }, [kubeNodes])
}

export function NamespaceFilter() {
  const namespaces = useNamespaceOptions()
  const namespaceFilter = useUiStore((s) => s.namespaceFilter)
  const setNamespaceFilter = useUiStore((s) => s.setNamespaceFilter)

  return (
    <Select value={namespaceFilter} onValueChange={(v) => setNamespaceFilter(v ?? 'all')}>
      <SelectTrigger size="sm" className="h-8 w-[180px] gap-1.5 bg-secondary/60 text-xs">
        <Layers size={13} className="text-muted-foreground" />
        <SelectValue placeholder="Namespace" />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value="all">All namespaces</SelectItem>
        {namespaces.map((ns) => (
          <SelectItem key={ns.name} value={ns.name}>
            {ns.name} <span className="text-muted-foreground">({ns.podCount})</span>
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}
