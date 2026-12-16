import type { KubeFlowEdge as Edge, KubeFlowNode as Node } from './flowTypes'
import type { KubeEdge, KubeGraph, KubeNode } from '@/api/types'
import { edgeStyleFor } from '@/edges/edgeStyles'
import { isClusterScoped } from './clusterScoped'

function namespaceOf(node: KubeNode): string | undefined {
  if (node.type === 'Namespace' || isClusterScoped(node.type)) return undefined
  const data = node.data as { namespace?: string }
  return data?.namespace
}

export function toFlowNode(node: KubeNode): Node {
  const ns = namespaceOf(node)
  return {
    id: node.id,
    type: node.type,
    data: { ...(node.data as object), label: node.name, kubeType: node.type },
    position: { x: 0, y: 0 },
    parentId: ns ? `namespace/${ns}` : undefined,
    extent: ns ? 'parent' : undefined,
    draggable: true,
    zIndex: node.type === 'Namespace' ? 0 : 5,
  }
}

export function toFlowEdge(edge: KubeEdge): Edge {
  const id = `${edge.source}->${edge.target}:${edge.relation}`
  return {
    id,
    source: edge.source,
    target: edge.target,
    data: { relation: edge.relation, ports: edge.data?.ports },
    zIndex: 10,
    ...edgeStyleFor(edge.relation),
  }
}

export function mapKubeGraph(graph: KubeGraph): { nodes: Node[]; edges: Edge[] } {
  // Namespace nodes must come first so React Flow can resolve parentId references.
  const sortedNodes = [...graph.nodes].sort((a, b) => (a.type === 'Namespace' ? -1 : b.type === 'Namespace' ? 1 : 0))
  return {
    nodes: sortedNodes.map(toFlowNode),
    edges: graph.edges.map(toFlowEdge),
  }
}
