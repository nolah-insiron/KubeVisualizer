import type { Node, NodeProps } from '@xyflow/react'

/**
 * Props of a resource card. React Flow wants a node's data to be an open record, which
 * the typed node-data interfaces are not - the intersection keeps their fields typed.
 */
export type KubeNodeProps<TData> = NodeProps<Node<TData & Record<string, unknown>>>
