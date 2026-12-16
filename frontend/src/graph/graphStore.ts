import type { OnEdgesChange, OnNodesChange } from '@xyflow/react'
import { create } from 'zustand'
import type { KubeEdge, KubeGraph, KubeNode } from '@/api/types'
import { layoutGraph } from './layout'
import { mapKubeGraph } from './mapKubeGraph'
import type { KubeFlowEdge as Edge, KubeFlowNode as Node } from './flowTypes'
import { loadSavedPositions, storeSavedPositions, type SavedPosition } from './savedPositions'

function edgeKey(e: { source: string; target: string; relation: string }) {
  return `${e.source}->${e.target}:${e.relation}`
}

interface GraphState {
  kubeNodes: Map<string, KubeNode>
  kubeEdges: Map<string, KubeEdge>
  nodes: Node[]
  edges: Edge[]
  selectedNodeId: string | null
  /** Where the user dragged a node to; such a node keeps its place across relayouts and reloads. */
  manualPositions: Map<string, SavedPosition>
  loaded: boolean

  onNodesChange: OnNodesChange<Node>
  onEdgesChange: OnEdgesChange<Edge>
  onNodeDragStop: (id: string) => void
  resetLayout: () => void
  setSelectedNodeId: (id: string | null) => void

  loadGraph: (graph: KubeGraph) => void
  reset: () => void
  upsertNodes: (nodes: KubeNode[]) => void
  removeNodes: (ids: string[]) => void
  upsertEdges: (edges: KubeEdge[]) => void
  removeEdges: (keys: { source: string; target: string; relation: string }[]) => void
}

export const useGraphStore = create<GraphState>((set, get) => {
  function rebuildFlow() {
    const { kubeNodes, kubeEdges } = get()
    const graph: KubeGraph = { nodes: [...kubeNodes.values()], edges: [...kubeEdges.values()] }
    const { nodes, edges } = mapKubeGraph(graph)
    const { positions, namespaceSizes } = layoutGraph(nodes, edges)
    const manual = get().manualPositions
    const previous = new Map(get().nodes.map((n) => [n.id, n]))

    const positioned = nodes.map((node) => {
      // Every rebuild makes new node objects. Carrying the measured size over keeps
      // React Flow from treating each card as new and measuring it again.
      const measured = previous.get(node.id)?.measured
      if (measured) node = { ...node, measured }
      const pos = manual.get(node.id) ?? positions.get(node.id) ?? { x: 0, y: 0 }
      // A namespace box takes its size from the layout also when it was dragged: its
      // card fills the node, so without one it collapses.
      const size = namespaceSizes.get(node.id)
      return {
        ...node,
        position: pos,
        ...(size ? { style: { width: size.width, height: size.height } } : {}),
      }
    })

    // A selection whose resource is gone (deleted, or a pod replaced by a rollout) would
    // leave the whole graph dimmed around a node that no longer exists.
    const selected = get().selectedNodeId
    const selectionGone = selected !== null && !kubeNodes.has(selected)

    set({ nodes: positioned, edges, loaded: true, ...(selectionGone ? { selectedNodeId: null } : {}) })
  }

  /**
   * Drops the stored positions of resources that were deleted while the page was closed -
   * pod names change on every rollout, so the list would otherwise only grow. An empty
   * graph is what a backend that is still starting sends, not a cluster with nothing in
   * it, so it forgets nothing.
   */
  function forgetPositionsOfMissingNodes() {
    const { kubeNodes, manualPositions } = get()
    if (kubeNodes.size === 0) return
    const kept = new Map([...manualPositions].filter(([id]) => kubeNodes.has(id)))
    if (kept.size === manualPositions.size) return
    set({ manualPositions: kept })
    storeSavedPositions(kept)
  }

  return {
    kubeNodes: new Map(),
    kubeEdges: new Map(),
    nodes: [],
    edges: [],
    selectedNodeId: null,
    manualPositions: loadSavedPositions(),
    loaded: false,

    onNodesChange: (changes) => set({ nodes: changes.applyTo(get().nodes) }),
    onEdgesChange: (changes) => set({ edges: changes.applyTo(get().edges) }),

    onNodeDragStop: (id) => {
      const node = get().nodes.find((n) => n.id === id)
      if (!node) return
      const next = new Map(get().manualPositions)
      next.set(id, { x: node.position.x, y: node.position.y })
      set({ manualPositions: next })
      storeSavedPositions(next)
    },

    resetLayout: () => {
      set({ manualPositions: new Map() })
      storeSavedPositions(new Map())
      rebuildFlow()
    },

    setSelectedNodeId: (id) => set({ selectedNodeId: id }),

    loadGraph: (graph) => {
      set({
        kubeNodes: new Map(graph.nodes.map((n) => [n.id, n])),
        kubeEdges: new Map(graph.edges.map((e) => [edgeKey(e), e])),
      })
      forgetPositionsOfMissingNodes()
      rebuildFlow()
    },

    reset: () =>
      set({
        kubeNodes: new Map(),
        kubeEdges: new Map(),
        nodes: [],
        edges: [],
        selectedNodeId: null,
        // Signing out does not discard the arrangement: read back what is stored.
        manualPositions: loadSavedPositions(),
        loaded: false,
      }),

    upsertNodes: (upserted) => {
      const next = new Map(get().kubeNodes)
      for (const n of upserted) next.set(n.id, n)
      set({ kubeNodes: next })
      rebuildFlow()
    },

    removeNodes: (ids) => {
      const next = new Map(get().kubeNodes)
      const manual = new Map(get().manualPositions)
      for (const id of ids) {
        next.delete(id)
        manual.delete(id)
      }
      if (manual.size !== get().manualPositions.size) storeSavedPositions(manual)
      set({ kubeNodes: next, manualPositions: manual })
      rebuildFlow()
    },

    upsertEdges: (upserted) => {
      const next = new Map(get().kubeEdges)
      for (const e of upserted) next.set(edgeKey(e), e)
      set({ kubeEdges: next })
      rebuildFlow()
    },

    removeEdges: (keys) => {
      const next = new Map(get().kubeEdges)
      for (const k of keys) next.delete(edgeKey(k))
      set({ kubeEdges: next })
      rebuildFlow()
    },
  }
})
