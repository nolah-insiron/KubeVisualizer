import { useMemo } from 'react'
import type { KubeFlowEdge as Edge, KubeFlowNode as Node } from './flowTypes'
import { useGraphStore } from './graphStore'
import { useUiStore } from './uiStore'
import type { KubeNodeType } from '@/api/types'
import { isClusterScoped } from './clusterScoped'

function nodeNamespace(node: Node): string | undefined {
  const data = node.data as { namespace?: string }
  return data?.namespace
}

/** Applies namespace + resource-type filters and highlight-connected dimming as `hidden`/`dimmed` flags. */
export function useVisibleGraph(): { nodes: Node[]; edges: Edge[] } {
  const nodes = useGraphStore((s) => s.nodes)
  const edges = useGraphStore((s) => s.edges)
  const selectedNodeId = useGraphStore((s) => s.selectedNodeId)
  const namespaceFilter = useUiStore((s) => s.namespaceFilter)
  const resourceTypeVisibility = useUiStore((s) => s.resourceTypeVisibility)

  return useMemo(() => {
    const hiddenIds = new Set<string>()

    for (const node of nodes) {
      const type = node.type as KubeNodeType
      if (type === 'Namespace') {
        if (namespaceFilter !== 'all' && node.id !== `namespace/${namespaceFilter}`) hiddenIds.add(node.id)
        continue
      }
      if (!resourceTypeVisibility[type]) {
        hiddenIds.add(node.id)
        continue
      }
      if (!isClusterScoped(type) && namespaceFilter !== 'all' && nodeNamespace(node) !== namespaceFilter) {
        hiddenIds.add(node.id)
      }
    }

    // Under a namespace filter, only keep the cluster-scoped nodes that something still
    // visible uses: the Node a visible pod runs on, the PersistentVolume a visible claim binds.
    if (namespaceFilter !== 'all') {
      const used = new Set<string>()
      for (const e of edges) {
        const relation = e.data?.relation
        if ((relation === 'scheduled-on' || relation === 'binds') && !hiddenIds.has(e.source)) used.add(e.target)
      }
      for (const node of nodes) {
        if (isClusterScoped(node.type) && !used.has(node.id)) hiddenIds.add(node.id)
      }
    }

    // When an "owns" chain node (ReplicaSet) is filtered out, bridge a synthetic
    // edge across it so Deployment -> Pod stays visually connected.
    const bridgeEdges: Edge[] = []
    for (const hiddenId of hiddenIds) {
      const incoming = edges.filter((e) => e.target === hiddenId && e.data?.relation === 'owns' && !hiddenIds.has(e.source))
      const outgoing = edges.filter((e) => e.source === hiddenId && e.data?.relation === 'owns' && !hiddenIds.has(e.target))
      if (incoming.length === 0 || outgoing.length === 0) continue
      for (const inEdge of incoming) {
        for (const outEdge of outgoing) {
          bridgeEdges.push({
            ...outEdge,
            id: `bridge:${inEdge.source}->${outEdge.target}`,
            source: inEdge.source,
            target: outEdge.target,
            style: { ...outEdge.style, opacity: 0.7 },
          })
        }
      }
    }

    // Connected-neighborhood highlight: one hop from the selected node.
    let connected: Set<string> | null = null
    if (selectedNodeId) {
      connected = new Set([selectedNodeId])
      for (const edge of [...edges, ...bridgeEdges]) {
        if (edge.source === selectedNodeId) connected.add(edge.target)
        if (edge.target === selectedNodeId) connected.add(edge.source)
      }
    }

    const visibleNodes = nodes.map((node) => {
      const dimmed = connected ? !connected.has(node.id) : false
      return {
        ...node,
        hidden: hiddenIds.has(node.id),
        data: { ...node.data, dimmed },
      }
    })

    const visibleEdges = [...edges, ...bridgeEdges].map((edge) => {
      // Every pod has a "scheduled-on" edge to its Node; drawn all at once they bury the
      // graph, so only the selected pod's or Node's are shown.
      const unselectedScheduling =
        edge.data?.relation === 'scheduled-on' && edge.source !== selectedNodeId && edge.target !== selectedNodeId
      const hidden = unselectedScheduling || hiddenIds.has(edge.source) || hiddenIds.has(edge.target)
      const dimmed = connected ? !(connected.has(edge.source) && connected.has(edge.target)) : false
      return { ...edge, hidden, style: { ...edge.style, opacity: dimmed ? 0.15 : (edge.style?.opacity ?? 1) } }
    })

    return { nodes: visibleNodes, edges: visibleEdges }
  }, [nodes, edges, selectedNodeId, namespaceFilter, resourceTypeVisibility])
}
