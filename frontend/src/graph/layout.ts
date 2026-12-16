import dagre from '@dagrejs/dagre'
import type { Edge, Node } from 'reactflow'

const NODE_WIDTH: Record<string, number> = {
  Namespace: 260,
  Deployment: 260,
  ReplicaSet: 240,
  StatefulSet: 260,
  DaemonSet: 260,
  CronJob: 240,
  Job: 240,
  Pod: 260,
  Service: 240,
  Ingress: 240,
  IngressRoute: 240,
  Gateway: 240,
  HTTPRoute: 240,
  ConfigMap: 220,
  Secret: 220,
  Node: 220,
  Volume: 200,
  PersistentVolumeClaim: 220,
}
const DEFAULT_WIDTH = 240
const BASE_HEIGHT = 90
const NAMESPACE_PADDING = 60

/**
 * dagre needs an accurate height estimate up front - it doesn't measure real DOM
 * nodes - so this mirrors each custom node's actual rendered content (container
 * rows, port rows, rule rows) to avoid cards overlapping vertically after layout.
 */
function estimateHeight(node: Node): number {
  const data = node.data as Record<string, unknown>
  switch (node.type) {
    case 'Pod': {
      const containers = (data.containers as unknown[] | undefined)?.length ?? 1
      return BASE_HEIGHT + 90 + containers * 26
    }
    case 'Service': {
      const ports = (data.ports as unknown[] | undefined)?.length ?? 1
      return BASE_HEIGHT + 60 + ports * 20
    }
    case 'Deployment':
    case 'StatefulSet':
    case 'DaemonSet':
    case 'CronJob':
    case 'Job':
      return BASE_HEIGHT + 90
    case 'ReplicaSet':
      return BASE_HEIGHT + 50
    case 'Ingress': {
      const paths = (data.rules as { paths: unknown[] }[] | undefined)?.reduce((n, r) => n + r.paths.length, 0) ?? 1
      return BASE_HEIGHT + 60 + paths * 20
    }
    case 'IngressRoute': {
      // Per route: one line for the match, one per service it sends traffic to.
      const routes = (data.routes as { services: unknown[] }[] | undefined) ?? []
      return BASE_HEIGHT + 40 + routes.reduce((n, r) => n + 20 + r.services.length * 18, 0)
    }
    case 'HTTPRoute': {
      const rules = (data.rules as { backends: unknown[] }[] | undefined) ?? []
      return BASE_HEIGHT + 40 + rules.reduce((n, r) => n + 20 + r.backends.length * 18, 0)
    }
    case 'Gateway': {
      const listeners = (data.listeners as unknown[] | undefined)?.length ?? 1
      return BASE_HEIGHT + 60 + listeners * 20
    }
    case 'ConfigMap':
    case 'Secret':
      return BASE_HEIGHT + 40
    case 'Node':
      return BASE_HEIGHT + 90
    case 'Volume':
      return BASE_HEIGHT
    case 'PersistentVolumeClaim':
      return BASE_HEIGHT + 60
    default:
      return BASE_HEIGHT
  }
}

/**
 * Lays out one namespace's internal nodes/edges with dagre (left-to-right, following
 * ownership/reference direction), then returns positions relative to that namespace's
 * own bounding box plus the box size itself, so the caller can pack namespace boxes.
 */
function layoutSubgraph(nodes: Node[], edges: Edge[]) {
  const g = new dagre.graphlib.Graph()
  g.setDefaultEdgeLabel(() => ({}))
  g.setGraph({ rankdir: 'LR', nodesep: 40, ranksep: 110, marginx: 20, marginy: 20 })

  for (const node of nodes) {
    const width = NODE_WIDTH[node.type ?? ''] ?? DEFAULT_WIDTH
    g.setNode(node.id, { width, height: estimateHeight(node) })
  }
  for (const edge of edges) {
    if (g.hasNode(edge.source) && g.hasNode(edge.target)) {
      g.setEdge(edge.source, edge.target)
    }
  }

  dagre.layout(g)

  const positions = new Map<string, { x: number; y: number; width: number; height: number }>()
  let maxX = 0
  let maxY = 0
  for (const node of nodes) {
    const pos = g.node(node.id)
    if (!pos) continue
    const x = pos.x - pos.width / 2
    const y = pos.y - pos.height / 2
    positions.set(node.id, { x, y, width: pos.width, height: pos.height })
    maxX = Math.max(maxX, x + pos.width)
    maxY = Math.max(maxY, y + pos.height)
  }

  return { positions, width: maxX, height: maxY }
}

export interface LayoutResult {
  positions: Map<string, { x: number; y: number }>
  namespaceSizes: Map<string, { width: number; height: number }>
}

/**
 * Two-level layout: each namespace's members are laid out independently with dagre,
 * then namespace boxes are packed in a simple grid, and cluster-scoped nodes (worker
 * Nodes) are placed in their own lane below everything else.
 */
export function layoutGraph(nodes: Node[], edges: Edge[]): LayoutResult {
  const positions = new Map<string, { x: number; y: number }>()
  const namespaceSizes = new Map<string, { width: number; height: number }>()

  const clusterScoped = nodes.filter((n) => n.type === 'Node')
  const namespaceNodes = nodes.filter((n) => n.type === 'Namespace')
  const byNamespace = new Map<string, Node[]>()
  for (const node of nodes) {
    if (node.type === 'Namespace' || node.type === 'Node') continue
    const ns = node.parentId
    if (!ns) continue
    if (!byNamespace.has(ns)) byNamespace.set(ns, [])
    byNamespace.get(ns)!.push(node)
  }

  const nodeIds = new Set(nodes.map((n) => n.id))
  const gap = 80
  const rowMaxWidth = 2200
  let cursorX = 40
  let cursorY = 40
  let rowHeight = 0

  for (const nsNode of namespaceNodes) {
    const members = byNamespace.get(nsNode.id) ?? []
    const memberIds = new Set(members.map((m) => m.id))
    const internalEdges = edges.filter((e) => memberIds.has(e.source) && memberIds.has(e.target))

    const { positions: memberPositions, width, height } =
      members.length > 0 ? layoutSubgraph(members, internalEdges) : { positions: new Map(), width: 200, height: 100 }

    const boxWidth = Math.max(width + NAMESPACE_PADDING * 2, 320)
    const boxHeight = Math.max(height + NAMESPACE_PADDING * 2 + 40, 220)

    // Wrap to a new row once the current one gets too wide, so a graph with many
    // namespaces packs into a grid instead of one very long, sparse horizontal strip.
    if (cursorX > 40 && cursorX + boxWidth > rowMaxWidth) {
      cursorX = 40
      cursorY += rowHeight + gap
      rowHeight = 0
    }

    positions.set(nsNode.id, { x: cursorX, y: cursorY })
    namespaceSizes.set(nsNode.id, { width: boxWidth, height: boxHeight })

    for (const [id, pos] of memberPositions) {
      positions.set(id, { x: pos.x + NAMESPACE_PADDING, y: pos.y + NAMESPACE_PADDING + 30 })
    }

    cursorX += boxWidth + gap
    rowHeight = Math.max(rowHeight, boxHeight)
  }

  cursorY += rowHeight + gap

  const clusterY = cursorY
  let clusterX = 40
  for (const node of clusterScoped) {
    positions.set(node.id, { x: clusterX, y: clusterY })
    clusterX += (NODE_WIDTH[node.type ?? ''] ?? DEFAULT_WIDTH) + 40
  }

  for (const id of nodeIds) {
    if (!positions.has(id)) positions.set(id, { x: 0, y: 0 })
  }

  return { positions, namespaceSizes }
}
