import type { EdgeRelation } from '@/api/types'
import type { Edge } from '@xyflow/react'
import { MarkerType } from '@xyflow/react'

const RELATION_LABEL: Record<EdgeRelation, string> = {
  owns: 'owns',
  selects: 'selects',
  routes: 'routes',
  references: 'references',
  mounts: 'mounts',
  binds: 'binds',
  'scheduled-on': 'scheduled on',
}

export function edgeStyleFor(relation: EdgeRelation): Pick<Edge, 'style' | 'animated' | 'markerEnd' | 'label'> {
  const marker = { type: MarkerType.ArrowClosed, width: 16, height: 16 }
  switch (relation) {
    case 'owns':
      return {
        style: { stroke: 'var(--color-muted-foreground)', strokeWidth: 1.5 },
        markerEnd: marker,
        label: RELATION_LABEL[relation],
      }
    case 'selects':
      return {
        style: { stroke: 'var(--color-k8s-service)', strokeWidth: 1.75, strokeDasharray: '6 4' },
        animated: true,
        markerEnd: marker,
        label: RELATION_LABEL[relation],
      }
    case 'routes':
      return {
        style: { stroke: 'var(--color-k8s-ingress)', strokeWidth: 2.25 },
        animated: true,
        markerEnd: marker,
        label: RELATION_LABEL[relation],
      }
    case 'references':
      return {
        style: { stroke: 'var(--color-k8s-configmap)', strokeWidth: 1.25, strokeDasharray: '3 5' },
        markerEnd: marker,
        label: RELATION_LABEL[relation],
      }
    case 'mounts':
      return {
        style: { stroke: 'var(--color-k8s-volume)', strokeWidth: 1.25, strokeDasharray: '3 5' },
        markerEnd: marker,
        label: RELATION_LABEL[relation],
      }
    case 'binds':
      return {
        style: { stroke: 'var(--color-k8s-persistentvolume)', strokeWidth: 1.5 },
        markerEnd: marker,
        label: RELATION_LABEL[relation],
      }
    case 'scheduled-on':
      return {
        style: { stroke: 'var(--color-k8s-node)', strokeWidth: 1.25, strokeDasharray: '2 4' },
        markerEnd: marker,
        label: RELATION_LABEL[relation],
      }
  }
}
