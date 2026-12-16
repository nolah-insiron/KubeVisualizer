import type { KubeNodeType } from '@/api/types'

/**
 * Kinds that live outside every namespace. They get no namespace box: the layout puts
 * each in a lane of its own below the namespaces, in this order.
 */
export const CLUSTER_SCOPED_TYPES: KubeNodeType[] = ['Node', 'PersistentVolume']

export function isClusterScoped(type: string | undefined): boolean {
  return CLUSTER_SCOPED_TYPES.includes(type as KubeNodeType)
}
