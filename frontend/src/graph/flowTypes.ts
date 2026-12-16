import type { Edge, Node } from '@xyflow/react'
import type { EdgeRelation, KubeEdge, KubeNodeType } from '@/api/types'

/** A resource as React Flow holds it: the backend's node data plus what the canvas adds. */
export type KubeFlowNode = Node<
  { label: string; kubeType: KubeNodeType; namespace?: string; dimmed?: boolean } & Record<string, unknown>
>

export type KubeFlowEdge = Edge<{ relation: EdgeRelation; ports?: NonNullable<KubeEdge['data']>['ports'] }>
