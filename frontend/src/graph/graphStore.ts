import type { OnEdgesChange, OnNodesChange } from '@xyflow/react'
import { create } from 'zustand'
import type { KubeEdge, KubeGraph, KubeNode } from '@/api/types'
import { layoutGraph } from './layout'
import { mapKubeGraph } from './mapKubeGraph'
import type { KubeFlowEdge as Edge, KubeFlowNode as Node } from './flowTypes'

function edgeKey(e: { source: string; target: string; relation: string }) {
  return `${e.source}->${e.target}:${e.relation}`
}

interface GraphState {
  kubeNodes: Map<string, KubeNode>
  kubeEdges: Map<string, KubeEdge>
  nodes: Node[]
  edges: Edge[]
  selectedNodeId: string | null
  hasManualPosition: Set<string>
  loaded: boolean

  onNodesChange: OnNodesChange<Node>
  onEdgesChange: OnEdgesChange<Edge>
  onNodeDragStop: (id: string) => void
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
    const manual = get().hasManualPosition
    const previous = new Map(get().nodes.map((n) => [n.id, n]))

    const positioned = nodes.map((node) => {
      // Every rebuild makes new node objects. Carrying the measured size over keeps
      // React Flow from treating each card as new and measuring it again.
      const measured = previous.get(node.id)?.measured
      if (measured) node = { ...node, measured }
      if (manual.has(node.id) && previous.has(node.id)) {
        return { ...node, position: previous.get(node.id)!.position }
      }
      const pos = positions.get(node.id) ?? { x: 0, y: 0 }
      const size = namespaceSizes.get(node.id)
      return {
        ...node,
        position: pos,
        ...(size ? { style: { width: size.width, height: size.height } } : {}),
      }
    })

    set({ nodes: positioned, edges, loaded: true })
  }

  return {
    kubeNodes: new Map(),
    kubeEdges: new Map(),
    nodes: [],
    edges: [],
    selectedNodeId: null,
    hasManualPosition: new Set(),
    loaded: false,

    onNodesChange: (changes) => set({ nodes: changes.applyTo(get().nodes) }),
    onEdgesChange: (changes) => set({ edges: changes.applyTo(get().edges) }),

    onNodeDragStop: (id) => {
      const next = new Set(get().hasManualPosition)
      next.add(id)
      set({ hasManualPosition: next })
    },

    setSelectedNodeId: (id) => set({ selectedNodeId: id }),

    loadGraph: (graph) => {
      set({
        kubeNodes: new Map(graph.nodes.map((n) => [n.id, n])),
        kubeEdges: new Map(graph.edges.map((e) => [edgeKey(e), e])),
      })
      rebuildFlow()
    },

    reset: () =>
      set({
        kubeNodes: new Map(),
        kubeEdges: new Map(),
        nodes: [],
        edges: [],
        selectedNodeId: null,
        hasManualPosition: new Set(),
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
      const manual = new Set(get().hasManualPosition)
      for (const id of ids) {
        next.delete(id)
        manual.delete(id)
      }
      set({ kubeNodes: next, hasManualPosition: manual })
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
